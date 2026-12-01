using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

internal enum DockSearchKind { All,Apps,Files,Items,Windows }

internal sealed class DockSearchHit : INotifyPropertyChanged {
    public string Name {get;set;}
    public string Detail {get;set;}
    public string Path {get;set;}
    public string Initial {get{return String.IsNullOrEmpty(Name) ? "·" : Name.Substring(0,1).ToUpper();}}
    public Visibility Fallback {get{return Icon==null ? Visibility.Visible : Visibility.Hidden;}}
    ImageSource icon;
    public ImageSource Icon {
        get{return icon;}
        set {
            icon=value;
            var changed=PropertyChanged;
            if(changed!=null) {
                changed(this,new PropertyChangedEventArgs("Icon"));
                changed(this,new PropertyChangedEventArgs("Fallback"));
            }
        }
    }
    public event PropertyChangedEventHandler PropertyChanged;
    public Action Open;
    public Func<ImageSource> LoadIcon;
    public DockSearchKind Kind;
    internal bool Requested;
}

internal sealed class DockSearchPane {
    readonly Grid view;
    readonly TextBox input;
    readonly ListBox matches;
    readonly Border details;
    readonly Dictionary<DockSearchKind,Button> tabs;
    readonly List<DockSearchHit> results;
    readonly bool showDetails,test;
    readonly Action close;
    readonly Action openFinished;
    readonly Func<string,CancellationToken,Action<string[]>,string[]> findFiles;
    readonly Func<string,DockSearchHit> fileHit;
    readonly DispatcherTimer fileDelay;
    readonly Dictionary<string,DockSearchHit> namedFiles=new Dictionary<string,DockSearchHit>(StringComparer.OrdinalIgnoreCase);
    DockSearchHit[] files=new DockSearchHit[0];
    CancellationTokenSource fileRequest;
    DockSearchHit automaticSelection;
    string fileQuery;
    DockSearchKind kind;
    bool closed,searchingFiles,fileSearchFailed;

