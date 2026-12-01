using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

internal sealed class Studio {
    const double WindowCornerRadius=40;
    readonly DesktopData data;
    readonly Window window;
    readonly DockSettingsPanel dockSettings;
    DesktopDock dock;
    TaskbarReplacement taskbar;
    readonly bool testMode;
    readonly ListBox shortcuts;
    readonly Image[] samples;
    bool restoreRequested;
    int appliedDesktopSize=48;
    bool appliedHiddenLabels,appliedArrows=true;
    string importedIcon;
    readonly Dictionary<string,ImageBrush> glassBackdrops=new Dictionary<string,ImageBrush>();
    readonly Dictionary<Button,ButtonGlass> glassButtons=new Dictionary<Button,ButtonGlass>();
    ImageBrush previewWallpaper;
    string previewKey;
    List<Shortcut> items=new List<Shortcut>();
    bool ready,loadingSliders,loadingBackground,working,animatePreview;
    readonly Dictionary<string,System.Drawing.Bitmap> previewArtwork=
        new Dictionary<string,System.Drawing.Bitmap>(StringComparer.OrdinalIgnoreCase);
    int colorStop;
    readonly System.Windows.Threading.DispatcherTimer previewTimer=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromMilliseconds(65)};
    readonly System.Windows.Threading.DispatcherTimer saveColorTimer=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromMilliseconds(400)};
    Settings State {get{return data.State;}}
    T Find<T>(string name) where T:FrameworkElement {return (T)window.FindName(name);}
    Button Button(string name) {return Find<Button>(name);}
    static Color ColorOf(string text) {return (Color)ColorConverter.ConvertFromString(text);}
    static SolidColorBrush BrushOf(string text) {return new SolidColorBrush(ColorOf(text));}

    static readonly string[] ThemeKeys={"Canvas","Panel","Inset","Stroke","Ink","Muted","Control","Track","Accent","OnAccent","Thumb","Selection"};
    static readonly Dictionary<string,string[]> Themes=new Dictionary<string,string[]> {
        {"White",new[]{"#EEF2F7","#FFFFFF","#F3F6FA","#D5DFEA","#132239","#52637B","#EAF0F7","#899EB8","#245AC8","#FFFFFF","#FFFFFF","#DAE8FF"}},
        {"Black",new[]{"#0B0C0F","#14161B","#0D0F13","#30343D","#F0F2F6","#ADB5C2","#20232B","#626D80","#C5D1E3","#121B28","#F2F6FF","#2A3444"}},
        {"Blue",new[]{"#09182D","#112643","#0C1E36","#304D71","#F3F8FF","#ADCAE9","#1A3557","#6584AC","#78C7FF","#061A2D","#E1F4FF","#224B72"}}
    };

    void SetBackdrop() {
        string theme=State.InterfaceTheme;
        ImageBrush brush;
        if(!glassBackdrops.TryGetValue(theme,out brush)) {
            brush=new ImageBrush(LiquidBackdrop.Make(theme)){Stretch=Stretch.Fill};
            brush.Freeze();
            glassBackdrops.Add(theme,brush);
        }
        Find<Grid>("GlassRoot").Background=brush;
    }

    void ConnectGlass(DependencyObject visual,Grid root,System.Windows.Media.Effects.ShaderRenderMode? mode) {
        var button=visual as Button;
        if(button!=null) {
            if(!glassButtons.ContainsKey(button)) {
                var glass=ButtonGlass.Attach(button,root,mode);
                if(glass!=null)glassButtons.Add(button,glass);
            }
            return;
        }
        foreach(var child in LogicalTreeHelper.GetChildren(visual).OfType<DependencyObject>())
            ConnectGlass(child,root,mode);
    }

    internal void VerifyGlass() {
        var chrome=WindowChrome.GetWindowChrome(window);
        if(window.WindowStyle!=WindowStyle.None || chrome==null || chrome.CornerRadius!=new CornerRadius(WindowCornerRadius) ||
           chrome.GlassFrameThickness!=new Thickness(0) ||
           new[]{"MinimizeStudio","ResizeStudio","CloseStudio"}.Any(name=>!WindowChrome.GetIsHitTestVisibleInChrome(Button(name))))
            throw new InvalidOperationException("The rounded chrome or its controls were not connected.");
        if(!DesktopGlass.HasRoundedRegion(window,WindowCornerRadius))
            throw new InvalidOperationException("The native window region did not use the wider corner radius.");
        if(glassButtons.Count<29)throw new InvalidOperationException("Missing glass for settings controls. Attached: "+glassButtons.Count);
        foreach(var name in new[]{"ThemeBlue","Lacquer","Apply"}) {
            var button=Button(name);
            var clip=(Grid)button.Template.FindName("glassClip",button);
            var optics=(Grid)button.Template.FindName("glassOptics",button);
            var label=(ContentPresenter)button.Template.FindName("label",button);
            var light=(Border)button.Template.FindName("glassReflection",button);
            if(!(clip.Clip is RectangleGeometry) || clip.IsHitTestVisible || label.Effect!=null ||
               label.Parent==clip || !clip.RenderTransform.Value.IsIdentity)
                throw new InvalidOperationException("Only the stationary button surface should refract light: "+name);
            if(name!="ThemeBlue")continue;
            glassButtons[button].Track(new Point(clip.ActualWidth*.25,clip.ActualHeight*.5));
            var shader=optics.Effect as GlassMotionEffect;
            if(shader==null || Math.Abs(shader.Focus.X-.25)>.01)
                throw new InvalidOperationException("The button did not load the restored glass shader.");
            var texture=(Border)button.Template.FindName("glassTexture",button);
            var image=texture.Background as ImageBrush;
            if(image==null || image.ImageSource==null || image.Viewbox.Width>=.8)
                throw new InvalidOperationException("The shader did not sample the button's backdrop.");
            glassButtons[button].Track(new Point(clip.ActualWidth*.75,clip.ActualHeight*.5));
            if(Math.Abs(shader.Focus.X-.75)>.01 || Math.Abs(((RadialGradientBrush)light.Background).Center.X-.75)>.01)
                throw new InvalidOperationException("The reflection stopped tracking the pointer.");
            glassButtons[button].Fade(0,0);
        }
    }

    internal void SetTheme(string requested,bool animate,bool save) {
        var theme=Themes.ContainsKey(requested ?? "") ? requested : "Black";
        if(save && State.InterfaceTheme==theme)return;
        State.InterfaceTheme=theme;
        var palette=Themes[theme];
        for(int i=0;i<ThemeKeys.Length;i++) {
            string token=ThemeKeys[i];
            Color color=ColorOf(palette[i]);
            var previous=window.Resources[token] as SolidColorBrush;
            var brush=new SolidColorBrush(color);
            if(animate && SystemParameters.ClientAreaAnimation && previous!=null && previous.Color!=color)
                brush.BeginAnimation(SolidColorBrush.ColorProperty,new ColorAnimation(previous.Color,color,TimeSpan.FromMilliseconds(260)){
                    EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
            window.Resources[token]=brush;
        }
        foreach(var name in Themes.Keys) {
            var button=Button("Theme"+name);
            SetActive(button,name==theme);
            System.Windows.Automation.AutomationProperties.SetItemStatus(button,name==theme ? "Выбрана" : "");
        }
        var handle=new WindowInteropHelper(window).Handle;
        if(handle!=IntPtr.Zero) DesktopGlass.Dark(handle,theme!="White");
        SetBackdrop();
        if(animate) Rise(Find<Grid>("Workspace"),5,0,245);
        if(save)data.Save();
    }
    void SetActive(Button button,bool active) {
        button.SetResourceReference(Control.BackgroundProperty,active ? "Accent" : "Control");
        button.SetResourceReference(Control.ForegroundProperty,active ? "OnAccent" : "Ink");
    }
    static void Rise(UIElement target,double distance,int delay,int duration) {
        if(!SystemParameters.ClientAreaAnimation)return;
        var offset=target.RenderTransform as TranslateTransform;
        if(offset==null || offset.IsFrozen){offset=new TranslateTransform();target.RenderTransform=offset;}
        offset.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(distance,0,TimeSpan.FromMilliseconds(duration)) {
            BeginTime=TimeSpan.FromMilliseconds(delay),EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},
            FillBehavior=FillBehavior.Stop});
    }
    public Studio(DesktopData data,bool testMode=false) {
        this.testMode=testMode;
        this.data=data;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Studio.xaml")) window=(Window)XamlReader.Load(stream);
        Find<TextBlock>("StudioVersion").Text="Оформление рабочего стола · "+Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
        ConnectWindowControls();
        SetTheme(State.InterfaceTheme,false,false);
        foreach(var name in Themes.Keys) {
            string choice=name;
            On("Theme"+choice,()=>SetTheme(choice,true,true));
        }
        shortcuts=Find<ListBox>("Shortcuts");
        samples=new[]{Find<Image>("SampleA"),Find<Image>("SampleB"),Find<Image>("SampleC")};
        foreach(var preview in samples)RenderOptions.SetBitmapScalingMode(preview,BitmapScalingMode.HighQuality);
        window.DpiChanged+=(s,e)=>{if(ready)QueuePreview(false);};
        window.Closing+=(s,e)=>{
            if(working){e.Cancel=true;Status("Подождите, пока завершится операция с ярлыками.");return;}
            Safe(FlushColor);
        };
        window.Closed+=(s,e)=>{
            ready=false;previewTimer.Stop();saveColorTimer.Stop();
            Safe(CloseDock);
            InvalidateArtwork();
        };
        window.SourceInitialized+=(s,e)=>{
            var handle=new WindowInteropHelper(window).Handle;
            DesktopGlass.Dark(handle,State.InterfaceTheme!="White");
            DesktopGlass.HideBorder(handle);
        };
        window.Loaded+=(s,e)=> {
            var root=Find<Grid>("GlassRoot");
            System.Windows.Media.Effects.ShaderRenderMode? mode=null;
            if(testMode)mode=System.Windows.Media.Effects.ShaderRenderMode.SoftwareOnly;
            else if((RenderCapability.Tier>>16)>0 && RenderCapability.IsPixelShaderVersionSupported(2,0))
                mode=System.Windows.Media.Effects.ShaderRenderMode.HardwareOnly;
            ConnectGlass(root,root,mode);
            var panel=Find<Grid>("Surface");
            Animate(panel,UIElement.OpacityProperty,0,1,330);
            Rise(panel,11,0,330);
            ready=true;
            Refresh();
            Safe(()=>{
                if(!testMode) {
                    DesktopView.Read(out appliedDesktopSize,out appliedHiddenLabels);
                    Find<Slider>("DesktopSize").Value=appliedDesktopSize;
                    Find<CheckBox>("HideDesktopLabels").IsChecked=appliedHiddenLabels;
                    appliedArrows=!ShortcutArrows.IsHidden();
                    Find<CheckBox>("ShowShortcutArrows").IsChecked=appliedArrows;
                }
            });
            Safe(()=>{
                if(!testMode)TaskbarReplacement.Recover();
                ApplyDock(DockTheme.Find(State.DockTheme));
            });
        };
        // The list routes checkbox state changes without separate handlers per row.
        shortcuts.AddHandler(CheckBox.CheckedEvent,new RoutedEventHandler((s,e)=>{if(ready) QueuePreview(true);}));
        shortcuts.AddHandler(CheckBox.UncheckedEvent,new RoutedEventHandler((s,e)=>{if(ready) QueuePreview(true);}));
        shortcuts.SelectionChanged+=(s,e)=>{if(ready) QueuePreview(true);};
        On("Refresh",Refresh);
        On("JumpToShortcuts",()=>shortcuts.BringIntoView());
        dockSettings=new DockSettingsPanel(State,data.Save,Chosen,ApplyDock,testMode);
        Find<ContentControl>("DockEditor").Content=dockSettings.Surface;
        On("All",()=>SelectAll(true));
        On("None",()=>SelectAll(false));
        BuildIconThemes();
        On("ColorA",()=>SelectStop(0,true));
        On("ColorB",()=>SelectStop(1,true));
        InitializeColorEditor();
        On("Apply",ApplyDesktopChanges);
        On("ApplyDesktopView",ApplyDesktopView);
        var size=Find<Slider>("DesktopSize");
        size.ValueChanged+=(s,e)=>Find<TextBlock>("DesktopSizeValue").Text=Math.Round(size.Value)+" px";
        Find<TextBlock>("DesktopSizeValue").Text=Math.Round(size.Value)+" px";
        On("Custom",Custom);
        On("ImportPng",ImportPng);
        On("Restore",()=>{
            if(restoreRequested || RequireSelection())StageIcon(null,!restoreRequested);
        });
    }
    void ApplyDock(DockTheme theme) {
        if(testMode)return;
        if(theme==null) {CloseDock();return;}
        try {
            if(dock==null) {
                TaskbarReplacement lease=null;
                lease=TaskbarReplacement.Start(()=>window.Dispatcher.BeginInvoke(new Action(()=>{
                    if(lease!=taskbar)return;
                    Safe(()=>{
                        CloseDock();
                        Status("Управление доком завершилось. Панель Windows возвращена.");
                    });
                })));
                taskbar=lease;
                dock=new DesktopDock(window,ShowSettings,dockSettings.Unpin,paths=>data.NewIconSession().DockArt(paths),data.DockPinTarget,()=>items);
                dock.Closed+=(s,e)=>{
                    if(dock!=s)return;
                    dock=null;
                    Safe(CloseDock);
                };
            }
            dock.Apply(theme,dockSettings.Pins,State.DockVertical,State.DockWidgets);
        } catch {
            CloseDock();
            throw;
        }
    }
    void CloseDock() {
        var open=dock;
        var lease=taskbar;
        dock=null;
        taskbar=null;
        try {if(open!=null)open.Close();}
        finally {if(lease!=null)lease.Dispose();}
    }
    void ShowSettings() {
        if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;
        window.Activate();
    }
    void BuildIconThemes() {
        var list=Find<StackPanel>("IconThemes");
        foreach(var preset in IconPreset.All) {
            var button=ThemeRow.Create(preset.Name,preset.Description,preset.Preview(),"Тема значков «"+preset.Name+"»");
            button.Name=preset.Id;
            window.RegisterName(preset.Id,button);
            list.Children.Add(button);
            On(preset.Id,()=>{
                if(!preset.KeepOpacity)State.IconBackgroundTransparency=preset.Id=="Lacquer" ? (int?)68 : null;
                Palette(preset.Colors);
            });
        }
        MarkIconTheme();
    }
    void MarkIconTheme() {
        foreach(var preset in IconPreset.All)ThemeRow.SetSelected(Button(preset.Id),preset.Matches(State.Gradient));
    }
    internal void CheckDock(Shortcut fixture) {
        var item=items.First(option=>String.Equals(option.Path,fixture.Path,StringComparison.OrdinalIgnoreCase));
        item.Selected=true;
        try {
            if(State.DockTheme!=null || State.DockWidgets!=DockWidgets.None || dockSettings.Pins.Length!=0 || dock!=null)
                throw new InvalidOperationException("Old taskbar settings created a dock.");
            string before=File.ReadAllText(fixture.Path);
            dockSettings.Choose(DockTheme.All[2]);
            dockSettings.SetVertical(true);
            dockSettings.PinSelected();
            dockSettings.PinSelected();
            dockSettings.SetWidget(DockWidgets.Tray,true);
            dockSettings.SetWidget(DockWidgets.Volume,true);
            dockSettings.SetWidget(DockWidgets.Clock,true);
            dockSettings.SetWidget(DockWidgets.Volume,false);
            var loaded=new DesktopData(Path.GetDirectoryName(fixture.Path),Path.GetDirectoryName(fixture.Path)).State;
            if(loaded.DockTheme!="Orchid" || !loaded.DockVertical || loaded.DockWidgets!=(DockWidgets.Tray|DockWidgets.Clock) ||
               loaded.DockPins.Length!=1 || loaded.DockPins[0]!=item.Path ||
                File.ReadAllText(fixture.Path)!=before || dock!=null)
                throw new InvalidOperationException("Dock preferences changed the source fixture or did not persist.");
            dockSettings.Unpin(item.Path.ToUpperInvariant());
            dockSettings.SetVertical(false);
            dockSettings.SetWidget(DockWidgets.Tray,false);
            dockSettings.SetWidget(DockWidgets.Clock,false);
            dockSettings.Choose(null);
            if(State.DockTheme!=null || dockSettings.Pins.Length!=0)
                throw new InvalidOperationException("Dock controls did not clear settings.");
        } finally {item.Selected=false;}
    }
    void ConnectWindowControls() {
        WindowChrome.SetWindowChrome(window,new WindowChrome{
            CaptionHeight=33,ResizeBorderThickness=new Thickness(6),
            CornerRadius=new CornerRadius(WindowCornerRadius),GlassFrameThickness=new Thickness(0),
            UseAeroCaptionButtons=false
        });
        foreach(string name in new[]{"MinimizeStudio","ResizeStudio","CloseStudio"})
            WindowChrome.SetIsHitTestVisibleInChrome(Button(name),true);
        On("MinimizeStudio",()=>window.WindowState=WindowState.Minimized);
        On("ResizeStudio",()=>window.WindowState=window.WindowState==WindowState.Maximized
            ? WindowState.Normal : WindowState.Maximized);
        On("CloseStudio",()=>window.Close());
        window.StateChanged+=(s,e)=>{
            bool maximized=window.WindowState==WindowState.Maximized;
            var resize=Button("ResizeStudio");
            resize.ToolTip=maximized ? "Восстановить" : "Развернуть";
            System.Windows.Automation.AutomationProperties.SetName(resize,(string)resize.ToolTip);
            Find<System.Windows.Shapes.Path>("ResizeGlyph").Data=Geometry.Parse(maximized
                ? "M 3,1 H 11 V 9 H 9 M 1,3 H 9 V 11 H 1 Z"
                : "M 1,1 H 11 V 11 H 1 Z");
        };
    }
    public Window Window {get{return window;}}
    static void Animate(UIElement element,DependencyProperty property,double from,double to,int ms) {
        if(!SystemParameters.ClientAreaAnimation)return;
        element.BeginAnimation(property,new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms)){
            EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
    }
    void Status(string message) {
        var status=Find<TextBlock>("Status");
        if(status.Text==message)return;
        status.Text=message;
        Animate(status,UIElement.OpacityProperty,.38,1,180);
    }
    void Safe(Action action) {try {action();}catch(Exception ex){Status(ex.Message);}}
    void On(string name,Action action) {Button(name).Click+=(s,e)=>Safe(action);}
    IEnumerable<Shortcut> Chosen() {return items.Where(x=>x.Selected);}
    void Refresh() {
        InvalidateArtwork();
        var checkedPaths=new HashSet<string>(Chosen().Select(x=>x.SelectionPath),StringComparer.OrdinalIgnoreCase);
        items=data.List(true);
        var wallpaper=testMode ? null : ReadWallpaper();
        previewWallpaper=wallpaper==null ? null : new ImageBrush(wallpaper){Stretch=Stretch.UniformToFill};
        if(previewWallpaper!=null)previewWallpaper.Freeze();
        foreach(var item in items) item.Selected=checkedPaths.Contains(item.SelectionPath);
        shortcuts.ItemsSource=items;
        Preview(false);
        int programs=items.Count(item=>item.Executable);
        Status(items.Count==0 ? "На рабочем столе нет ярлыков для оформления." : "Доступно для оформления: "+items.Count+
            (programs==0 ? "" : " · .exe через ярлыки: "+programs));
    }
    void SelectAll(bool value) {
        foreach(var item in items) item.Selected=value;
        shortcuts.Items.Refresh();
        Preview(false);
    }
    void Palette(string[] colors) {
        StageIcon(null,false);
        previewTimer.Stop();
        saveColorTimer.Stop();
        State.Gradient=(string[])colors.Clone();
        MarkIconTheme();
        LoadBackgroundSlider();
        data.Save();
        SelectStop(colorStop,false);
        Preview(true);
    }
    Slider ColorScale(string name) {return Find<Slider>(name);}
    internal static Color Hsl(double hue,double saturation,double lightness) {
        hue=(hue%360)/60;
        saturation/=100;
        lightness/=100;
        double chroma=(1-Math.Abs(2*lightness-1))*saturation;
        double x=chroma*(1-Math.Abs(hue%2-1)), floor=lightness-chroma/2;
        double[] rgb;
        if(hue<1)rgb=new[]{chroma,x,0};
        else if(hue<2)rgb=new[]{x,chroma,0};
        else if(hue<3)rgb=new[]{0,chroma,x};
        else if(hue<4)rgb=new[]{0,x,chroma};
        else if(hue<5)rgb=new[]{x,0,chroma};
        else rgb=new[]{chroma,0,x};
        return Color.FromRgb((byte)Math.Round((rgb[0]+floor)*255),
            (byte)Math.Round((rgb[1]+floor)*255),(byte)Math.Round((rgb[2]+floor)*255));
    }
    void LoadBackgroundSlider() {
        var slider=Find<Slider>("IconBackgroundTransparency");
        loadingBackground=true;
        try {slider.Value=IconArt.BackgroundTransparency(State.Gradient,State.IconBackgroundTransparency);}
        finally {loadingBackground=false;}
        Find<TextBlock>("BackgroundTransparencyValue").Text=((int)slider.Value)+"%";
    }
    void InitializeColorEditor() {
        LoadBackgroundSlider();
        Find<Slider>("IconBackgroundTransparency").ValueChanged+=(s,e)=>{
            if(loadingBackground)return;
            State.IconBackgroundTransparency=(int)e.NewValue;
            Find<TextBlock>("BackgroundTransparencyValue").Text=State.IconBackgroundTransparency.Value+"%";
            QueuePreview(false);
            saveColorTimer.Stop();
            saveColorTimer.Start();
        };
        var spectrum=new LinearGradientBrush{StartPoint=new Point(0,.5),EndPoint=new Point(1,.5)};
        for(int i=0;i<=6;i++)spectrum.GradientStops.Add(new GradientStop(Hsl(i*60,100,50),i/6d));
        ColorScale("Hue").Background=spectrum;
        foreach(string name in new[]{"Hue","Saturation","Lightness"})
            ColorScale(name).ValueChanged+=(s,e)=>{if(!loadingSliders)Safe(ReadSliders);};
        previewTimer.Tick+=(s,e)=>{
            previewTimer.Stop();
            bool animate=animatePreview;animatePreview=false;
            Safe(()=>Preview(animate));
        };
        saveColorTimer.Tick+=(s,e)=>Safe(FlushColor);
        SelectStop(0,false);
    }
    void SelectStop(int index,bool animate) {
        if(animate && index==colorStop)return;
        colorStop=index;
        var color=System.Drawing.ColorTranslator.FromHtml(State.Gradient[index]);
        loadingSliders=true;
        try {
            ColorScale("Hue").Value=color.GetHue();
            ColorScale("Saturation").Value=color.GetSaturation()*100;
            ColorScale("Lightness").Value=color.GetBrightness()*100;
        } finally {loadingSliders=false;}
        for(int i=0;i<2;i++){
            var button=Button(i==0 ? "ColorA" : "ColorB");
            button.SetResourceReference(Control.BorderBrushProperty,i==index ? "Thumb" : "Stroke");
            button.BorderThickness=new Thickness(i==index ? 2 : 1);
            System.Windows.Automation.AutomationProperties.SetItemStatus(button,i==index ? "Выбран" : "");
        }
        UpdateSliders();
        if(animate) {
            var editor=Find<Grid>("ColorEditor");
            Animate(editor,UIElement.OpacityProperty,.52,1,190);
            Rise(editor,5,0,230);
        }
    }
    void UpdateSliders() {
        double hue=ColorScale("Hue").Value,saturation=ColorScale("Saturation").Value,light=ColorScale("Lightness").Value;
        Find<TextBlock>("HueValue").Text=Math.Round(hue)+"°";
        Find<TextBlock>("SaturationValue").Text=Math.Round(saturation)+"%";
        Find<TextBlock>("LightnessValue").Text=Math.Round(light)+"%";
        ColorScale("Saturation").Background=new LinearGradientBrush(Hsl(hue,0,light),Hsl(hue,100,light),0);
        var luminanceRamp=new LinearGradientBrush(Colors.Black,Colors.White,0);
        luminanceRamp.GradientStops.Insert(1,new GradientStop(Hsl(hue,saturation,50),.5));
        ColorScale("Lightness").Background=luminanceRamp;
    }
    void ReadSliders() {
        StageIcon(null,false);
        var color=Hsl(ColorScale("Hue").Value,ColorScale("Saturation").Value,ColorScale("Lightness").Value);
        if(!State.IconBackgroundTransparency.HasValue)
            State.IconBackgroundTransparency=IconArt.BackgroundTransparency(State.Gradient,null);
        State.Gradient[colorStop]=String.Format("#{0:X2}{1:X2}{2:X2}",color.R,color.G,color.B);
        MarkIconTheme();
        UpdateSliders();
        PaintSwatch(colorStop);
        QueuePreview(false);
        saveColorTimer.Stop();
        saveColorTimer.Start();
    }
    void FlushColor() {
        if(!saveColorTimer.IsEnabled)return;
        saveColorTimer.Stop();
        data.Save();
    }
    void PaintSwatch(int index) {
        var button=Button(index==0 ? "ColorA" : "ColorB");
        var c=ColorOf(State.Gradient[index]);
        button.Background=new SolidColorBrush(c);
        double luminance=(.2126*LinearChannel(c.R)+.7152*LinearChannel(c.G)+.0722*LinearChannel(c.B));
        button.Foreground=luminance>.18 ? BrushOf("#10131C") : Brushes.White;
    }
    static double LinearChannel(byte component) {
        double value=component/255d;
        return value<=.04045 ? value/12.92 : Math.Pow((value+.055)/1.055,2.4);
    }

    void QueuePreview(bool animate) {
        animatePreview|=animate;
        if(!previewTimer.IsEnabled)previewTimer.Start();
    }
    void Preview(bool animate) {
        previewTimer.Stop();animatePreview=false;
        var focused=shortcuts.SelectedItem as Shortcut;
        var picks=(focused==null ? Chosen() : new[]{focused}.Concat(Chosen())).Concat(items).Distinct().Take(3).ToList();
        var scale=PresentationSource.FromVisual(window);
        int resolution=PreviewResolution(scale==null ? 1 : scale.CompositionTarget.TransformToDevice.M11);
        var key=String.Join("|",State.Gradient)+"|"+State.IconBackgroundTransparency+"|"+resolution+"|"+
            String.Join("|",picks.Select(item=>item.Path));
        if(key==previewKey)return;
        previewKey=key;
        using(var renderer=new IconArt.TileRenderer(State.Gradient,resolution,State.IconBackgroundTransparency))
        for(int i=0;i<samples.Length;i++) {
            var item=i<picks.Count ? picks[i] : null;
            using(var image=renderer.Render(PreviewArtwork(item),item==null ? i==1 : item.Web,
                item==null ? null : item.Name))
                samples[i].Source=IconArt.View(image);
        }
        var left=ColorOf(State.Gradient[0]);var right=ColorOf(State.Gradient[1]);
        left.A=90;right.A=72;
        var stage=Find<Border>("Stage");
        var backdrop=new LinearGradientBrush(left,right,25);
        var previous=stage.Background as LinearGradientBrush;
        if(animate && SystemParameters.ClientAreaAnimation && previous!=null) {
            for(int i=0;i<2;i++)backdrop.GradientStops[i].BeginAnimation(GradientStop.ColorProperty,
                new ColorAnimation(previous.GradientStops[i].Color,backdrop.GradientStops[i].Color,TimeSpan.FromMilliseconds(270)){
                    FillBehavior=FillBehavior.Stop});
        }
        stage.Background=previewWallpaper==null ? (Brush)backdrop : previewWallpaper;
        PaintSwatch(0);
        PaintSwatch(1);
        if(animate) for(int i=0;i<samples.Length;i++) {
            Animate(samples[i],UIElement.OpacityProperty,.45,1,230);
            Rise(samples[i],7,i*32,245);
        }
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern bool SystemParametersInfo(uint action,uint size,System.Text.StringBuilder value,uint flags);

    static BitmapSource ReadWallpaper() {
        var path=new System.Text.StringBuilder(512);
        if(!SystemParametersInfo(0x73,(uint)path.Capacity,path,0) || path.Length==0)return null;
        try {
            using(var stream=File.OpenRead(path.ToString())) {
                var image=new BitmapImage();
                image.BeginInit();
                image.StreamSource=stream;
                image.CacheOption=BitmapCacheOption.OnLoad;
                image.DecodePixelWidth=560;
                image.EndInit();
                image.Freeze();
                return image;
            }
        } catch(IOException){return null;}
        catch(UnauthorizedAccessException){return null;}
        catch(NotSupportedException){return null;}
        catch(System.IO.FileFormatException){return null;}
    }

    void StageIcon(string path,bool restore) {
        importedIcon=path;
        restoreRequested=restore;
        var message=Find<TextBlock>("IconDraft");
        message.Text=restore ? "При применении восстановятся значки отмеченных ярлыков." :
            path==null ? "" : "Выбран файл "+Path.GetFileName(path);
        message.Visibility=String.IsNullOrEmpty(message.Text) ? Visibility.Collapsed : Visibility.Visible;
        var button=Button("Restore");
        button.Content=restore ? "Отменить восстановление" : "Вернуть оригиналы";
        ThemeRow.SetSelected(button,restore);
    }

    void ApplyDesktopView() {
        int size=(int)Math.Round(Find<Slider>("DesktopSize").Value);
        bool hide=Find<CheckBox>("HideDesktopLabels").IsChecked==true;
        bool arrows=Find<CheckBox>("ShowShortcutArrows").IsChecked==true;
        bool geometry=size!=appliedDesktopSize || hide!=appliedHiddenLabels;
        bool marking=arrows!=appliedArrows;
        if(!geometry && !marking){Status("Вид рабочего стола уже применён.");return;}
        bool geometrySaved=false,markingSaved=false;
        RunIconOperation("Настраиваю вид рабочего стола…",session=>{
            var messages=new List<string>();
            if(geometry) {
                try {
                    if(!testMode)DesktopView.Apply(size,hide);
                    geometrySaved=true;
                    messages.Add("Размер и названия применены.");
                } catch(Exception ex){messages.Add(ex.Message);}
            }
            if(marking) {
                int result=testMode ? 0 : ShortcutArrows.Request(!arrows);
                markingSaved=result==0;
                if(markingSaved && !testMode)ShortcutArrows.Refresh();
                messages.Add(markingSaved ? "Настройка стрелки применена." :
                    result==3 ? "Подтверждение прав отменено." :
                    result==4 ? "Белую метку настраивает другое приложение." : "Windows не применила настройку стрелки.");
            }
            return String.Join(" ",messages);
        },()=>{
            if(geometrySaved){appliedDesktopSize=size;appliedHiddenLabels=hide;}
            if(markingSaved)appliedArrows=arrows;
        });
    }

    bool RequireSelection() {
        if(Chosen().Any())return true;
        Status("Отметьте ярлыки в списке.");
        return false;
    }

    void ApplyDesktopChanges() {
        if(!RequireSelection())return;
        FlushColor();
        var selected=Chosen().ToArray();
        bool restore=restoreRequested;
        string custom=importedIcon;
        var palette=(string[])State.Gradient.Clone();
        int transparency=(int)Math.Round(Find<Slider>("IconBackgroundTransparency").Value);
        bool iconsSaved=false;
        RunIconOperation(restore ? "Восстанавливаю отмеченные значки…" : "Сохраняю исходники и готовлю PNG…",session=>{
            string result=restore ? session.Restore(selected) : session.Apply(selected,palette,custom,transparency);
            iconsSaved=result.IndexOf(". Ошибки (",StringComparison.Ordinal)<0;
            return result;
        },()=>{
            if(iconsSaved && (restore || custom!=null) && restoreRequested==restore && importedIcon==custom)
                StageIcon(null,false);
        });
    }
    void Custom() {
        if(!RequireSelection())return;
        var dialog=new Microsoft.Win32.OpenFileDialog{Filter="Значок Windows (*.ico)|*.ico"};
        if(dialog.ShowDialog(window)!=true)return;
        using(var check=new System.Drawing.Icon(dialog.FileName)) {}
        StageIcon(dialog.FileName,false);
    }
    void ImportPng() {
        if(!RequireSelection())return;
        var dialog=new Microsoft.Win32.OpenFileDialog{Filter="Изображение PNG (*.png)|*.png"};
        if(dialog.ShowDialog(window)!=true)return;
        using(var check=new System.Drawing.Bitmap(dialog.FileName)) {}
        StageIcon(dialog.FileName,false);
    }

    void InvalidateArtwork() {
        previewKey=null;
        foreach(var image in previewArtwork.Values)if(image!=null)image.Dispose();
        previewArtwork.Clear();
    }
    internal static int PreviewResolution(double scale) {
        if(scale<=1.25)return 144;
        if(scale<=1.75)return 192;
        if(scale<=2.4)return 256;
        return 320;
    }
    System.Drawing.Bitmap PreviewArtwork(Shortcut shortcut) {
        if(shortcut==null)return null;
        System.Drawing.Bitmap artwork;
        if(previewArtwork.TryGetValue(shortcut.Path,out artwork))return artwork;
        if(previewArtwork.Count>=12) {
            foreach(var image in previewArtwork.Values)if(image!=null)image.Dispose();
            previewArtwork.Clear();
        }
        try {artwork=data.Artwork(shortcut,true);}
        catch(Exception ex) {
            if(!(ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException ||
                 ex is COMException || ex is System.Security.SecurityException))throw;
            Trace.TraceWarning("Shortcut preview unavailable: "+ex.Message);
            artwork=null;
        }
        previewArtwork[shortcut.Path]=artwork;
        return artwork;
    }
    internal static System.Threading.Tasks.Task<T> RunInSta<T>(Func<T> action) {
        var completion=new System.Threading.Tasks.TaskCompletionSource<T>(
            System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        var worker=new Thread(()=>{
            try {completion.SetResult(action());}
            catch(Exception ex){completion.SetException(ex);}
        });
        worker.IsBackground=true;
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        return completion.Task;
    }
    async void RunIconOperation(string pending,Func<DesktopData,string> operation,Action completed) {
        if(working)return;
        working=true;
        var actions=new[]{"Apply","Custom","ImportPng","Restore","ApplyDesktopView"};
        foreach(string name in actions)Button(name).IsEnabled=false;
        Status(pending);
        string result;
        try {result=await RunInSta(()=>operation(data.NewIconSession())).ConfigureAwait(false);}
        catch(Exception ex){result=ex.Message;}
        await window.Dispatcher.InvokeAsync(()=>{
            working=false;
            foreach(string name in actions)Button(name).IsEnabled=true;
            Safe(()=>{
                completed();
                Refresh();
                Status(result);
            });
        });
    }

}
internal static class DesktopGlass {
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int left,int top,int right,int bottom);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);
    [DllImport("gdi32.dll")] static extern bool PtInRegion(IntPtr region,int x,int y);
    [DllImport("gdi32.dll")] static extern int GetRgnBox(IntPtr region,out RegionBounds bounds);
    [StructLayout(LayoutKind.Sequential)] struct RegionBounds {public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr window,IntPtr region);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    internal static bool HasRoundedRegion(Window window,double radius) {
        var handle=new WindowInteropHelper(window).Handle;
        double scale=PresentationSource.FromVisual(window).CompositionTarget.TransformToDevice.M11;
        // WindowChrome uses the specified size as the diameter of the native corner ellipse.
        int outside=(int)Math.Round(radius*scale*.10),inside=(int)Math.Round(radius*scale*.28);
        IntPtr region=CreateRectRgn(0,0,0,0);
        if(region==IntPtr.Zero)return false;
        try {
            RegionBounds bounds;
            if(GetWindowRgn(handle,region)<=1 || GetRgnBox(region,out bounds)<=1)return false;
            return !PtInRegion(region,bounds.Left+outside,bounds.Top+outside) &&
                !PtInRegion(region,bounds.Right-1-outside,bounds.Top+outside) &&
                !PtInRegion(region,bounds.Left+outside,bounds.Bottom-1-outside) &&
                !PtInRegion(region,bounds.Right-1-outside,bounds.Bottom-1-outside) &&
                PtInRegion(region,bounds.Left+inside,bounds.Top+inside);
        } finally {DeleteObject(region);}
    }

    public static void HideBorder(IntPtr hwnd) {
        int none=unchecked((int)0xfffffffe);
        DwmSetWindowAttribute(hwnd,34,ref none,4);
    }
    public static void Dark(IntPtr hwnd,bool dark) {try {int on=dark ? 1 : 0;if(DwmSetWindowAttribute(hwnd,20,ref on,4)!=0) DwmSetWindowAttribute(hwnd,19,ref on,4);}catch(EntryPointNotFoundException){}}
}
internal static class Program {
    [STAThread]
    static int Main(string[] args) {
        if(args.Length==3 && args[0]=="--taskbar-replacement")return TaskbarReplacement.Run(args[1],args[2]);
        if(args.Length==2 && args[0]=="--shortcut-arrows" && (args[1]=="hide" || args[1]=="show"))
            return ShortcutArrows.Apply(args[1]=="hide");
        if(args.Length==2 && args[0]=="--write-shared-icons") return DesktopData.WriteSharedElevated(args[1]);
        bool test=args.Length>0 && args[0]=="--smoke";
        string report=test && args.Length>1 ? args[1] : null;
        try {
            AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges",false);
            var application=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
            if(test) {
                string temp=Path.Combine(Path.GetTempPath(),"DesktopStudio-"+Guid.NewGuid().ToString("N"));
                try {
                    Directory.CreateDirectory(temp);
                    string settingsFile=Path.Combine(temp,"settings.json");
                    File.WriteAllText(settingsFile,"{\"InterfaceTheme\":\"Blue\",\"Visible\":true,\"Pins\":[\"old.lnk\"],\"Edge\":\"Top\",\"IconBackgroundTransparency\":42}");
                    var data=new DesktopData(temp,temp,"");
                    if(data.State.InterfaceTheme!="Blue" || data.State.IconBackgroundTransparency!=42)
                        throw new InvalidOperationException("Existing shortcut settings were lost.");
                    data.Save();
                    if(File.ReadAllText(settingsFile).Contains("\"Pins\""))
                        throw new InvalidOperationException("Obsolete panel settings were saved.");
                    if(!DesktopData.SharedScopeCheck())throw new InvalidOperationException("Shared shortcut scope check failed.");
                    string path=Path.Combine(temp,"Test.url");File.WriteAllText(path,"[InternetShortcut]\r\nURL=https://example.com/\r\n");
                    if(!data.Apply(new[]{new Shortcut{Path=path}},data.State.Gradient,null).StartsWith("Обновлено: 1") ||
                       !data.Restore(new[]{new Shortcut{Path=path}}).StartsWith("Восстановлено: 1") || File.ReadAllText(path).Contains("IconFile"))
                        throw new InvalidOperationException("URL theme test failed.");
                    dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                    string steamFixture=Path.Combine(temp,"SteamFixtures");
                    Directory.CreateDirectory(steamFixture);
                    var steamData=new DesktopData(Path.Combine(steamFixture,"settings"),steamFixture,"");
                    string steamSource=Path.Combine(steamFixture,"steam-game.ico");
                    using(var gameSymbol=new System.Drawing.Bitmap(128,128)) {
                        using(var paint=System.Drawing.Graphics.FromImage(gameSymbol)){
                            paint.FillEllipse(System.Drawing.Brushes.White,11,11,106,106);
                            paint.FillRectangle(System.Drawing.Brushes.Black,54,20,20,88);
                        }
                        IconArt.Save(gameSymbol,steamSource);
                    }
                    const string steamUrl="steam://rungameid/12345";
                    string steamPath=Path.Combine(steamFixture,"Game.url");
                    var steamUrlItem=new Shortcut{Path=steamPath};
                    File.WriteAllText(steamPath,"[InternetShortcut]\r\nURL="+steamUrl+"\r\nIconFile=steam-game.ico\r\nIconIndex=0\r\n");
                    string steamExe=Path.Combine(steamFixture,"steam.exe");
                    File.Copy(Assembly.GetExecutingAssembly().Location,steamExe);
                    string steamLink=Path.Combine(steamFixture,"Game.lnk");
                    dynamic steamLinkFixture=shell.CreateShortcut(steamLink);
                    steamLinkFixture.TargetPath=steamExe;
                    steamLinkFixture.Arguments="-applaunch 12345";
                    steamLinkFixture.IconLocation=steamSource+",0";
                    steamLinkFixture.Save();
                    var steamItems=new[]{steamUrlItem,new Shortcut{Path=steamLink}};
                    if(!steamData.Apply(steamItems,IconArt.LacquerPalette(),null,68).StartsWith("Обновлено: 2"))
                        throw new InvalidOperationException("Steam icon application failed.");
                    File.Delete(steamSource);
                    var reopened=new DesktopData(Path.Combine(steamFixture,"settings"),steamFixture,"");
                    if(!reopened.Apply(steamItems,IconArt.LacquerPalette(),null,80).StartsWith("Обновлено: 2"))
                        throw new InvalidOperationException("Steam icon reapplication lost its original artwork.");
                    using(var painted=reopened.Artwork(steamUrlItem,false)){
                        if(painted==null || painted.GetPixel(92,128).R<145 || painted.GetPixel(128,128).A<245 ||
                           painted.GetPixel(128,34).A>=120)
                            throw new InvalidOperationException("The Steam logo lost contrast or its independent alpha.");
                    }
                    if(!reopened.Apply(steamItems,IconArt.FrostPalette(),null).StartsWith("Обновлено: 2"))
                        throw new InvalidOperationException("New glass theme failed with Steam game shortcuts.");
                    using(var frosted=reopened.Artwork(steamUrlItem,false)){
                        if(frosted==null || frosted.GetPixel(92,128).R<200 ||
                            frosted.GetPixel(128,128).A<245 || frosted.GetPixel(128,32).A>=90)
                            throw new InvalidOperationException("Steam gothic icon became illegible in the new glass theme.");
                    }
                    if(!reopened.Restore(steamItems).StartsWith("Восстановлено: 2") || !File.ReadAllText(steamPath).Contains(steamUrl) ||
                       (string)shell.CreateShortcut(steamLink).Arguments!="-applaunch 12345")
                        throw new InvalidOperationException("Steam shortcut restore changed its launch information.");
                    using(var restored=reopened.Artwork(steamUrlItem,false)){
                        if(restored==null || restored.GetPixel(90,128).R<235 || restored.GetPixel(128,128).R>30)
                            throw new InvalidOperationException("Steam restore did not use the unstyled icon.");
                    }
                    string missing=Path.Combine(steamFixture,"NoSource.url");
                    File.WriteAllText(missing,"[InternetShortcut]\r\nURL="+steamUrl+"\r\nIconFile=missing.ico\r\n");
                    string beforeMissing=File.ReadAllText(missing);
                    if(!reopened.Apply(new[]{new Shortcut{Path=missing}},IconArt.LacquerPalette(),null).StartsWith("Обновлено: 1") ||
                       !File.ReadAllText(missing).Contains(steamUrl) ||
                       !reopened.Restore(new[]{new Shortcut{Path=missing}}).StartsWith("Восстановлено: 1") || File.ReadAllText(missing)!=beforeMissing)
                        throw new InvalidOperationException("The fallback should theme a missing icon and preserve its launch settings.");

                    string linkPath=Path.Combine(temp,"Test.lnk");
                    dynamic link=shell.CreateShortcut(linkPath);link.TargetPath=Assembly.GetExecutingAssembly().Location;link.Save();
                    string original=link.IconLocation;
                    var target=new Shortcut{Path=linkPath};
                    if(!data.Apply(new[]{target},data.State.Gradient,null).StartsWith("Обновлено: 1") ||
                       !data.Restore(new[]{target}).StartsWith("Восстановлено: 1") || (string)shell.CreateShortcut(linkPath).IconLocation!=original)
                        throw new InvalidOperationException("LNK theme test failed.");
                    if(!data.Apply(new[]{target},data.State.Gradient,null).StartsWith("Обновлено: 1"))
                        throw new InvalidOperationException("HD generation failed.");
                    string generated=((string)shell.CreateShortcut(linkPath).IconLocation).Split(',')[0];
                    using(var stream=File.OpenRead(generated)) {
                        var decoder=new IconBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                        if(!decoder.Frames.Select(frame=>frame.PixelWidth).OrderBy(size=>size).SequenceEqual(IconArt.Sizes))
                            throw new InvalidOperationException("The ICO frame sizes do not match the export profile.");
                    }
                    using(var preview=data.Artwork(target,false)) {
                        if(preview==null || preview.Width!=256 || preview.Height!=256 || preview.GetPixel(0,0).A!=0 ||
                            preview.GetPixel(128,37).A<130 || preview.GetPixel(128,37).A>220)
                            throw new InvalidOperationException("HD retrieval or transparency failed.");
                    }
                    string pngSource=Path.Combine(temp,"Artwork.png");
                    using(var artwork=new System.Drawing.Bitmap(480,320)) {
                        using(var paint=System.Drawing.Graphics.FromImage(artwork)) paint.Clear(System.Drawing.Color.OrangeRed);
                        artwork.Save(pngSource,System.Drawing.Imaging.ImageFormat.Png);
                    }
                    if(!data.Apply(new[]{target},data.State.Gradient,pngSource).StartsWith("Обновлено: 1") ||
                        !data.Restore(new[]{target}).StartsWith("Восстановлено: 1")) throw new InvalidOperationException("PNG import test failed.");
                    string fakeDesktop=Path.Combine(temp,"TestDesktop");
                    Directory.CreateDirectory(fakeDesktop);
                    string program=Path.Combine(fakeDesktop,"Demo.exe");
                    File.Copy(Assembly.GetExecutingAssembly().Location,program);
                    var scope=new DesktopData(Path.Combine(temp,"ProgramStore"),fakeDesktop);
                    var programItem=scope.List(true).Single(item=>item.Path==program);
                    if(scope.List().Any(item=>item.Path==program) || !programItem.Executable)
                        throw new InvalidOperationException("Desktop program opt-in failed.");
                    string existing=Path.ChangeExtension(program,".lnk");
                    var originalLink=shell.CreateShortcut(existing);
                    originalLink.TargetPath=program;
                    originalLink.Save();
                    if(!scope.Apply(new[]{programItem},IconArt.SilverPalette(),null,70).StartsWith("Обновлено: 1"))
                        throw new InvalidOperationException("A desktop program could not be styled.");
                    string generatedLink=Path.Combine(fakeDesktop,"Demo — стекло.lnk");
                    if(!File.Exists(generatedLink) || (File.GetAttributes(program)&FileAttributes.Hidden)==0 ||
                       (string)shell.CreateShortcut(generatedLink).TargetPath!=program || scope.List(true).Any(item=>item.Path==program))
                        throw new InvalidOperationException("The desktop program was not replaced by its styled shortcut.");
                    if(!scope.Restore(new[]{programItem}).StartsWith("Восстановлено: 1") || !File.Exists(existing) || File.Exists(generatedLink) ||
                       (File.GetAttributes(program)&FileAttributes.Hidden)!=0)
                        throw new InvalidOperationException("The original desktop program was not safely restored.");
                    using(var badge=new System.Drawing.Bitmap(128,128)) {
                        using(var paint=System.Drawing.Graphics.FromImage(badge)) {
                            paint.FillEllipse(System.Drawing.Brushes.Navy,0,0,128,128);
                            paint.FillRectangle(System.Drawing.Brushes.White,34,45,61,38);
                        }
                        using(var mask=IconArt.RemoveLightLogoBacking(badge)) {
                            if(mask==null || mask.GetPixel(18,64).A!=0 || mask.GetPixel(63,64).A<250)
                                throw new InvalidOperationException("Circular background removal failed.");
                        }
                    }
                    foreach(bool opaque in new[]{false,true}) {
                        using(var artwork=new System.Drawing.Bitmap(64,64)) {
                            using(var paint=System.Drawing.Graphics.FromImage(artwork)) {
                                if(opaque)paint.Clear(System.Drawing.Color.DarkGreen);
                                paint.FillRectangle(System.Drawing.Brushes.Lime,14,14,36,36);
                            }
                            using(var silver=IconArt.Tile(IconArt.SilverPalette(),artwork,false))
                            using(var violet=IconArt.Tile(IconArt.VioletPalette(),artwork,false)) {
                                var gray=silver.GetPixel(96,96);
                                var purple=violet.GetPixel(96,96);
                                if(Math.Abs(gray.G-gray.R)>25 || purple.B-purple.R<12 || purple.R-purple.G<12 ||
                                   gray.A<250)
                                    throw new InvalidOperationException("The preset did not tint the foreground.");
                            }
                        }
                    }
                    using(var art=new System.Drawing.Bitmap(96,96)) {
                        using(var graphics=System.Drawing.Graphics.FromImage(art))
                            graphics.FillRectangle(System.Drawing.Brushes.White,27,29,42,39);
                        var palette=new[]{IconArt.BordeauxDark,IconArt.BordeauxLight};
                        using(var solid=IconArt.Tile(palette,art,false,192,0))
                        using(var glass=IconArt.Tile(palette,art,false,192,64))
                        using(var noBackground=IconArt.Tile(palette,art,false,192,100)) {
                            if(solid.GetPixel(96,26).A<232 || glass.GetPixel(96,26).A>110 ||
                               noBackground.GetPixel(96,26).A!=0 || solid.GetPixel(96,96).A!=255 ||
                               glass.GetPixel(96,96).ToArgb()!=solid.GetPixel(96,96).ToArgb() ||
                               noBackground.GetPixel(96,96).ToArgb()!=solid.GetPixel(96,96).ToArgb())
                                throw new InvalidOperationException("Background transparency altered the solid foreground.");
                            string file=Path.Combine(temp,"glass.ico");
                            IconArt.Save(glass,file);
                            using(var fileStream=File.OpenRead(file)) {
                                var decoder=new IconBitmapDecoder(fileStream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                                var frame=decoder.Frames.First(f=>f.PixelWidth==64);
                                var pixels=new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0);
                                var values=new byte[64*64*4];
                                pixels.CopyPixels(values,64*4,0);
                                if(values[(8*64+32)*4+3]>112 || values[(32*64+32)*4+3]<250)
                                    throw new InvalidOperationException("The Windows ICO frame did not preserve separate alpha.");
                            }
                        }
                    }
                    var studio=new Studio(data,true);
                    var window=studio.Window;
                    foreach(var theme in new[]{"White","Blue","Black"}) {
                        ((Button)window.FindName("Theme"+theme)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        if(new DesktopData(temp).State.InterfaceTheme!=theme)
                            throw new InvalidOperationException("Theme was not saved: "+theme+" "+((TextBlock)window.FindName("Status")).Text);
                    }
                    if(args.Length>4)studio.SetTheme(args[4],false,false);
                    if(window.FindName("Silver")!=null)
                        throw new InvalidOperationException("The retired Silver preset is still present.");
                    ((Button)window.FindName("Violet")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(!new DesktopData(temp).State.Gradient.SequenceEqual(IconArt.VioletPalette()))
                        throw new InvalidOperationException("The Violet icon palette was not saved.");
                    using(var tint=IconArt.Tile(new[]{IconArt.BordeauxDark,IconArt.BordeauxLight},null,true,512)){
                        var red=tint.GetPixel(256,162);
                        if(red.R<50 || red.R<=red.G*3 || red.A<72 || red.A>106 || tint.GetPixel(0,0).A!=0)
                            throw new InvalidOperationException("Bordeaux glass tint or translucency failed.");
                    }
                    var initial=(string[])data.State.Gradient.Clone();
                    ((Button)window.FindName("ColorB")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    ((Slider)window.FindName("Hue")).Value=120;
                    ((Slider)window.FindName("Saturation")).Value=100;
                    ((Slider)window.FindName("Lightness")).Value=50;
                    if(data.State.Gradient[0]!=initial[0] || data.State.Gradient[1]!="#00FF00")
                        throw new InvalidOperationException("Color sliders did not edit the selected gradient endpoint.");
                    ((Slider)window.FindName("IconBackgroundTransparency")).Value=64;
                    ((Button)window.FindName("ClearGlass")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(new DesktopData(temp).State.IconBackgroundTransparency!=64)
                        throw new InvalidOperationException("Background transparency was not saved.");
                    if(!data.State.Gradient.SequenceEqual(IconArt.ClearPalette()))
                        throw new InvalidOperationException("The clear preset was not selected.");
                    using(var clear=IconArt.Tile(data.State.Gradient,null,true)){
                        var body=clear.GetPixel(96,26);
                        var symbol=clear.GetPixel(96,96);
                        if(body.A<42 || body.A>69 || symbol.A<230 || symbol.R<200)
                            throw new InvalidOperationException("Clear glass opacity or white symbol was not rendered.");
                    }
                    DockSmoke.CheckIcons(window,data);
                    ((Button)window.FindName("Lacquer")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(!new DesktopData(temp).State.Gradient.SequenceEqual(IconArt.LacquerPalette()))
                        throw new InvalidOperationException("The lacquer preset did not persist.");
                    using(var symbol=new System.Drawing.Bitmap(64,64)) {
                        using(var paint=System.Drawing.Graphics.FromImage(symbol))
                            paint.FillEllipse(System.Drawing.Brushes.White,5,5,54,54);
                        using(var tile=IconArt.Tile(IconArt.LacquerPalette(),symbol,false,192,68)) {
                            var body=tile.GetPixel(96,25);
                            var top=tile.GetPixel(96,54);
                            var center=tile.GetPixel(96,96);
                            if(body.A>=130 || center.A<250 || center.R<center.G*3 || top.R<=center.R)
                                throw new InvalidOperationException("Lacquer lost its independent alpha or directional red highlight.");
                        }
                    }
                    window.Show();
                    window.Dispatcher.Invoke(new Action(()=>{}),System.Windows.Threading.DispatcherPriority.Loaded);
                    if(args.Length>4 && args[4]=="Compact") {
                        window.Width=window.MinWidth;
                        window.Height=window.MinHeight;
                    }
                    var surface=(Grid)window.FindName("Surface");
                    surface.BeginAnimation(UIElement.OpacityProperty,null);
                    var shift=surface.RenderTransform as TranslateTransform;
                    if(shift!=null)shift.BeginAnimation(TranslateTransform.YProperty,null);
                    window.UpdateLayout();
                    if(args.Length>4 && args[4]=="Compact") {
                        foreach(var areaName in new[]{"ShortcutSettingsScroll"}) {
                            var area=(ScrollViewer)window.FindName(areaName);
                            if(area.ScrollableHeight<=0)continue;
                            var scrollBar=(System.Windows.Controls.Primitives.ScrollBar)area.Template.FindName("PART_VerticalScrollBar",area);
                            if(scrollBar==null)throw new InvalidOperationException("The compact scrollbar is missing: "+areaName);
                            scrollBar.ApplyTemplate();
                            var rail=(System.Windows.Controls.Primitives.Track)scrollBar.Template.FindName("PART_Track",scrollBar);
                            if(rail==null || rail.Orientation!=Orientation.Vertical || rail.ActualHeight<60 ||
                               rail.Thumb.ActualHeight<8 || rail.Thumb.ActualHeight>=rail.ActualHeight)
                                throw new InvalidOperationException("The compact scrollbar is clipped: "+areaName);
                            area.ScrollToBottom();
                            area.UpdateLayout();
                            if(area.VerticalOffset<=0 || Math.Abs(rail.Value-scrollBar.Value)>.01 ||
                               Math.Abs(area.ScrollableHeight-area.VerticalOffset)>.01)
                                throw new InvalidOperationException("The settings could not be scrolled: "+areaName);
                            area.ScrollToTop();
                            area.UpdateLayout();
                        }
                        foreach(var sliderName in new[]{"Hue","IconBackgroundTransparency"}) {
                            var control=(Slider)window.FindName(sliderName);
                            control.ApplyTemplate();
                            var track=(System.Windows.Controls.Primitives.Track)control.Template.FindName("PART_Track",control);
                            double value=control.Value;
                            control.Value=control.Minimum+(control.Maximum-control.Minimum)/2;
                            if(track==null || track.ActualWidth<72 || Math.Abs(track.Value-control.Value)>.01)
                                throw new InvalidOperationException("The compact slider is clipped or unbound: "+sliderName);
                            control.Value=value;
                        }
                    }
                    GlassMotionEffect.CheckMotion();
                    studio.VerifyGlass();
                    window.UpdateLayout();
                    if(args.Length>2){
                        var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
                        bitmap.Render(window);
                        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
                        using(var stream=File.Create(args[2]))encoder.Save(stream);
                    }
                    if(args.Length>3) using(var icon=IconArt.Tile(data.State.Gradient,null,true,512)) IconArt.Save(icon,args[3]);
                    studio.CheckDock(new Shortcut {Path=path});
                    DockSmoke.Check(window,path,linkPath,args.Length>5 ? args[5] : null);
                    DockFileSearchSmoke.Run(temp);
                    TaskbarSmoke.Check(temp);
                    DockKeyGesture.Verify();
                    SystemIconSmoke.Run(temp);
                    ShortcutRepairSmoke.Run(temp);
                    ArtworkStoreSmoke.Run(temp);
                    if(application.Windows.Count!=1)
                        throw new InvalidOperationException("Shortcut settings should be the only window.");
                    var backdrop=((Grid)window.FindName("GlassRoot")).Background;
                    window.Width+=23;
                    window.UpdateLayout();
                    if(((Grid)window.FindName("GlassRoot")).Background!=backdrop)
                        throw new InvalidOperationException("Resizing regenerated the backdrop.");
                    string untouchedLink=(string)shell.CreateShortcut(linkPath).IconLocation;
                    var confirmation=(Button)window.FindName("Apply");
                    var restore=(Button)window.FindName("Restore");
                    var shortcutList=(ListBox)window.FindName("Shortcuts");
                    var status=(TextBlock)window.FindName("Status");
                    if(window.FindName("ApplySelectedOnly")!=null ||
                        ((Slider)window.FindName("DesktopSize")).Maximum!=256 ||
                        window.FindName("HideDesktopLabels")==null || window.FindName("ShowShortcutArrows")==null)
                        throw new InvalidOperationException("The independent desktop controls are missing.");
                    confirmation.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    restore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(!confirmation.IsEnabled || (string)shell.CreateShortcut(linkPath).IconLocation!=untouchedLink ||
                       status.Text!="Отметьте ярлыки в списке." ||
                       ((TextBlock)window.FindName("IconDraft")).Visibility!=Visibility.Collapsed)
                        throw new InvalidOperationException("An empty selection entered apply or restore.");
                    string fixtureExe=Path.Combine(temp,"FirefoxFixture.exe");
                    File.Copy(Assembly.GetExecutingAssembly().Location,fixtureExe);
                    string fixtureAlias=Path.ChangeExtension(fixtureExe,".lnk");
                    string otherTheme=data.Apply(new[]{new Shortcut{Path=path}},IconArt.FrostPalette(),null);
                    if(otherTheme!="Обновлено: 1")throw new InvalidOperationException(otherTheme);
                    byte[] unselected=File.ReadAllBytes(path);
                    ((Button)window.FindName("Refresh")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    foreach(var item in shortcutList.Items.OfType<Shortcut>())
                        item.Selected=item.Path==linkPath || item.Path==fixtureExe;
                    confirmation.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var confirmFrame=new System.Windows.Threading.DispatcherFrame();
                    var confirmTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)};
                    var confirmElapsed=Stopwatch.StartNew();
                    confirmTimer.Tick+=(sender,eventArgs)=>{
                        if(confirmation.IsEnabled || confirmElapsed.ElapsedMilliseconds>5000)confirmFrame.Continue=false;
                    };
                    confirmTimer.Start();
                    System.Windows.Threading.Dispatcher.PushFrame(confirmFrame);
                    confirmTimer.Stop();
                    if(!confirmation.IsEnabled || (string)shell.CreateShortcut(linkPath).IconLocation==untouchedLink ||
                       !File.ReadAllBytes(path).SequenceEqual(unselected) || !File.Exists(fixtureAlias) ||
                       (File.GetAttributes(fixtureExe)&FileAttributes.Hidden)==0 ||
                       status.Text!="Обновлено: 2" ||
                       !shortcutList.Items.OfType<Shortcut>().Any(item=>item.Path==fixtureAlias && item.Selected))
                        throw new InvalidOperationException("Apply changed unselected artwork or lost the selected program alias.");
                    restore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(!restore.IsEnabled || (string)shell.CreateShortcut(linkPath).IconLocation==untouchedLink ||
                       ((TextBlock)window.FindName("IconDraft")).Visibility!=Visibility.Visible)
                        throw new InvalidOperationException("Restore changed the shortcut before confirmation.");
                    confirmation.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(confirmation.IsEnabled)throw new InvalidOperationException("Restore did not use the unified worker.");
                    var uiFrame=new System.Windows.Threading.DispatcherFrame();
                    var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)};
                    var elapsed=Stopwatch.StartNew();
                    timer.Tick+=(sender,eventArgs)=>{
                        if(restore.IsEnabled || elapsed.ElapsedMilliseconds>5000)uiFrame.Continue=false;
                    };
                    timer.Start();
                    System.Windows.Threading.Dispatcher.PushFrame(uiFrame);
                    timer.Stop();
                    if(!restore.IsEnabled || status.Text!="Восстановлено: 2" ||
                       File.Exists(fixtureAlias) || (File.GetAttributes(fixtureExe)&FileAttributes.Hidden)!=0 ||
                       (string)shell.CreateShortcut(linkPath).IconLocation!=untouchedLink ||
                       !File.ReadAllBytes(path).SequenceEqual(unselected) ||
                       ((TextBlock)window.FindName("IconDraft")).Visibility!=Visibility.Collapsed)
                        throw new InvalidOperationException("Restore changed an unselected shortcut or missed a selected one.");
                    if(data.Restore(new[]{new Shortcut{Path=path}})!="Восстановлено: 1" ||
                       File.ReadAllText(path).Contains("IconFile"))
                        throw new InvalidOperationException("The unselected shortcut lost its preserved backup.");
                    var resize=(Button)window.FindName("ResizeStudio");
                    resize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(window.WindowState!=WindowState.Maximized)throw new InvalidOperationException("Maximize did not work.");
                    resize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(window.WindowState!=WindowState.Normal)throw new InvalidOperationException("Restore window did not work.");
                    ((Button)window.FindName("MinimizeStudio")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(window.WindowState!=WindowState.Minimized)throw new InvalidOperationException("Minimize did not work.");
                    window.WindowState=WindowState.Normal;
                    ((Button)window.FindName("CloseStudio")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(window.IsVisible)throw new InvalidOperationException("Close did not work.");
                    if(report!=null) File.WriteAllText(report,"OK");
                    return 0;
                } finally {Directory.Delete(temp,true);}
            }
            bool first;
            using(var mutex=new Mutex(true,"Local\\DesktopStudio.Native",out first)){
                if(!first){MessageBox.Show("Desktop Studio уже запущен.","Desktop Studio");return 0;}
                string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DesktopStudio");
                return application.Run(new Studio(new DesktopData(root)).Window);
            }
        } catch(Exception ex) {
            if(test){if(report!=null) File.WriteAllText(report,ex.ToString());return 1;}
            MessageBox.Show(ex.Message,"Desktop Studio",MessageBoxButton.OK,MessageBoxImage.Error);return 1;
        }
    }
}
