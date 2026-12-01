using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

internal sealed class DockSettingsPanel {
    readonly Settings state;
    readonly Action save;
    readonly Func<IEnumerable<Shortcut>> selected;
    readonly Action<DockTheme> apply;
    readonly bool test;
    readonly Dictionary<string,Button> choices=new Dictionary<string,Button>();
    readonly Dictionary<DockWidgets,CheckBox> widgets=new Dictionary<DockWidgets,CheckBox>();
    readonly Button bottom,right;
    readonly TextBlock status;
    readonly Button pin;
    internal FrameworkElement Surface {get;private set;}

    public DockSettingsPanel(Settings state,Action save,Func<IEnumerable<Shortcut>> selected,Action<DockTheme> apply,bool test) {
        this.state=state;
        this.save=save;
        this.selected=selected;
        this.apply=apply;
        this.test=test;

        var content=new StackPanel{Margin=new Thickness(3,3,12,10)};
        var heading=new TextBlock{Text="Док",Margin=new Thickness(0,0,0,7)};
        heading.SetResourceReference(FrameworkElement.StyleProperty,"Heading");
        content.Children.Add(heading);
        content.Children.Add(Paragraph("Выберите тему, чтобы заменить панель Windows доком.",0,0,0,13));
        foreach(var theme in DockTheme.All) {
            var choice=ThemeRow.Create(theme.Name,theme.Description,theme.Preview(112),"Тема дока «"+theme.Name+"»");
            choice.Click+=(s,e)=>Guard(()=>Choose(theme));
            choices.Add(theme.Id,choice);
            content.Children.Add(choice);
        }
        var off=new Button{Content="Вернуть панель Windows",HorizontalAlignment=HorizontalAlignment.Left,
            Margin=new Thickness(0,1,0,16),Padding=new Thickness(11,6,11,6)};
        off.Click+=(s,e)=>Guard(()=>Choose(null));
        choices.Add("",off);
        content.Children.Add(off);

        content.Children.Add(Paragraph("Расположение",0,0,0,5));
        var position=new WrapPanel{Margin=new Thickness(0,0,0,15)};
        bottom=new Button{Content="Снизу",Padding=new Thickness(11,6,11,6),Margin=new Thickness(0,0,6,0)};
        right=new Button{Content="Справа",Padding=new Thickness(11,6,11,6)};
        AutomationProperties.SetName(bottom,"Горизонтальный док внизу");
        AutomationProperties.SetName(right,"Вертикальный док справа");
        bottom.Click+=(s,e)=>Guard(()=>SetVertical(false));
        right.Click+=(s,e)=>Guard(()=>SetVertical(true));
        position.Children.Add(bottom);
        position.Children.Add(right);
        content.Children.Add(position);

        content.Children.Add(Paragraph("Системные элементы",0,0,0,6));
        var system=new WrapPanel{Margin=new Thickness(0,0,0,13)};
        AddWidget(system,DockWidgets.Tray,"Трей");
        AddWidget(system,DockWidgets.Volume,"Громкость");
        AddWidget(system,DockWidgets.Clock,"Часы");
        content.Children.Add(system);

        var pinned=new TextBlock{Text="Закреплённые приложения",FontSize=15,FontWeight=FontWeights.SemiBold};
        content.Children.Add(pinned);
        content.Children.Add(Paragraph("Отметьте ярлыки слева. В доке их можно открепить через меню правой кнопки.",0,5,0,9));
        pin=new Button{Content="Закрепить выбранные ярлыки",HorizontalAlignment=HorizontalAlignment.Left,
            Padding=new Thickness(11,7,11,7),Margin=new Thickness(0,0,0,8)};
        pin.Click+=(s,e)=>Guard(()=>PinSelected());
        content.Children.Add(pin);
        status=Paragraph("",0,0,0,10);
        status.MinHeight=18;
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        content.Children.Add(status);

        var reset=new Button {
            Content="Сбросить старое оформление панели",HorizontalAlignment=HorizontalAlignment.Left,
            Margin=new Thickness(0,10,0,0),Padding=new Thickness(10,6,10,6),IsEnabled=!test,
            ToolTip="Останавливает плагины прежних версий Desktop Studio и восстанавливает сохранённую настройку рабочей области."
        };
        reset.Click+=(s,e)=>ResetLegacy(reset);
        content.Children.Add(reset);
        Surface=new ScrollViewer {Content=content,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        Update();
    }

    static TextBlock Paragraph(string text,double left,double top,double right,double bottom) {
        var label=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,
            Margin=new Thickness(left,top,right,bottom)};
        label.SetResourceReference(FrameworkElement.StyleProperty,"Caption");
        return label;
    }