    public FrameworkElement Surface {get{return view;}}
    public DockSearchPane(DockTheme theme,List<DockSearchHit> results,bool apps,double width,double height,
        Action close,Action openFinished,bool test,
        Func<string,CancellationToken,Action<string[]>,string[]> findFiles=null,Func<string,DockSearchHit> fileHit=null) {
        this.results=results;
        this.close=close;
        this.openFinished=openFinished;
        this.test=test;
        this.findFiles=findFiles;
        this.fileHit=fileHit;
        kind=apps ? DockSearchKind.Apps : DockSearchKind.All;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("DockSearch.xaml"))
            view=(Grid)XamlReader.Load(stream);
        view.Width=width;
        view.Height=height;
        int brightness=theme.Accent.R+theme.Accent.G+theme.Accent.B;
        bool light=brightness<390;
        view.Resources["SearchSurface"]=DockTheme.Solid(light ? Color.FromArgb(244,235,243,250) : Color.FromArgb(244,23,29,42));
        view.Resources["SearchField"]=DockTheme.Solid(light ? Color.FromArgb(241,252,254,255) : Color.FromArgb(193,52,62,81));
        view.Resources["SearchInk"]=DockTheme.Solid(light ? Color.FromRgb(22,35,49) : Color.FromRgb(242,247,254));
        view.Resources["SearchMuted"]=DockTheme.Solid(light ? Color.FromRgb(70,87,104) : Color.FromRgb(171,191,213));
        view.Resources["SearchHighlight"]=DockTheme.Solid(light ? Color.FromRgb(201,223,243) : Color.FromRgb(60,87,115));
        input=Find<TextBox>("Input");
        matches=Find<ListBox>("Matches");
        details=Find<Border>("Details");
        showDetails=width>=440;
        if(!showDetails)Find<ColumnDefinition>("DetailColumn").Width=new GridLength(0);
        tabs=new Dictionary<DockSearchKind,Button>{
            {DockSearchKind.All,Find<Button>("All")},{DockSearchKind.Apps,Find<Button>("Apps")},
            {DockSearchKind.Files,Find<Button>("Files")},{DockSearchKind.Items,Find<Button>("Items")},
            {DockSearchKind.Windows,Find<Button>("Windows")}
        };
        fileDelay=new DispatcherTimer(DispatcherPriority.Background,view.Dispatcher){Interval=TimeSpan.FromMilliseconds(220)};
        fileDelay.Tick+=(s,e)=>SearchFiles();
        foreach(var tab in tabs) {
            var choice=tab.Key;
            tab.Value.Click+=(s,e)=>{kind=choice;QueryChanged();input.Focus();};
        }
        Find<Button>("Open").Click+=(s,e)=>OpenSelection();
        input.TextChanged+=(s,e)=>QueryChanged();
        matches.SelectionChanged+=(s,e)=>ShowSelection();
        matches.MouseDoubleClick+=(s,e)=>{
            if(ItemsControl.ContainerFromElement(matches,e.OriginalSource as DependencyObject)!=null)OpenSelection();
        };
        view.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape) {close();e.Handled=true;}
            else if(e.Key==Key.Enter && !(Keyboard.FocusedElement is Button)) {OpenSelection();e.Handled=true;}
            else if((e.Key==Key.Down || e.Key==Key.Up) && !matches.IsKeyboardFocusWithin) {
                int next=matches.SelectedIndex+(e.Key==Key.Down ? 1 : -1);
                if(next>=0 && next<matches.Items.Count) {
                    matches.SelectedIndex=next;matches.ScrollIntoView(matches.SelectedItem);
                }
                e.Handled=true;
            }
        };
        Filter();
    }

    T Find<T>(string name) where T:DependencyObject {return (T)view.FindName(name);}
    public void FocusInput() {input.Focus();Keyboard.Focus(input);}
    public void Closed() {
        closed=true;
        StopFileSearch();
    }
    void OpenSelection() {
        var item=matches.SelectedItem as DockSearchHit;
        if(item==null)return;
        openFinished();
        item.Open();
    }
    public void Refresh() {if(!closed)Filter();}

    void QueryChanged() {
        string query=input.Text.Trim();
        if(findFiles==null || query.Length==0 || (kind!=DockSearchKind.All && kind!=DockSearchKind.Files))query=null;
        if(!String.Equals(query,fileQuery,StringComparison.Ordinal)) {
            StopFileSearch();
            fileQuery=query;
            files=new DockSearchHit[0];
            namedFiles.Clear();
            fileSearchFailed=false;
            searchingFiles=query!=null;
            if(searchingFiles)fileDelay.Start();
        }
        Filter(true);
    }

    void StopFileSearch() {
        fileDelay.Stop();
        var prior=fileRequest;
        fileRequest=null;
        if(prior!=null)prior.Cancel();
    }

    async void SearchFiles() {
        fileDelay.Stop();
        if(closed || fileQuery==null)return;
        var request=new CancellationTokenSource();
        var token=request.Token;
        fileRequest=request;
        string query=fileQuery;
        try {
            var result=await Studio.RunInSta(()=>findFiles(query,token,partial=>
                view.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{
                    if(!closed && fileRequest==request)UpdateFiles(partial);
                }))));
            if(fileRequest!=request || closed)return;
            searchingFiles=false;
            UpdateFiles(result);
        } catch(OperationCanceledException) {
        } catch(Exception ex) {
            Trace.TraceWarning("File name search: "+ex.Message);
            if(fileRequest==request && !closed) {
                searchingFiles=false;
                fileSearchFailed=true;
                Filter();
            }
        } finally {
            if(fileRequest==request)fileRequest=null;
            request.Dispose();
        }
    }

    void UpdateFiles(string[] paths) {
        files=paths.Select(path=>{
            DockSearchHit hit;
            if(!namedFiles.TryGetValue(path,out hit))namedFiles[path]=hit=fileHit(path);
            return hit;
        }).ToArray();
        Filter();
    }

    void Filter(bool resetSelection=false) {
        string query=input.Text.Trim();
        var previous=matches.SelectedItem as DockSearchHit;
        IEnumerable<DockSearchHit> candidates=results.Where(hit=>kind==DockSearchKind.All || hit.Kind==kind);
        if(kind==DockSearchKind.Files)candidates=files;
        else if(kind==DockSearchKind.All && files.Length>0) {
            var known=new HashSet<string>(candidates.Where(hit=>hit.Path!=null).Select(hit=>hit.Path),StringComparer.OrdinalIgnoreCase);
            candidates=candidates.Concat(files.Where(hit=>!known.Contains(hit.Path)));
        }
        var found=candidates.Select(hit=>new{Hit=hit,Rank=hit.Kind==DockSearchKind.Files ?
            DockFileSearch.Rank(hit.Name,query) : Rank(hit.Name,query)}).Where(item=>item.Rank>=0)
            .OrderBy(item=>item.Rank).ThenBy(item=>item.Hit.Name,StringComparer.CurrentCultureIgnoreCase)
            .Select(item=>item.Hit).Take(100).ToArray();
        matches.ItemsSource=found;
        if(!resetSelection && previous!=null && previous!=automaticSelection && found.Contains(previous))
            matches.SelectedItem=previous;
        else matches.SelectedItem=automaticSelection=found.FirstOrDefault();
        Find<TextBlock>("Prompt").Visibility=query.Length==0 && input.Text.Length==0 ? Visibility.Visible : Visibility.Collapsed;
        Find<TextBlock>("ResultHeading").Text=searchingFiles ? "Ищу файлы…" : query.Length==0 ? "Результаты" : "Лучшие совпадения";
        var empty=Find<TextBlock>("Empty");
        empty.Text=searchingFiles ? "" : fileSearchFailed ? "Поиск файлов недоступен." :
            kind==DockSearchKind.Files && query.Length==0 ? "Введите имя файла" : "Ничего не найдено";
        empty.Visibility=found.Length==0 ? Visibility.Visible : Visibility.Collapsed;
        foreach(var tab in tabs) {
            if(tab.Key==kind)tab.Value.SetResourceReference(Control.BackgroundProperty,"SearchHighlight");
            else tab.Value.Background=Brushes.Transparent;
            AutomationProperties.SetItemStatus(tab.Value,tab.Key==kind ? "Выбрана" : "");
        }
        QueueIcons(found.Take(9));
    }

    async void QueueIcons(IEnumerable<DockSearchHit> entries) {
        if(closed || test)return;
        var pending=entries.Where(hit=>hit.Icon==null && hit.LoadIcon!=null && !hit.Requested).ToArray();
        if(pending.Length==0)return;
        foreach(var hit in pending)hit.Requested=true;
        var icons=await Studio.RunInSta(()=>pending.Select(item=>{
            try {return item.LoadIcon();}catch(Exception){return null;}
        }).ToArray());
        if(closed)return;
        for(int i=0;i<icons.Length;i++)pending[i].Icon=icons[i];
    }

    void ShowSelection() {
        var item=matches.SelectedItem as DockSearchHit;
        details.DataContext=item;
        details.Visibility=showDetails && item!=null ? Visibility.Visible : Visibility.Hidden;
        if(item!=null)QueueIcons(new[]{item});
    }

    internal static int Rank(string name,string query) {
        if(query.Length==0)return 0;
        var comparison=StringComparison.CurrentCultureIgnoreCase;
        if(name.Equals(query,comparison))return 0;
        if(name.StartsWith(query,comparison))return 1;
        if(name.Split(' ','-','_').Any(word=>word.StartsWith(query,comparison)))return 2;
        return query.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries)
            .All(word=>name.IndexOf(word,comparison)>=0) ? 3 : -1;
    }

    internal bool HasVisibleDetails {get{return details.Visibility==Visibility.Visible;}}
    internal string SelectedName {get{var item=matches.SelectedItem as DockSearchHit;return item==null ? null : item.Name;}}
    internal void SetQueryForTest(string query) {input.Text=query;}
}
