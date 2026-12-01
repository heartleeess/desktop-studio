using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Rectangle = System.Windows.Shapes.Rectangle;
using DockShape = System.Windows.Shapes.Path;
using System.Windows.Threading;
using System.Threading.Tasks;

internal sealed class DesktopDock : Window {
    sealed class Entry {
        public string Key,Pin,Name;
        public DockWidgets Widget;
        public List<RunningWindow> Windows=new List<RunningWindow>();
    }
    sealed class Tile {
        public Entry Entry;
        public ScaleTransform Magnification,ActivitySize;
        public TranslateTransform Lift;
        public TextBlock Fallback;
        public Image Image;
        public ImageSource SourceIcon;
        public Border Indicator;
        public Button Button,CloseButton;
        public bool Active;
        public int WindowTotal=-1;
        public long DisplayedMinute=-1;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Bounds {
        public int Left,Top,Right,Bottom;
        public bool Same(Bounds other) {
            return Left==other.Left && Top==other.Top && Right==other.Right && Bottom==other.Bottom;
        }
    }
    [StructLayout(LayoutKind.Sequential)]
    struct DisplayInfo {
        public int Size;
        public Bounds Screen,Work;
        public int Flags;
    }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window,int fallback);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor,ref DisplayInfo info);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out Bounds bounds);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window,int property,out Bounds bounds,int size);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr order,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int GetWindowLong(IntPtr window,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW")] static extern int SetWindowLong(IntPtr window,int index,int value);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor,int kind,out uint x,out uint y);

    readonly Window studio;
    readonly Action showStudio;
    readonly Action<ProcessStartInfo> shellLaunch;
    readonly Func<RunningWindow,bool> closeWindow;
    readonly Func<IDockAudio> openAudio;
    readonly Func<DockTrayItem[]> readTray;
    readonly Func<DateTime> localTime;
    readonly Action<string> unpin;
    readonly Func<string[],Dictionary<string,ImageSource>> pinArt;
    readonly Func<string,string> pinTarget;
    readonly Func<IEnumerable<Shortcut>> desktopItems;
    readonly Func<IList<RunningWindow>> list;
    readonly Func<ICollection<IntPtr>,IntPtr> activeWindow;
    readonly DispatcherTimer tick,visibilityTick;
    readonly Stopwatch visibilityClock=Stopwatch.StartNew();
    readonly StackPanel row=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
    readonly ScrollViewer scroll;
    readonly Dictionary<string,int> order=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,ImageSource> icons=new Dictionary<string,ImageSource>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> targets=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    readonly List<Tile> tiles=new List<Tile>();
    readonly bool test,listenForKeys;
    readonly StackPanel dockSurface=new StackPanel();
    Border search;
    DockSearchPane searchPane;
    Popup widgetPopup;
    DockVolumePane volumePane;
    Button widgetAnchor;
    DockWidgets widgets;
    DockKeys keys;
    IntPtr focusBeforeSearch;
    Button searchAnchor;
    Task<Shortcut[]> launcherCatalog;
    string[] pins=new string[0];
    IntPtr handle;
    IntPtr monitor;
    long revealAfter;
    int nextOrder;
    bool closed,loadingPins,vertical,searchShowsApps;
    DockTheme theme;
    Border rail;
    const int CommandCount=4;
    internal static readonly string ExplorerExecutable=Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");

    public DesktopDock(Window studio,Action showStudio,Action<string> unpin,Func<string[],Dictionary<string,ImageSource>> pinArt,
        Func<string,string> pinTarget,Func<IEnumerable<Shortcut>> desktopItems,
        Func<IList<RunningWindow>> testList=null,bool listenForKeys=true,Action<ProcessStartInfo> shellLaunch=null,
        Func<IDockAudio> openAudio=null,Func<DockTrayItem[]> readTray=null,Func<DateTime> localTime=null,Func<RunningWindow,bool> closeWindow=null) {
        this.studio=studio;
        this.showStudio=showStudio;
        this.unpin=unpin;
        this.pinArt=pinArt;
        this.pinTarget=pinTarget;
        this.desktopItems=desktopItems;
        test=testList!=null;
        this.listenForKeys=listenForKeys;
        this.shellLaunch=shellLaunch ?? (test ? (Action<ProcessStartInfo>)(_=>{}) : StartShellProcess);
        this.openAudio=openAudio ?? (()=>new DockAudio());
        this.readTray=readTray ?? DockTray.Read;
        this.localTime=localTime ?? (()=>DateTime.Now);
        this.closeWindow=closeWindow ?? (test ? (Func<RunningWindow,bool>)(_=>true) : TaskWindows.Close);
        list=testList ?? (()=>TaskWindows.List(new WindowInteropHelper(studio).Handle,handle));
        activeWindow=test ? new Func<ICollection<IntPtr>,IntPtr>(_=>IntPtr.Zero) : TaskWindows.ActiveHandle;
        Title="Док Desktop Studio";
        WindowStyle=WindowStyle.None;
        AllowsTransparency=true;
        ResizeMode=ResizeMode.NoResize;
        ShowInTaskbar=false;
        ShowActivated=false;
        Topmost=true;
        Background=Brushes.Transparent;
        WindowStartupLocation=WindowStartupLocation.Manual;
        FontFamily=new FontFamily("Segoe UI");
        UseLayoutRounding=true;
        SnapsToDevicePixels=true;
        SizeToContent=SizeToContent.WidthAndHeight;
        scroll=new ScrollViewer {
            Content=row,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false
        };
        scroll.PreviewMouseWheel+=(s,e)=>{
            double offset=e.Delta/120.0*DockTheme.SlotPitch;
            if(vertical && scroll.ScrollableHeight>0)scroll.ScrollToVerticalOffset(scroll.VerticalOffset-offset);
            else if(!vertical && scroll.ScrollableWidth>0)scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset-offset);
            else return;
            e.Handled=true;
        };
        scroll.ScrollChanged+=(s,e)=>UpdateViewport();
        tick=new DispatcherTimer(DispatcherPriority.Background,Dispatcher){Interval=TimeSpan.FromMilliseconds(750)};
        tick.Tick+=(s,e)=>{if(IsVisible)Refresh(false);};
        visibilityTick=new DispatcherTimer(DispatcherPriority.Input,Dispatcher){Interval=TimeSpan.FromMilliseconds(120)};
        visibilityTick.Tick+=(s,e)=>UpdateVisibility();
        SourceInitialized+=(s,e)=>{
            handle=new WindowInteropHelper(this).Handle;
            if(test)return;
            SetKeyboardFocusAllowed(false);
        };
        Deactivated+=(s,e)=>Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>{
            if(!IsActive)CloseSearch();
        }));
        SizeChanged+=(s,e)=>Position();
        DpiChanged+=(s,e)=>Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(Position));
        Closed+=(s,e)=>{
            closed=true;
            tick.Stop();
            visibilityTick.Stop();
            if(keys!=null)keys.Dispose();
            CloseSearch();
            CloseWidget();
            icons.Clear();
            targets.Clear();
        };
    }

    internal void Apply(DockTheme choice,IEnumerable<string> paths,bool vertical=false,DockWidgets widgets=DockWidgets.None) {
        if(this.widgets!=widgets)CloseWidget();
        this.widgets=widgets;
        var updated=paths.ToArray();
        foreach(string removed in pins.Except(updated,StringComparer.OrdinalIgnoreCase)) {
            targets.Remove(removed);
            icons.Remove("pin:"+removed);
        }
        pins=updated;
        DockTheme previous=theme;
        var previousFace=rail==null ? null : rail.Background;
        bool changed=theme!=choice || this.vertical!=vertical;
        theme=choice;
        this.vertical=vertical;
        if(changed) {
            CloseSearch();
            CloseWidget();
            if(rail!=null)rail.Child=null;
            rail=theme.Rail();
            rail.Padding=vertical ? new Thickness(11,9,11,9) : new Thickness(9,11,9,11);
            row.Orientation=vertical ? Orientation.Vertical : Orientation.Horizontal;
            scroll.HorizontalScrollBarVisibility=vertical ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden;
            scroll.VerticalScrollBarVisibility=vertical ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;
            scroll.ScrollToHorizontalOffset(0);
            scroll.ScrollToVerticalOffset(0);
            MaxWidth=MaxHeight=Double.PositiveInfinity;
            rail.Child=scroll;
            dockSurface.Orientation=vertical ? Orientation.Horizontal : Orientation.Vertical;
            dockSurface.Children.Clear();
            rail.HorizontalAlignment=HorizontalAlignment.Center;
            rail.VerticalAlignment=VerticalAlignment.Center;
            dockSurface.Children.Add(rail);
            if(Content!=dockSurface)Content=dockSurface;
            if(CanAnimate) {
                if(previousFace!=null && previous!=theme) {
                    rail.Background=AnimateMaterial(previousFace,theme.Face);
                }
                Reveal(scroll,vertical,6,.64,280);
            }
        }
        Refresh(changed);
        if(!test) {
            if(listenForKeys && keys==null)keys=new DockKeys(Dispatcher,OpenFromKeyboard){Enabled=true};
            UpdateVisibility();
            tick.Start();
            visibilityTick.Start();
        }
    }

    static Brush AnimateMaterial(Brush before,Brush after) {
        var old=(LinearGradientBrush)before;
        var current=((LinearGradientBrush)after).Clone();
        for(int i=0;i<current.GradientStops.Count;i++)
            current.GradientStops[i].BeginAnimation(GradientStop.ColorProperty,
                new ColorAnimation(old.GradientStops[i].Color,current.GradientStops[i].Color,TimeSpan.FromMilliseconds(330)) {
                    EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop
                });
        return current;
    }
    bool CanAnimate {get{return IsVisible && !test && SystemParameters.ClientAreaAnimation;}}

    static void Reveal(UIElement visual,bool vertical,double travel,double opacity,int milliseconds) {
        var shift=new TranslateTransform();
        visual.RenderTransform=shift;
        shift.BeginAnimation(vertical ? TranslateTransform.XProperty : TranslateTransform.YProperty,
            Motion(travel,0,milliseconds));
        visual.BeginAnimation(OpacityProperty,Motion(opacity,1,milliseconds));
    }
    static DoubleAnimation Motion(double from,double to,int milliseconds) {
        return new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(milliseconds)) {
            EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop
        };
    }

    List<Entry> Entries(IList<RunningWindow> windows) {
        var explorer=new Entry{Key="explorer",Name="Проводник"};
        var entries=new List<Entry> {
            new Entry{Key="windows-settings",Name="Параметры Windows"},
            new Entry{Key="settings",Name="Настройки Desktop Studio"},
            new Entry{Key="search",Name="Поиск приложений и ярлыков"},
            explorer
        };
        var matches=new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase){{ExplorerExecutable,explorer}};
        foreach(string path in pins) {
            string target;
            if(!targets.TryGetValue(path,out target)) {
                target=pinTarget(path);
                targets[path]=target;
            }
            if(String.Equals(target,ExplorerExecutable,StringComparison.OrdinalIgnoreCase))continue;
            var pin=new Entry{Key="pin:"+path,Name=Path.GetFileNameWithoutExtension(path),Pin=path};
            entries.Add(pin);
            if(!String.IsNullOrEmpty(target) && !matches.ContainsKey(target))matches.Add(target,pin);
        }

        var unpinned=new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
        foreach(var window in windows) {
            Entry entry;
            if(window.Executable!=null && matches.TryGetValue(window.Executable,out entry)) {
                entry.Windows.Add(window);
                continue;
            }
            // FrameHost can represent several unrelated Store apps.
            bool frame=String.Equals(Path.GetFileName(window.Executable),"ApplicationFrameHost.exe",StringComparison.OrdinalIgnoreCase);
            string key=frame ? "window:"+window.Handle : "app:"+(window.Executable ?? window.ProcessId.ToString());
            if(!unpinned.TryGetValue(key,out entry)) {
                entry=new Entry{Key=key,Name=window.Executable==null || frame ? window.Title :
                    Path.GetFileNameWithoutExtension(window.Executable)};
                unpinned.Add(key,entry);
                if(!order.ContainsKey(key))order[key]=nextOrder++;
            }
            entry.Windows.Add(window);
        }
        foreach(string stale in order.Keys.Except(unpinned.Keys,StringComparer.OrdinalIgnoreCase).ToArray()) {
            order.Remove(stale);
            icons.Remove(stale);
        }
        entries.AddRange(unpinned.Values.OrderBy(entry=>order[entry.Key]));
        if((widgets&DockWidgets.Tray)!=0)entries.Add(new Entry{Key="tray",Name="Системный трей",Widget=DockWidgets.Tray});
        if((widgets&DockWidgets.Volume)!=0)entries.Add(new Entry{Key="volume",Name="Громкость",Widget=DockWidgets.Volume});
        if((widgets&DockWidgets.Clock)!=0)entries.Add(new Entry{Key="clock",Name="Часы",Widget=DockWidgets.Clock});
        return entries;
    }

    internal void Refresh(bool force) {
        if(closed || theme==null)return;
        var windows=list();
        var active=activeWindow(new HashSet<IntPtr>(windows.Select(window=>window.Handle)));
        var entries=Entries(windows);
        if(force || !tiles.Select(tile=>tile.Entry.Key).SequenceEqual(entries.Select(entry=>entry.Key),StringComparer.OrdinalIgnoreCase)) {
            RefreshTiles(entries,force);
        }
        for(int i=0;i<entries.Count;i++) {
            var tile=tiles[i];
            tile.Entry=entries[i];
            if(tile.Entry.Widget==DockWidgets.Clock) {UpdateClock(tile);continue;}
            bool isActive=tile.Entry.Windows.Any(window=>window.Handle==active);
            UpdateActivity(tile,isActive);
            string name=tile.Entry.Key=="explorer" ? tile.Entry.Name :
                tile.Entry.Windows.Count==1 ? tile.Entry.Windows[0].Title :
                tile.Entry.Name+(tile.Entry.Windows.Count>1 ? " · "+tile.Entry.Windows.Count : "");
            if(!Equals(tile.Button.ToolTip,name))tile.Button.ToolTip=name;
            if(AutomationProperties.GetName(tile.Button)!=name)AutomationProperties.SetName(tile.Button,name);
        }
        if(volumePane!=null)volumePane.Refresh();
        QueuePinArt();
        if(!test)Position();
    }

    void RefreshTiles(List<Entry> entries,bool rebuild) {
        var existing=rebuild ? new Dictionary<string,Tile>(StringComparer.OrdinalIgnoreCase) :
            tiles.ToDictionary(tile=>tile.Entry.Key,StringComparer.OrdinalIgnoreCase);
        var separators=new Queue<Rectangle>(rebuild ? Enumerable.Empty<Rectangle>() : row.Children.OfType<Rectangle>());
        var desired=new List<UIElement>();
        tiles.Clear();
        foreach(var entry in entries) {
            var previous=tiles.Count==0 ? null : tiles[tiles.Count-1].Entry;
            if(tiles.Count==CommandCount || (previous!=null &&
               ((previous.Pin!=null && entry.Pin==null) || (entry.Widget!=DockWidgets.None && previous.Widget==DockWidgets.None)))) {
                desired.Add(separators.Count>0 ? separators.Dequeue() : new Rectangle {
                    Width=vertical ? DockTheme.TileSize*.40 : 1,Height=vertical ? 1 : DockTheme.TileSize*.40,
                    Fill=theme.Divider,Margin=vertical ? new Thickness(0,3,0,3) : new Thickness(3,0,3,0),
                    HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false
                });
            }
            Tile tile;
            if(!existing.TryGetValue(entry.Key,out tile)) {
                tile=CreateTile(entry);
                if(CanAnimate && !rebuild)Reveal(tile.Button,vertical,4,0,270);
            }
            desired.Add(tile.Button);
            tiles.Add(tile);
        }

        if(searchAnchor!=null && !desired.Contains(searchAnchor))CloseSearch();
        if(widgetAnchor!=null && !desired.Contains(widgetAnchor))CloseWidget();
        var keep=new HashSet<UIElement>(desired);
        for(int i=row.Children.Count-1;i>=0;i--)
            if(!keep.Contains(row.Children[i]))row.Children.RemoveAt(i);
        for(int i=0;i<desired.Count;i++) {
            if(i<row.Children.Count && row.Children[i]==desired[i])continue;
            if(row.Children.Contains(desired[i]))row.Children.Remove(desired[i]);
            row.Children.Insert(i,desired[i]);
        }
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(UpdateViewport));
    }

    internal static bool IsPartialSlot(double start,double size,double offset,double viewport) {
        const double rounding=.25;
        double end=start+size,limit=offset+viewport;
        return end>offset+rounding && start<limit-rounding &&
            (start<offset-rounding || end>limit+rounding);
    }

    void UpdateViewport() {
        if(closed)return;
        double offset=vertical ? scroll.VerticalOffset : scroll.HorizontalOffset;
        double viewport=vertical ? scroll.ViewportHeight : scroll.ViewportWidth;
        bool overflow=(vertical ? scroll.ScrollableHeight : scroll.ScrollableWidth)>.25;
        if(viewport<=0)return;
        foreach(var tile in tiles) {
            var slot=LayoutInformation.GetLayoutSlot(tile.Button);
            double start=vertical ? slot.Y : slot.X,size=vertical ? slot.Height : slot.Width;
            var visibility=overflow && IsPartialSlot(start,size,offset,viewport) ? Visibility.Hidden : Visibility.Visible;
            if(tile.Button.Visibility!=visibility)tile.Button.Visibility=visibility;
        }
    }

    void UpdateActivity(Tile tile,bool active) {
        int count=tile.Entry.Windows.Count;
        if(tile.Active==active && tile.WindowTotal==count)return;
        double opacity=count==0 ? 0 : active ? 1 : .68;
        double length=(active ? 14.0 : count>1 ? 9.0 : 4.0)/14;
        var axis=vertical ? ScaleTransform.ScaleYProperty : ScaleTransform.ScaleXProperty;
        double previousOpacity=tile.Indicator.Opacity;
        tile.Indicator.Opacity=opacity;
        AnimateTransform(tile.ActivitySize,axis,length,tile.WindowTotal>=0 && CanAnimate,240);
        tile.Indicator.BeginAnimation(OpacityProperty,
            tile.WindowTotal>=0 && CanAnimate ? Motion(previousOpacity,opacity,210) : null);
        tile.Active=active;
        tile.WindowTotal=count;
        UpdateCloseButton(tile);
    }

    Tile CreateTile(Entry entry) {
        var button=new Button {
            Width=vertical ? DockTheme.TileSize : DockTheme.SlotPitch,
            Height=vertical ? DockTheme.SlotPitch : DockTheme.TileSize,
            Padding=new Thickness(0),Cursor=Cursors.Hand,Background=Brushes.Transparent,BorderThickness=new Thickness(0)
        };
        var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
        button.Template=new ControlTemplate(typeof(Button)){VisualTree=presenter};
        var buttonContents=new Grid{Background=Brushes.Transparent};
        var magnification=new ScaleTransform();
        var lift=new TranslateTransform();
        var transform=new TransformGroup();
        transform.Children.Add(magnification);
        transform.Children.Add(lift);
        var art=new Grid {
            Width=DockTheme.SlotPitch,Height=DockTheme.SlotPitch,IsHitTestVisible=false,
            VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,
            RenderTransformOrigin=new Point(.5,.5),RenderTransform=transform
        };
        buttonContents.Children.Add(art);
        var placeholder=new TextBlock {
            FontSize=18,FontWeight=FontWeights.SemiBold,
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
            Foreground=theme.Glyph,
            Text=entry.Name.Length==0 ? "·" : entry.Name.Substring(0,1).ToUpper()
        };
        string commandIcon=entry.Key=="windows-settings" ? "\uE713" :
            entry.Key=="search" ? "\uE721" : entry.Key=="explorer" ? "\uED25" :
            entry.Widget==DockWidgets.Tray ? (vertical ? "\uE76B" : "\uE70E") :
            entry.Widget==DockWidgets.Volume ? "\uE767" : null;
        if(commandIcon!=null) {
            placeholder.FontFamily=new FontFamily("Segoe MDL2 Assets");
            placeholder.FontWeight=FontWeights.Normal;
            placeholder.FontSize=24;
            placeholder.Text=commandIcon;
        }
        art.Children.Add(entry.Key=="settings" ? StudioMark() : (FrameworkElement)placeholder);
        var image=new Image {Width=DockTheme.IconSize,Height=DockTheme.IconSize,Stretch=Stretch.Uniform,SnapsToDevicePixels=true};
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        art.Children.Add(image);
        var activitySize=new ScaleTransform();
        var dot=new Border{Height=vertical ? 14 : 4,Width=vertical ? 4 : 14,CornerRadius=new CornerRadius(2),Opacity=0,
            VerticalAlignment=vertical ? VerticalAlignment.Center : VerticalAlignment.Bottom,
            HorizontalAlignment=vertical ? HorizontalAlignment.Right : HorizontalAlignment.Center,
            Margin=vertical ? new Thickness(0,0,1,0) : new Thickness(0,0,0,1),Background=DockTheme.Solid(theme.Accent),
            IsHitTestVisible=false,RenderTransform=activitySize,RenderTransformOrigin=new Point(.5,.5)};
        buttonContents.Children.Add(dot);
        button.Content=buttonContents;
        var tile=new Tile{Entry=entry,Magnification=magnification,Lift=lift,ActivitySize=activitySize,
            Indicator=dot,Image=image,Fallback=placeholder,Button=button};
        ToolTipService.SetPlacement(button,vertical ? System.Windows.Controls.Primitives.PlacementMode.Left :
            System.Windows.Controls.Primitives.PlacementMode.Top);
        if(entry.Widget==DockWidgets.Clock) {
            placeholder.FontSize=14;
            placeholder.Foreground=DockTheme.Solid(theme.Accent);
            button.Focusable=false;
            button.Cursor=Cursors.Arrow;
            return tile;
        }
        if(entry.Pin!=null || entry.Windows.Count>0 || entry.Key=="explorer")AddCloseButton(tile,buttonContents);
        button.MouseEnter+=(s,e)=>{RestTile(tile,true);UpdateCloseButton(tile);};
        button.MouseLeave+=(s,e)=>{RestTile(tile,button.IsKeyboardFocused);UpdateCloseButton(tile);};
        button.PreviewMouseLeftButtonDown+=(s,e)=>MoveTile(tile,.93,-1,100);
        button.PreviewMouseLeftButtonUp+=(s,e)=>RestTile(tile,button.IsMouseOver || button.IsKeyboardFocused);
        button.LostMouseCapture+=(s,e)=>RestTile(tile,button.IsMouseOver || button.IsKeyboardFocused);
        button.GotKeyboardFocus+=(s,e)=>{
            if(Mouse.LeftButton!=MouseButtonState.Pressed)RestTile(tile,true);
        };
        button.LostKeyboardFocus+=(s,e)=>RestTile(tile,button.IsMouseOver);
        button.Click+=(s,e)=>Click(tile);
        button.PreviewMouseRightButtonUp+=(s,e)=>{e.Handled=true;Menu(tile);};
        button.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Delete && tile.Entry.Windows.Count>0) {
                CloseFromDock(tile);
                e.Handled=true;
            } else if(e.Key==Key.Apps) {
                Menu(tile);
                e.Handled=true;
            }
        };
        button.IsKeyboardFocusWithinChanged+=(s,e)=>{
            if(button.IsKeyboardFocusWithin)button.BringIntoView();
            UpdateCloseButton(tile);
        };
        LoadIcon(tile);
        return tile;
    }

    const double CloseSlide=4;

    void AddCloseButton(Tile tile,Grid contents) {
        var close=new Button {
            Width=20,Height=20,Opacity=0,IsHitTestVisible=false,
            Visibility=Visibility.Collapsed,IsTabStop=false,Cursor=Cursors.Hand,
            HorizontalAlignment=vertical ? HorizontalAlignment.Right : HorizontalAlignment.Center,
            VerticalAlignment=vertical ? VerticalAlignment.Center : VerticalAlignment.Bottom,
            Margin=vertical ? new Thickness(0,0,4,0) : new Thickness(0,0,0,4),
            RenderTransform=new TranslateTransform(vertical ? CloseSlide : 0,vertical ? 0 : CloseSlide)
        };
        var surface=new FrameworkElementFactory(typeof(Border),"CloseSurface");
        surface.SetValue(Border.BackgroundProperty,Brushes.Transparent);
        var cross=Geometry.Parse("M 1,1 L 7,7 M 7,1 L 1,7");
        cross.Freeze();
        var glyph=new FrameworkElementFactory(typeof(DockShape),"CloseGlyph");
        glyph.SetValue(DockShape.DataProperty,cross);
        glyph.SetValue(DockShape.StrokeProperty,theme.Glyph);
        glyph.SetValue(DockShape.StrokeThicknessProperty,1.4);
        glyph.SetValue(DockShape.StrokeStartLineCapProperty,PenLineCap.Round);
        glyph.SetValue(DockShape.StrokeEndLineCapProperty,PenLineCap.Round);
        glyph.SetValue(FrameworkElement.WidthProperty,8.0);
        glyph.SetValue(FrameworkElement.HeightProperty,8.0);
        glyph.SetValue(FrameworkElement.OpacityProperty,.64);
        glyph.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);
        glyph.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        glyph.SetValue(FrameworkElement.MarginProperty,vertical ? new Thickness(8,0,0,0) : new Thickness(0,8,0,0));
        surface.AppendChild(glyph);
        var template=new ControlTemplate(typeof(Button)){VisualTree=surface};
        var hover=new Trigger{Property=IsMouseOverProperty,Value=true};
        hover.Setters.Add(new Setter(OpacityProperty,1.0,"CloseGlyph"));
        template.Triggers.Add(hover);
        close.Template=template;
        close.Click+=(s,e)=>{e.Handled=true;CloseFromDock(tile);};
        contents.Children.Add(close);
        tile.CloseButton=close;
    }

    void UpdateCloseButton(Tile tile) {
        var close=tile.CloseButton;
        if(close==null)return;
        int count=tile.Entry.Windows.Count;
        close.Visibility=count==0 ? Visibility.Collapsed : Visibility.Visible;
        string label=count>1 ? "Выбрать окно для закрытия" : "Закрыть окно";
        close.ToolTip=label;
        AutomationProperties.SetName(close,label);
        bool reveal=count!=0 && (tile.Button.IsMouseOver || tile.Button.IsKeyboardFocusWithin);
        if(close.IsHitTestVisible==reveal)return;
        close.IsHitTestVisible=reveal;
        double previous=close.Opacity,target=reveal ? 1 : 0;
        close.Opacity=target;
        close.BeginAnimation(OpacityProperty,CanAnimate ? Motion(previous,target,160) : null);
        var axis=vertical ? TranslateTransform.XProperty : TranslateTransform.YProperty;
        AnimateTransform((TranslateTransform)close.RenderTransform,axis,reveal ? 0 : CloseSlide,CanAnimate,180);
    }

    void CloseFromDock(Tile tile) {
        var windows=tile.Entry.Windows.ToArray();
        if(windows.Length==0)return;
        if(windows.Length==1) {
            RequestClose(tile.CloseButton,windows[0]);
            return;
        }
        var menu=new ContextMenu{MaxHeight=360};
        foreach(var window in windows) {
            var item=new MenuItem{Header="Закрыть · "+window.Title,MaxWidth=400};
            item.Click+=(s,e)=>RequestClose(tile.CloseButton,window);
            menu.Items.Add(item);
        }
        OpenMenu(tile.CloseButton,menu);
    }

    void RequestClose(Button anchor,RunningWindow window) {
        if(closeWindow(window))return;
        var menu=new ContextMenu();
        menu.Items.Add(new MenuItem{Header="Не удалось закрыть окно",IsEnabled=false});
        OpenMenu(anchor,menu);
    }

    FrameworkElement StudioMark() {
        var mark=new Grid {Width=24,Height=24,HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center};
        var ink=theme.Glyph;
        mark.Children.Add(new Border{Width=15,Height=15,BorderBrush=ink,BorderThickness=new Thickness(1.7),
            CornerRadius=new CornerRadius(4),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Bottom});
        mark.Children.Add(new Border{Width=14,Height=14,Background=ink,CornerRadius=new CornerRadius(4),
            HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top});
        return mark;
    }

    void LoadIcon(Tile tile) {
        var entry=tile.Entry;
        ImageSource icon;
        if(icons.TryGetValue(entry.Key,out icon)) {ShowIcon(tile,icon);return;}
        if(entry.Pin==null && !test && entry.Windows.Count!=0) {
            var running=entry.Windows[0];
            // Reading an icon can wait on another process. Keep that work off the UI thread.
            System.Threading.Tasks.Task.Factory.StartNew(()=>TaskWindows.Icon(running)).ContinueWith(result=>{
                if(result.IsFaulted) {
                    Trace.TraceWarning("Dock icon could not be read: "+result.Exception.GetBaseException().Message);
                    return;
                }
                Dispatcher.BeginInvoke(new Action(()=>{
                    if(closed || !order.ContainsKey(entry.Key))return;
                    icons[entry.Key]=result.Result;
                    foreach(var current in tiles.Where(candidate=>candidate.Entry.Key==entry.Key))
                        ShowIcon(current,result.Result);
                }));
            });
        }
    }
    async void QueuePinArt() {
        if(loadingPins || closed)return;
        var paths=pins.Where(path=>!icons.ContainsKey("pin:"+path)).ToArray();
        if(paths.Length==0)return;
        loadingPins=true;
        Dictionary<string,ImageSource> loaded=null;
        try {
            loaded=test ? pinArt(paths) : await Studio.RunInSta(()=>pinArt(paths));
        } catch(Exception ex) {
            Trace.TraceWarning("Dock shortcut icons could not be read: "+ex.Message);
        }
        loadingPins=false;
        if(closed)return;
        var currentPins=new HashSet<string>(pins,StringComparer.OrdinalIgnoreCase);
        foreach(var path in paths.Where(currentPins.Contains)) {
            ImageSource icon=null;
            if(loaded!=null)loaded.TryGetValue(path,out icon);
            string key="pin:"+path;
            icons[key]=icon;
            var tile=tiles.FirstOrDefault(item=>String.Equals(item.Entry.Key,key,StringComparison.OrdinalIgnoreCase));
            if(tile!=null)ShowIcon(tile,icon);
        }
        QueuePinArt();
    }
    void ShowIcon(Tile tile,ImageSource icon) {
        if(ReferenceEquals(tile.SourceIcon,icon))return;
        tile.SourceIcon=icon;
        tile.Image.Source=theme.TintIcon(icon);
        tile.Fallback.Visibility=icon==null ? Visibility.Visible : Visibility.Hidden;
        if(icon!=null && tile.Image.IsLoaded && CanAnimate)
            tile.Image.BeginAnimation(OpacityProperty,Motion(0,1,180));
    }
    void RestTile(Tile tile,bool highlighted) {
        MoveTile(tile,highlighted ? DockTheme.HoverScale : 1,highlighted ? -DockTheme.HoverLift : 0,highlighted ? 195 : 255);
    }

    void MoveTile(Tile tile,double scale,double lift,int milliseconds) {
        bool animate=CanAnimate;
        AnimateTransform(tile.Magnification,ScaleTransform.ScaleXProperty,animate ? scale : 1,animate,milliseconds);
        AnimateTransform(tile.Magnification,ScaleTransform.ScaleYProperty,animate ? scale : 1,animate,milliseconds);
        AnimateTransform(tile.Lift,vertical ? TranslateTransform.XProperty : TranslateTransform.YProperty,
            animate ? lift : 0,animate,milliseconds);
    }

    static void AnimateTransform(Transform transform,DependencyProperty property,double target,bool animate,int duration) {
        double from=(double)transform.GetValue(property);
        if((double)transform.GetAnimationBaseValue(property)==target && (animate || from==target))return;
        transform.SetValue(property,target);
        transform.BeginAnimation(property,animate ? Motion(from,target,duration) : null);
    }
    void Click(Tile tile) {
        var entry=tile.Entry;
        if(entry.Widget!=DockWidgets.None) {
            OpenWidget(tile);
            return;
        }
        CloseWidget();
        if(entry.Key=="windows-settings") {
            LaunchDockCommand(tile.Button,"ms-settings:","Не удалось открыть параметры Windows");
            return;
        }
        if(entry.Key=="explorer") {
            LaunchDockCommand(tile.Button,ExplorerExecutable,"Не удалось открыть Проводник");
            return;
        }
        if(entry.Key=="settings") {showStudio();return;}
        if(entry.Key=="search") {OpenSearch(tile.Button,false);return;}
        if(entry.Windows.Count>1) {Menu(tile);return;}
        if(entry.Windows.Count==1) {
            if(!test)TaskWindows.Toggle(entry.Windows[0]);
            return;
        }
        if(entry.Pin!=null)Launch(tile.Button,entry.Pin);
    }
    void UpdateClock(Tile tile) {
        var current=localTime();
        long minute=current.Ticks/TimeSpan.TicksPerMinute;
        if(tile.DisplayedMinute==minute)return;
        tile.DisplayedMinute=minute;
        string stamp=current.ToString("HH:mm",CultureInfo.CurrentCulture);
        if(tile.Fallback.Text!=stamp)tile.Fallback.Text=stamp;
        string date=current.ToString("D",CultureInfo.CurrentCulture);
        if(!Equals(tile.Button.ToolTip,date))tile.Button.ToolTip=date;
        var name="Часы · "+stamp;
        if(AutomationProperties.GetName(tile.Button)!=name)AutomationProperties.SetName(tile.Button,name);
    }

    void OpenWidget(Tile tile) {
        bool same=widgetAnchor==tile.Button;
        CloseWidget();
        if(same)return;
        CloseSearch();
        var surface=theme.Rail();
        surface.CornerRadius=new CornerRadius(16);
        surface.Padding=new Thickness(14);
        var popup=new Popup {
            PlacementTarget=tile.Button,Placement=vertical ? PlacementMode.Left : PlacementMode.Top,
            HorizontalOffset=vertical ? -8 : 0,VerticalOffset=vertical ? 0 : -8,
            StaysOpen=false,AllowsTransparency=true,Child=surface,
            PopupAnimation=CanAnimate ? PopupAnimation.Fade : PopupAnimation.None
        };
        surface.PreviewKeyDown+=(s,e)=>{
            if(e.Key!=Key.Escape)return;
            e.Handled=true;
            CloseWidget();
        };
        widgetPopup=popup;
        widgetAnchor=tile.Button;
        popup.Closed+=(s,e)=>{if(widgetPopup==popup)CloseWidget();};
        if(tile.Entry.Widget==DockWidgets.Tray) {
            var body=new StackPanel{Width=252};
            var label=DockWidgetPane.Text(theme,"Системный трей");
            label.FontWeight=FontWeights.SemiBold;
            label.Margin=new Thickness(0,0,0,8);
            body.Children.Add(label);
            var items=new StackPanel();
            items.Children.Add(DockWidgetPane.Text(theme,"Загрузка…"));
            body.Children.Add(new ScrollViewer{MaxHeight=300,Content=items,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            surface.Child=body;
            LoadTray(popup,items);
        } else {
            try {
                volumePane=new DockVolumePane(theme,openAudio());
                surface.Child=volumePane.Surface;
            } catch(COMException) {
                surface.Child=DockWidgetPane.Text(theme,"Устройство вывода недоступно.");
            }
        }
        if(!test && widgetPopup==popup)popup.IsOpen=true;
    }

    async void LoadTray(Popup expected,StackPanel items) {
        DockTrayItem[] loaded;
        try {loaded=test ? readTray() : await Studio.RunInSta(readTray);}
        catch(Exception ex) {
            Trace.TraceWarning("Windows notification area: "+ex.Message);
            loaded=new DockTrayItem[0];
        }
        if(widgetPopup!=expected)return;
        items.Children.Clear();
        if(loaded.Length==0)items.Children.Add(DockWidgetPane.Text(theme,"Системный трей недоступен или пуст."));
        foreach(var item in loaded) {
            var button=DockWidgetPane.Action(theme,item.Name);
            button.Content=DockWidgetPane.Text(theme,item.Name);
            AutomationProperties.SetName(button,item.Name);
            button.Click+=(s,e)=>SelectTrayItem(expected,items,item);
            items.Children.Add(button);
        }
    }

    async void SelectTrayItem(Popup expected,StackPanel items,DockTrayItem item) {
        try {
            if(test)item.Open();
            else await Studio.RunInSta(()=>{item.Open();return true;});
            if(widgetPopup==expected)CloseWidget();
        } catch(Exception ex) {
            Trace.TraceWarning("Windows notification icon: "+ex.Message);
            if(widgetPopup!=expected)return;
            items.Children.Clear();
            items.Children.Add(DockWidgetPane.Text(theme,"Значок трея недоступен."));
        }
    }

    void CloseWidget() {
        var popup=widgetPopup;
        widgetPopup=null;
        widgetAnchor=null;
        if(volumePane!=null)volumePane.Dispose();
        volumePane=null;
        if(popup!=null)popup.IsOpen=false;
    }

    static void StartShellProcess(ProcessStartInfo request) {
        using(Process.Start(request)) {}
    }

    void LaunchDockCommand(Button owner,string address,string error) {
        CloseSearch();
        try {shellLaunch(new ProcessStartInfo(address){UseShellExecute=true});}
        catch(System.ComponentModel.Win32Exception) {
            var menu=new ContextMenu();
            menu.Items.Add(new MenuItem{Header=error,IsEnabled=false});
            OpenMenu(owner,menu);
        }
    }

    void Launch(Button owner,string path) {
        if(test)return;
        try {
            if(LauncherCatalog.IsPackagedPath(path) || SystemDesktopIcon.Find(path)!=null) {
                string address=LauncherCatalog.IsPackagedPath(path) ? path : "shell:"+path;
                using(Process.Start(new ProcessStartInfo("explorer.exe","\""+address+"\""){UseShellExecute=true})) {}
            } else {
                if(!File.Exists(path) && !Directory.Exists(path))throw new FileNotFoundException("Ярлык больше недоступен.");
                using(Process.Start(new ProcessStartInfo(path){UseShellExecute=true})) {}
            }
        } catch(Exception ex) {
            var menu=new ContextMenu();
            menu.Items.Add(new MenuItem{Header=ex is FileNotFoundException ? ex.Message : "Не удалось запустить ярлык",IsEnabled=false});
            OpenMenu(owner,menu);
        }
    }
    void Menu(Tile tile) {
        var entry=tile.Entry;
        if(entry.Key=="settings" || entry.Key=="search" || entry.Key=="windows-settings")return;
        var menu=new ContextMenu{MaxHeight=360};
        foreach(var window in entry.Windows) {
            var item=new MenuItem{Header=window.Title,MaxWidth=400};
            item.Click+=(s,e)=>{if(!test)TaskWindows.Focus(window);};
            menu.Items.Add(item);
        }
        if(entry.Pin!=null) {
            if(entry.Windows.Count>0)menu.Items.Add(new Separator());
            var open=new MenuItem{Header="Запустить ярлык"};
            open.Click+=(s,e)=>Launch(tile.Button,entry.Pin);
            menu.Items.Add(open);
            var remove=new MenuItem{Header="Открепить"};
            remove.Click+=(s,e)=>unpin(entry.Pin);
            menu.Items.Add(remove);
        }
        if(menu.Items.Count>0)OpenMenu(tile.Button,menu);
    }
    void OpenMenu(Button anchor,ContextMenu menu) {
        if(test) {anchor.ContextMenu=menu;return;}
        menu.PlacementTarget=anchor;
        menu.Placement=vertical ? System.Windows.Controls.Primitives.PlacementMode.Left :
            System.Windows.Controls.Primitives.PlacementMode.Top;
        menu.IsOpen=true;
    }

    static bool Covers(Bounds frame,Bounds screen) {
        const int tolerance=2;
        return frame.Left<=screen.Left+tolerance && frame.Right>=screen.Right-tolerance &&
            frame.Top<=screen.Top+tolerance && frame.Bottom>=screen.Bottom-tolerance;
    }

    static bool IsFullscreen(bool covers,bool maximized,bool caption,bool exclusive) {
        return exclusive || (covers && (!maximized || !caption));
    }

    bool ForegroundFullscreen() {
        IntPtr foreground=TaskWindows.ForegroundRoot();
        if(foreground==IntPtr.Zero || foreground==handle || foreground==new WindowInteropHelper(studio).Handle ||
           MonitorFromWindow(foreground,0)!=monitor || TaskWindows.IsShellSurface(foreground))return false;
        var display=new DisplayInfo{Size=Marshal.SizeOf(typeof(DisplayInfo))};
        if(!GetMonitorInfo(monitor,ref display))return false;
        Bounds frame;
        bool hasFrame=DwmGetWindowAttribute(foreground,9,out frame,Marshal.SizeOf(typeof(Bounds)))==0 ||
            GetWindowRect(foreground,out frame);
        bool covers=hasFrame && Covers(frame,display.Screen);
        const int captionStyle=0x00c00000;
        bool caption=(GetWindowLong(foreground,-16)&captionStyle)==captionStyle;
        bool maximized=IsZoomed(foreground);
        int notification;
        bool ambiguous=(!caption && !covers) || (covers && maximized && caption);
        bool exclusive=ambiguous && SHQueryUserNotificationState(out notification)==0 && notification==3;
        return IsFullscreen(covers,maximized,caption,exclusive);
    }

    void UpdateVisibility() {
        if(closed || theme==null || test)return;
        var target=MonitorFromWindow(new WindowInteropHelper(studio).Handle,2);
        if(target!=IntPtr.Zero)monitor=target;
        long now=visibilityClock.ElapsedMilliseconds;
        if(search==null && ForegroundFullscreen()) {
            revealAfter=now+360;
            if(IsVisible) {
                CloseWidget();
                Hide();
            }
            return;
        }
        if(!IsVisible && now>=revealAfter) {
            Show();
            if(CanAnimate) {
                rail.BeginAnimation(OpacityProperty,Motion(.30,1,280));
                Reveal(scroll,vertical,8,.35,300);
            }
            Refresh(false);
        }
    }

    void Position() {
        if(test || !IsVisible || handle==IntPtr.Zero || closed || !IsLoaded)return;
        var target=MonitorFromWindow(new WindowInteropHelper(studio).Handle,2);
        if(target!=IntPtr.Zero)monitor=target;
        var display=new DisplayInfo{Size=Marshal.SizeOf(typeof(DisplayInfo))};
        if(!GetMonitorInfo(monitor,ref display))return;
        uint dpiX,dpiY;
        if(GetDpiForMonitor(monitor,0,out dpiX,out dpiY)!=0){dpiX=96;dpiY=96;}
        double scaleX=dpiX/96.0,scaleY=dpiY/96.0;
        var work=display.Work;
        double widthCap=Math.Max(42,(work.Right-work.Left)/scaleX-24);
        double heightCap=Math.Max(42,(work.Bottom-work.Top)/scaleY-24);
        if(!MaxWidth.Equals(widthCap))MaxWidth=widthCap;
        if(!MaxHeight.Equals(heightCap))MaxHeight=heightCap;
        var desired=DockBounds(work,Math.Min(ActualWidth,widthCap),Math.Min(ActualHeight,heightCap),
            DockTheme.EdgeGap,scaleX,scaleY,vertical);
        int width=desired.Right-desired.Left,height=desired.Bottom-desired.Top;
        Bounds current;
        if(GetWindowRect(handle,out current) && !current.Same(desired))
            SetWindowPos(handle,IntPtr.Zero,desired.Left,desired.Top,width,height,0x14); // No activation or Z-order change
    }

    static Bounds DockBounds(Bounds work,double widthDip,double heightDip,double gap,double scaleX,double scaleY,bool vertical) {
        int width=Math.Max(1,(int)Math.Round(widthDip*scaleX));
        int height=Math.Max(1,(int)Math.Round(heightDip*scaleY));
        int left=vertical ? work.Right-width-(int)Math.Round(gap*scaleX) : work.Left+(work.Right-work.Left-width)/2;
        int top=vertical ? work.Top+(work.Bottom-work.Top-height)/2 : work.Bottom-height-(int)Math.Round(gap*scaleY);
        return new Bounds{Left=left,Top=top,Right=left+width,Bottom=top+height};
    }

    internal static void CheckPlacement() {
        var monitors=new[]{
            new Bounds{Left=0,Top=0,Right=1920,Bottom=1032},
            new Bounds{Left=-2560,Top=-120,Right=0,Bottom=1270}
        };
        foreach(var work in monitors) {
            int inset=(int)Math.Round(DockTheme.EdgeGap*1.5);
            var rail=DockBounds(work,600,68,DockTheme.EdgeGap,1.5,1.5,false);
            if(rail.Right-rail.Left!=900 || rail.Bottom-rail.Top!=102 || work.Bottom-rail.Bottom!=inset ||
                rail.Left+rail.Right!=work.Left+work.Right)
                throw new InvalidOperationException("Dock bounds broke on a scaled or offset monitor.");
            rail=DockBounds(work,68,600,DockTheme.EdgeGap,1.5,1.5,true);
            if(rail.Right-rail.Left!=102 || rail.Bottom-rail.Top!=900 || work.Right-rail.Right!=inset ||
               Math.Abs(rail.Top+rail.Bottom-work.Top-work.Bottom)>1)
                throw new InvalidOperationException("Vertical dock bounds broke on a scaled or offset monitor.");
        }
        var fullscreen=new Bounds{Left=0,Top=0,Right=1920,Bottom=1080};
        if(!Covers(fullscreen,fullscreen) || Covers(monitors[0],fullscreen) ||
           IsFullscreen(true,true,true,false) || IsFullscreen(false,false,false,false) ||
           !IsFullscreen(true,false,false,false) || !IsFullscreen(true,true,false,false) ||
           !IsFullscreen(false,false,false,true))
            throw new InvalidOperationException("Maximized and fullscreen windows were not distinguished.");
    }

    List<DockSearchHit> SearchResults(Button owner) {
        var results=new List<DockSearchHit>();
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var tile in tiles) {
            var entry=tile.Entry;
            foreach(var window in entry.Windows)
                results.Add(new DockSearchHit{Name=window.Title,Detail="Открытое окно",Kind=DockSearchKind.Windows,
                    Icon=tile.Image.Source,Open=()=>{if(!test)TaskWindows.Focus(window);}});
            if(entry.Pin!=null && paths.Add(entry.Pin))
                results.Add(FileHit(owner,entry.Name,entry.Pin,"Закреплено",DockSearchKind.Items,tile.Image.Source));
        }
        foreach(var shortcut in desktopItems()) {
            string path=shortcut.Path;
            if((DesktopData.IsDockPin(path) || shortcut.Folder || shortcut.SystemIcon!=null) && paths.Add(path)) {
                string description=shortcut.Folder ? "Папка на рабочем столе" : shortcut.SystemIcon!=null ?
                    "Системный значок" : "Ярлык на рабочем столе";
                results.Add(FileHit(owner,shortcut.Name,path,description,DockSearchKind.Items));
            }
        }
        return results;
    }

    DockSearchHit FileHit(Button owner,string name,string path,string description,DockSearchKind kind,ImageSource icon=null) {
        return new DockSearchHit{Name=name,Detail=description,Path=path,Kind=kind,Icon=icon,
            Open=()=>Launch(owner,path),LoadIcon=()=>{
                using(var bitmap=IsSearchNamespace(path)
                    ? ShellIconArtwork.ReadNamespace(path)
                    : kind==DockSearchKind.Files ? ShellIconArtwork.ReadFileType(path)
                    : Directory.Exists(path) ? ShellIconArtwork.ReadDirectory(path) : ShellIconArtwork.ReadFile(path))
                using(var crop=bitmap==null ? null : IconArt.CropForeground(bitmap))
                    return bitmap==null ? null : IconArt.View(crop ?? bitmap);
            }};
    }
    static bool IsSearchNamespace(string path) {
        return SystemDesktopIcon.Find(path)!=null || LauncherCatalog.IsPackagedPath(path);
    }

    internal static bool SearchMatches(string name,string query) {return DockSearchPane.Rank(name,query.Trim())>=0;}

    void OpenFromKeyboard(bool launcher) {
        if(closed || theme==null)return;
        var shortcut=tiles.FirstOrDefault(tile=>tile.Entry.Key=="search");
        if(shortcut!=null)OpenSearch(shortcut.Button,launcher);
    }

    void OpenSearch(Button owner,bool launcher) {
        CloseWidget();
        if(search!=null) {
            bool same=searchAnchor==owner && searchShowsApps==launcher;
            CloseSearch(same);
            if(same)return;
        }
        var results=SearchResults(owner);
        var shell=theme.Rail();
        shell.CornerRadius=new CornerRadius(19);
        var display=new DisplayInfo{Size=Marshal.SizeOf(typeof(DisplayInfo))};
        uint dpiX=96,dpiY=96;
        if(!test && GetDpiForMonitor(monitor,0,out dpiX,out dpiY)!=0){dpiX=96;dpiY=96;}
        bool knownDisplay=!test && GetMonitorInfo(monitor,ref display);
        double width=570,height=375;
        if(knownDisplay) {
            double workWidth=(display.Work.Right-display.Work.Left)*96.0/dpiX;
            double workHeight=(display.Work.Bottom-display.Work.Top)*96.0/dpiY;
            width=Math.Max(230,Math.Min(width,workWidth-(vertical ? DockTheme.TileSize+60 : 36)));
            height=Math.Max(205,Math.Min(height,workHeight-(vertical ? 36 : DockTheme.TileSize+64)));
        }

        var pane=new DockSearchPane(theme,results,launcher,width,height,()=>CloseSearch(true),()=>CloseSearch(),test,
            test ? null : (Func<string,System.Threading.CancellationToken,Action<string[]>,string[]>)DockFileSearch.Find,
            path=>FileHit(owner,Path.GetFileName(path),path,Path.GetDirectoryName(path),DockSearchKind.Files));
        shell.Child=pane.Surface;
        search=shell;
        searchPane=pane;
        searchAnchor=owner;
        searchShowsApps=launcher;
        shell.HorizontalAlignment=HorizontalAlignment.Center;
        shell.VerticalAlignment=VerticalAlignment.Center;
        shell.Margin=vertical ? new Thickness(0,0,6,0) : new Thickness(0,0,0,6);
        dockSurface.Children.Insert(0,shell);
        if(test)return;
        focusBeforeSearch=TaskWindows.GetForegroundWindow();
        if(!IsVisible)Show();
        SetKeyboardFocusAllowed(true);
        if(!Activate())TaskWindows.ActivateForLauncher(handle);
        pane.FocusInput();
        Position();
        if(CanAnimate)Reveal(shell,vertical,7,.35,260);
        PopulateInstalledApplications(owner,shell,pane,results);
    }

    async void PopulateInstalledApplications(Button owner,Border shell,DockSearchPane pane,List<DockSearchHit> results) {
        try {
            if(launcherCatalog==null || launcherCatalog.IsFaulted)launcherCatalog=Studio.RunInSta(()=>LauncherCatalog.Read());
            var apps=await launcherCatalog;
            if(search!=shell)return;
            foreach(var item in apps)
                results.Add(FileHit(owner,item.Name,item.Path,"Приложение",DockSearchKind.Apps));
            pane.Refresh();
        } catch(Exception ex) {Trace.TraceWarning("Unable to list installed applications: "+ex.Message);}
    }


    void SetKeyboardFocusAllowed(bool allowed) {
        if(handle==IntPtr.Zero || test || closed)return;
        const int extendedStyle=-20,noActivate=0x08000000,toolWindow=0x80;
        int style=GetWindowLong(handle,extendedStyle)|toolWindow;
        SetWindowLong(handle,extendedStyle,allowed ? style&~noActivate : style|noActivate);
    }

    void CloseSearch(bool restoreFocus=false) {
        var current=search;
        search=null;
        searchAnchor=null;
        if(searchPane!=null)searchPane.Closed();
        searchPane=null;
        if(current==null)return;
        dockSurface.Children.Remove(current);
        SetKeyboardFocusAllowed(false);
        if(restoreFocus && IsActive && focusBeforeSearch!=IntPtr.Zero && focusBeforeSearch!=handle)
            TaskWindows.Activate(focusBeforeSearch);
    }

    internal void CheckAttachedSearch() {
        TestItem("search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(search==null || searchPane==null || search.Parent!=dockSurface || dockSurface.Children.Count!=2 || dockSurface.Children[1]!=rail ||
           dockSurface.Orientation!=(vertical ? Orientation.Horizontal : Orientation.Vertical))
            throw new InvalidOperationException("Search did not open on the dock surface.");
        var results=new List<DockSearchHit>{
            new DockSearchHit{Name="Firefox Developer Edition",Detail="Приложение",Kind=DockSearchKind.Apps,Open=()=>{}},
            new DockSearchHit{Name="Firefox",Detail="Ярлык",Kind=DockSearchKind.Items,Open=()=>{}},
            new DockSearchHit{Name="Open Firefox Window",Detail="Открытое окно",Kind=DockSearchKind.Windows,Open=()=>{}}
        };
        var fixture=new DockSearchPane(theme,results,false,570,375,()=>{},()=>{},true);
        fixture.SetQueryForTest("firefox");
        if(fixture.SelectedName!="Firefox" || !fixture.HasVisibleDetails)
            throw new InvalidOperationException("Search did not show an exact match and its details.");
        CloseSearch();
    }

    internal Popup TestWidget {get{return widgetPopup;}}
    internal bool IsSearchOpen {get{return search!=null;}}
    internal bool IsVertical {get{return vertical;}}
    internal int Count {get{return tiles.Count;}}
    internal string[] ItemOrder {get{return tiles.Select(tile=>tile.Entry.Key).ToArray();}}
    internal DockTheme CurrentTheme {get{return theme;}}
    internal FrameworkElement TestRail {get{return rail;}}
    internal Button TestItem(string key) {return tiles.First(tile=>tile.Entry.Key==key).Button;}
    internal int WindowCount(string key) {return tiles.First(tile=>tile.Entry.Key==key).Entry.Windows.Count;}
}