    void Guard(Action action) {
        try {action();}catch(Exception ex){status.Text=ex.Message;}
    }

    void AddWidget(Panel parent,DockWidgets widget,string title) {
        var option=new CheckBox{Content=title,Margin=new Thickness(0,0,16,5)};
        option.Click+=(s,e)=>Guard(()=>SetWidget(widget,option.IsChecked==true));
        widgets.Add(widget,option);
        parent.Children.Add(option);
    }

    internal void SetWidget(DockWidgets widget,bool enabled) {
        var previous=state.DockWidgets;
        var next=enabled ? previous|widget : previous&~widget;
        if(next==previous)return;
        state.DockWidgets=next;
        try {
            save();
            try {apply(DockTheme.Find(state.DockTheme));}
            catch {
                state.DockWidgets=previous;
                save();
                throw;
            }
        } catch {
            state.DockWidgets=previous;
            Update();
            throw;
        }
        Update();
    }

    internal string[] Pins {
        get {return (state.DockPins ?? new string[0]).Where(DesktopData.IsDockPin)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();}
    }

    internal void Choose(DockTheme theme) {
        string previous=state.DockTheme;
        if(DockTheme.Find(previous)==theme) {apply(theme);return;}
        state.DockTheme=theme==null ? null : theme.Id;
        try {save();}
        catch {state.DockTheme=previous;throw;}
        try {apply(theme);}
        catch {
            state.DockTheme=previous;
            save();
            throw;
        }
        Update();
    }

    internal void SetVertical(bool vertical) {
        if(state.DockVertical==vertical)return;
        state.DockVertical=vertical;
        try {save();}
        catch {state.DockVertical=!vertical;throw;}
        try {apply(DockTheme.Find(state.DockTheme));}
        catch {
            state.DockVertical=!vertical;
            save();
            throw;
        }
        Update();
    }

    internal void PinSelected() {
        var selectedPaths=selected().Select(item=>item.Path).Where(DesktopData.IsDockPin).ToArray();
        if(selectedPaths.Length==0){status.Text="Отметьте ярлыки слева.";return;}
        var paths=Pins;
        var merged=paths.Concat(selectedPaths).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(merged.Length==paths.Length){status.Text="Выбранные ярлыки уже закреплены.";return;}
        SetPins(merged);
        status.Text="Добавлено в док · "+(merged.Length-paths.Length);
    }

    internal void Unpin(string path) {
        Guard(()=>SetPins(Pins.Where(pinPath=>!String.Equals(pinPath,path,StringComparison.OrdinalIgnoreCase)).ToArray()));
    }

    void SetPins(string[] paths) {
        var previous=state.DockPins;
        state.DockPins=paths;
        try {save();}
        catch {state.DockPins=previous;throw;}
        apply(DockTheme.Find(state.DockTheme));
        Update();
    }

    void Update() {
        string active=DockTheme.Find(state.DockTheme)==null ? "" : state.DockTheme;
        foreach(var item in choices)ThemeRow.SetSelected(item.Value,item.Key==active);
        ThemeRow.SetSelected(bottom,!state.DockVertical);
        ThemeRow.SetSelected(right,state.DockVertical);
        foreach(var option in widgets)option.Value.IsChecked=(state.DockWidgets&option.Key)!=0;
        status.Text=Pins.Length==0 ? "" : "Закреплено · "+Pins.Length;
    }

    async void ResetLegacy(Button button) {
        if(test)return;
        button.IsEnabled=false;
        status.Text="Возвращаю настройки прежней панели…";
        string error=null;
        try {await Studio.RunInSta(()=>{LegacyTaskbar.Restore();return true;}).ConfigureAwait(false);}
        catch(Exception ex){error=ex.Message;}
        await Surface.Dispatcher.InvokeAsync(()=>{
            button.IsEnabled=true;
            if(error!=null) {status.Text=error;return;}
            Guard(()=>{
                state.TaskbarAppearance=null;
                save();
                status.Text="Сброс прежнего оформления завершён.";
            });
        });
    }
}
