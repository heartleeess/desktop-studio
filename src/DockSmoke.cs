using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class DockSmoke {
    const DockWidgets AllWidgets=DockWidgets.Tray|DockWidgets.Volume|DockWidgets.Clock;

    sealed class AudioFixture : IDockAudio {
        public double Level {get;set;}
        public bool Muted {get;set;}
        public bool Disposed;
        public void Dispose() {Disposed=true;}
    }

    static RunningWindow Sample(int handle,int process,string name,string path) {
        return new RunningWindow{Handle=new IntPtr(handle),ProcessId=(uint)process,Title=name,Executable=path};
    }
    public static void Check(Window owner,string website,string link,string preview) {
        DesktopDock.CheckPlacement();
        CheckThemeColors();
        CheckIconBounds();
        string exe=Path.ChangeExtension(link,".exe");
        string explorerPin=Path.Combine(Path.GetDirectoryName(link),"Explorer.lnk");
        var openFolder=Sample(15,6,"Документы",DesktopDock.ExplorerExecutable.ToUpperInvariant());
        var browser=Sample(11,2,"Стартовая страница",exe);
        var secondBrowser=Sample(12,3,"Документация",exe.ToUpperInvariant());
        var music=Sample(13,4,"Плеер",Path.Combine(Path.GetDirectoryName(link),"Music.exe"));
        var writer=Sample(14,5,"Черновик",Path.Combine(Path.GetDirectoryName(link),"Writer.exe"));
        var list=new List<RunningWindow>();
        int opened=0;
        var launches=new List<ProcessStartInfo>();
        var requestedClose=new List<RunningWindow>();
        var audio=new AudioFixture{Level=.37};
        var stamp=new DateTime(2026,1,1,9,41,0);
        int trayOpened=0;
        ImageSource art;
        using(var icon=System.Drawing.SystemIcons.Information.ToBitmap())art=IconArt.View(icon);
        var dock=new DesktopDock(owner,()=>opened++,path=>{},paths=>paths.ToDictionary(path=>path,path=>art),
            path=>path==link ? exe : path==explorerPin ? DesktopDock.ExplorerExecutable : null,
            ()=>new[]{new Shortcut{Path=website}},()=>list,shellLaunch:launches.Add,
            openAudio:()=>audio,readTray:()=>new[]{new DockTrayItem("Тестовый значок",()=>trayOpened++)},
            localTime:()=>stamp,closeWindow:item=>{requestedClose.Add(item);return true;});
        try {
            dock.Apply(DockTheme.All[1],new string[0]);
            if(dock.IsVisible || dock.Count!=4)
                throw new InvalidOperationException("Empty dock layout or fixture isolation failed.");
            dock.TestItem("settings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(opened!=1 || launches.Count!=0 || dock.IsSearchOpen)
                throw new InvalidOperationException("The Studio settings button opened the wrong destination.");
            dock.TestItem("search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(!dock.IsSearchOpen || launches.Count!=0)
                throw new InvalidOperationException("The magnifying glass did not open only the dock search.");
            dock.TestItem("windows-settings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(launches.Count!=1 || launches[0].FileName!="ms-settings:" || !launches[0].UseShellExecute ||
               dock.IsSearchOpen || opened!=1)
                throw new InvalidOperationException("The Windows settings button did not open its own destination.");

            list.Add(openFolder);
            dock.Apply(DockTheme.All[1],new[]{explorerPin});
            if(dock.Count!=4 || dock.WindowCount("explorer")!=1 || dock.TestItem("explorer").ToolTip.ToString()!="Проводник")
                throw new InvalidOperationException("The dock duplicated File Explorer.");
            dock.TestItem("explorer").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(launches.Count!=2 || launches[1].FileName!=DesktopDock.ExplorerExecutable || !launches[1].UseShellExecute)
                throw new InvalidOperationException("The File Explorer button did not open the Windows executable.");
            list.Remove(openFolder);
            list.AddRange(new[]{browser,music,secondBrowser,writer});
            dock.Apply(DockTheme.All[0],new[]{link,website});
            if(dock.Count!=8 || dock.WindowCount("pin:"+link)!=2 || dock.WindowCount("pin:"+website)!=0 ||
                dock.TestItem("pin:"+website).ToolTip.ToString()!=Path.GetFileNameWithoutExtension(website))
                throw new InvalidOperationException("Pins and associated windows were not grouped correctly.");

            CheckIconSurfaces(dock);
            var singleClose=((Grid)dock.TestItem("app:"+music.Executable).Content).Children.OfType<Button>().Single();
            singleClose.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var groupClose=((Grid)dock.TestItem("pin:"+link).Content).Children.OfType<Button>().Single();
            groupClose.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var choices=groupClose.ContextMenu.Items.OfType<MenuItem>().ToArray();
            if(choices.Length!=2 || requestedClose.Count!=1 || requestedClose[0]!=music)
                throw new InvalidOperationException("The close control did not distinguish single and grouped windows.");
            choices[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var idleClose=((Grid)dock.TestItem("pin:"+website).Content).Children.OfType<Button>().Single();
            if(!requestedClose.SequenceEqual(new[]{music,secondBrowser}) || idleClose.Visibility!=Visibility.Collapsed)
                throw new InvalidOperationException("Closing a dock window targeted the wrong item.");
            var order=dock.ItemOrder;
            var tile=dock.TestItem("app:"+music.Executable);
            list.Reverse();
            music.Title="Список музыки";
            dock.Refresh(false);
            if(!dock.ItemOrder.SequenceEqual(order) || !ReferenceEquals(tile,dock.TestItem("app:"+music.Executable)) ||
                tile.ToolTip.ToString()!=music.Title)
                throw new InvalidOperationException("Foreground or title updates rebuilt or reordered the dock.");
            dock.CheckAttachedSearch();
            list.Remove(writer);
            dock.Refresh(false);
            if(dock.Count!=7 || !ReferenceEquals(tile,dock.TestItem("app:"+music.Executable)))
                throw new InvalidOperationException("Closing a window rebuilt unrelated dock tiles.");
            list.Add(writer);
            if(!DesktopDock.SearchMatches("Список музыки"," МУЗЫК ") || DesktopDock.SearchMatches("Черновик","плеер"))
                throw new InvalidOperationException("Search normalization failed.");
            CheckThemeGeometry(dock,new[]{link,website});
            if(preview!=null)RenderDocks(dock,preview,link,website);
            dock.Apply(DockTheme.All[2],new[]{link});
            if(dock.CurrentTheme!=DockTheme.All[2] || dock.WindowCount("pin:"+link)!=2)
                throw new InvalidOperationException("Theme switching lost the pinned app.");
            dock.Apply(DockTheme.All[2],new[]{link},true,AllWidgets);
            dock.CheckAttachedSearch();
            CheckIconSurfaces(dock);
            var vertical=dock.TestRail;
            vertical.Measure(new Size(300,900));
            if(!dock.IsVertical || vertical.DesiredSize.Height<=vertical.DesiredSize.Width*2 ||
               dock.TestItem("windows-settings").Width<=dock.TestItem("windows-settings").Height || dock.WindowCount("pin:"+link)!=2)
                throw new InvalidOperationException("Vertical layout did not keep the dock actions and pins.");
            if(preview!=null)RenderVertical(dock,Path.Combine(Path.GetDirectoryName(preview),
                Path.GetFileNameWithoutExtension(preview)+"-Right.png"));
            dock.Apply(DockTheme.All[2],new[]{link},false);
            vertical=dock.TestRail;
            vertical.Measure(new Size(900,300));
            if(dock.IsVertical || vertical.DesiredSize.Width<=vertical.DesiredSize.Height*2)
                throw new InvalidOperationException("Switching back to the horizontal dock failed.");
            list.Clear();
            CheckWidgets(dock,audio,()=>trayOpened,()=>stamp=stamp.AddMinutes(1));
            CheckScrolledViewport(dock);
            CheckCatalog(Path.GetDirectoryName(link));
        } finally {dock.Close();}
    }
    static void CheckIconSurfaces(DesktopDock dock) {
        var rail=(Border)dock.TestRail;
        if(rail.BorderBrush!=null || rail.BorderThickness!=new Thickness(0))
            throw new InvalidOperationException("The dock still has an outer border.");
        var padding=rail.Padding;
        if(padding.Left!=padding.Right || padding.Top!=padding.Bottom)
            throw new InvalidOperationException("Dock padding is asymmetric.");
        foreach(string key in dock.ItemOrder) {
            var button=dock.TestItem(key);
            var content=(Grid)button.Content;
            var art=(Grid)content.Children[0];
            if((dock.IsVertical ? button.Height : button.Width)!=DockTheme.SlotPitch ||
               (dock.IsVertical ? button.Width : button.Height)!=DockTheme.TileSize ||
               art.HorizontalAlignment!=HorizontalAlignment.Center ||
               art.VerticalAlignment!=VerticalAlignment.Center)
                throw new InvalidOperationException("The icon is no longer centered: "+key);
            if(art.Background!=null || art.Children.Count!=2 || !(art.Children[1] is Image) ||
               content.Background!=Brushes.Transparent || art.Effect!=null)
                throw new InvalidOperationException("The icon gained a painted tile: "+key);
        }
    }

    static void CheckWidgets(DesktopDock dock,AudioFixture audio,Func<int> trayOpened,Action advanceTime) {
        var theme=DockTheme.All[1];
        var keys=new[]{"tray","volume","clock"};
        var flags=new[]{DockWidgets.Tray,DockWidgets.Volume,DockWidgets.Clock};
        foreach(bool vertical in new[]{false,true}) {
            for(int i=0;i<keys.Length;i++) {
                dock.Apply(theme,new string[0],vertical,flags[i]);
                if(!dock.ItemOrder.Skip(4).SequenceEqual(new[]{keys[i]}))
                    throw new InvalidOperationException("The system widgets were not independent.");
                dock.Apply(theme,new string[0],vertical,AllWidgets&~flags[i]);
                if(!dock.ItemOrder.Skip(4).SequenceEqual(keys.Where((key,index)=>index!=i)))
                    throw new InvalidOperationException("Disabling one system widget changed the others.");
            }
        }
        dock.Apply(theme,new string[0],false,AllWidgets);
        var clock=(TextBlock)((Grid)((Grid)dock.TestItem("clock").Content).Children[0]).Children[0];
        if(clock.Text!="09:41")throw new InvalidOperationException("The dock did not show the current time.");
        advanceTime();
        dock.Refresh(false);
        if(clock.Text!="09:42")throw new InvalidOperationException("The dock clock did not update.");

        dock.TestItem("volume").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var popup=dock.TestWidget;
        if(popup==null || popup.Placement!=PlacementMode.Top || popup.PlacementTarget!=dock.TestItem("volume"))
            throw new InvalidOperationException("The volume slider was not attached to its button.");
        var panel=(StackPanel)((Border)popup.Child).Child;
        var slider=((DockPanel)panel.Children[1]).Children.OfType<Slider>().Single();
        var mute=panel.Children.OfType<Button>().Single();
        if(slider.Value!=37)throw new InvalidOperationException("The volume slider did not read the endpoint.");
        slider.Value=69;
        mute.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(Math.Abs(audio.Level-.69)>.001 || !audio.Muted)
            throw new InvalidOperationException("The dock could not change volume or mute.");
        dock.Apply(theme,new string[0],true,AllWidgets);
        if(!audio.Disposed || dock.TestWidget!=null)
            throw new InvalidOperationException("Repositioning the dock left the old audio panel open.");
        dock.TestItem("tray").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        popup=dock.TestWidget;
        if(popup==null || popup.Placement!=PlacementMode.Left || popup.PlacementTarget!=dock.TestItem("tray"))
            throw new InvalidOperationException("The tray popup was not attached to the vertical dock.");
        panel=(StackPanel)((Border)popup.Child).Child;
        var entries=(StackPanel)panel.Children.OfType<ScrollViewer>().Single().Content;
        entries.Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(trayOpened()!=1 || dock.TestWidget!=null)
            throw new InvalidOperationException("The tray did not invoke the notification icon.");
    }

    static void CheckScrolledViewport(DesktopDock dock) {
        foreach(bool vertical in new[]{false,true}) {
            dock.Apply(DockTheme.All[0],new string[0],vertical,AllWidgets);
            var rail=(Border)dock.TestRail;
            var scroll=(ScrollViewer)rail.Child;
            rail.Measure(vertical ? new Size(100,180) : new Size(180,100));
            rail.Arrange(new Rect(rail.DesiredSize));
            rail.UpdateLayout();
            if(vertical)scroll.ScrollToVerticalOffset(17);
            else scroll.ScrollToHorizontalOffset(17);
            dock.Dispatcher.Invoke(new Action(()=>rail.UpdateLayout()),System.Windows.Threading.DispatcherPriority.Background);
            double offset=vertical ? scroll.VerticalOffset : scroll.HorizontalOffset;
            double viewport=vertical ? scroll.ViewportHeight : scroll.ViewportWidth;
            if(offset<1 || viewport<=DockTheme.SlotPitch)
                throw new InvalidOperationException("The test did not scroll a constrained dock.");
            var buttons=((Panel)scroll.Content).Children.OfType<Button>().ToArray();
            int hidden=0;
            foreach(var button in buttons) {
                var slot=LayoutInformation.GetLayoutSlot(button);
                bool partial=DesktopDock.IsPartialSlot(vertical ? slot.Y : slot.X,
                    vertical ? slot.Height : slot.Width,offset,viewport);
                if(partial)hidden++;
                if((button.Visibility==Visibility.Hidden)!=partial)
                    throw new InvalidOperationException("The scrolling dock drew a cut-off icon.");
            }
            if(hidden==0)throw new InvalidOperationException("The test did not exercise a partially visible slot.");
        }
    }

    static void CheckThemeGeometry(DesktopDock dock,string[] pins) {
        foreach(bool vertical in new[]{false,true}) {
            Size baseline=Size.Empty;
            foreach(var theme in DockTheme.All) {
                dock.Apply(theme,pins,vertical);
                CheckIconSurfaces(dock);
                CheckCloseButton(dock,pins[0],theme,vertical);
                var rail=dock.TestRail;
                rail.Measure(new Size(900,900));
                if(!baseline.IsEmpty && rail.DesiredSize!=baseline)
                    throw new InvalidOperationException("Switching themes resized the dock.");
                baseline=rail.DesiredSize;
            }
        }
    }

    static void CheckCloseButton(DesktopDock dock,string pin,DockTheme theme,bool vertical) {
        var tile=dock.TestItem("pin:"+pin);
        var close=((Grid)tile.Content).Children.OfType<Button>().Single();
        tile.Measure(new Size(tile.Width,tile.Height));
        tile.Arrange(new Rect(0,0,tile.Width,tile.Height));
        close.ApplyTemplate();
        var surface=(Border)close.Template.FindName("CloseSurface",close);
        var glyph=(System.Windows.Shapes.Path)close.Template.FindName("CloseGlyph",close);
        var offset=(TranslateTransform)close.RenderTransform;
        if(!ReferenceEquals(glyph.Stroke,theme.Glyph) || surface.Background!=Brushes.Transparent ||
           glyph.Opacity>=1 || glyph.Opacity<=0)
            throw new InvalidOperationException("The close control did not use the subtle icon palette.");
        var diagonals=PathGeometry.CreateFromGeometry(glyph.Data).Figures;
        if(diagonals.Count!=2 || diagonals[0].StartPoint!=new Point(1,1) || diagonals[1].StartPoint!=new Point(7,1) ||
           ((LineSegment)diagonals[0].Segments[0]).Point!=new Point(7,7) ||
           ((LineSegment)diagonals[1].Segments[0]).Point!=new Point(1,7))
            throw new InvalidOperationException("The close control did not draw symmetric diagonals.");
        if(close.HorizontalAlignment!=(vertical ? HorizontalAlignment.Right : HorizontalAlignment.Center) ||
           close.VerticalAlignment!=(vertical ? VerticalAlignment.Center : VerticalAlignment.Bottom) ||
           (vertical ? offset.X : offset.Y)<=0 || (vertical ? offset.Y : offset.X)!=0)
            throw new InvalidOperationException("The close control did not emerge from the dock edge.");
        var point=close.TranslatePoint(new Point(),tile);
        if(point.X<0 || point.Y<0 || point.X+close.Width>tile.Width || point.Y+close.Height>tile.Height)
            throw new InvalidOperationException("The close control was clipped while sliding.");
    }

    static void CheckIconBounds() {
        double hovered=DockTheme.IconSize*DockTheme.HoverScale;
        if(hovered>=DockTheme.SlotPitch || hovered+2*DockTheme.HoverLift>=DockTheme.TileSize)
            throw new InvalidOperationException("The hovered artwork exceeds the dock slot.");
        const double pitch=DockTheme.SlotPitch;
        if(!DesktopDock.IsPartialSlot(0,pitch,12,120) ||
           !DesktopDock.IsPartialSlot(2*pitch,pitch,12,120) ||
           DesktopDock.IsPartialSlot(pitch,pitch,12,120) ||
           DesktopDock.IsPartialSlot(-pitch,pitch,12,120) ||
           DesktopDock.IsPartialSlot(0,pitch,0,pitch))
            throw new InvalidOperationException("Partially visible dock icons were not identified.");
    }

    static void CheckThemeColors() {
        var original=BitmapSource.Create(2,1,96,96,PixelFormats.Bgra32,null,
            new byte[]{20,140,220,192,255,255,255,255},8);
        var colors=new HashSet<int>();
        foreach(var theme in DockTheme.All) {
            var result=(BitmapSource)theme.TintIcon(original);
            var pixels=new byte[8];
            result.CopyPixels(pixels,8,0);
            if(pixels[3]!=192 || pixels[7]!=255)
                throw new InvalidOperationException("The theme changed the icon transparency.");
            if(theme.Id=="Noir" && pixels.Where((value,index)=>index%4!=3).Max()>55)
                throw new InvalidOperationException("The black dock rendered a light app icon.");
            if(theme.Id=="Porcelain" && pixels.Where((value,index)=>index%4!=3).Min()<175)
                throw new InvalidOperationException("The white dock rendered a dark app icon.");
            colors.Add(BitConverter.ToInt32(pixels,0));
        }
        if(colors.Count!=DockTheme.All.Length)
            throw new InvalidOperationException("A dock theme reused another theme's icon color.");
    }

    static void RenderVertical(DesktopDock dock,string file) {
        const int width=320,height=650;
        var graphic=new DrawingVisual();
        var rail=dock.TestRail;
        rail.Measure(new Size(width,height));
        var size=rail.DesiredSize;
        rail.Arrange(new Rect(size));
        rail.UpdateLayout();
        var render=new RenderTargetBitmap((int)Math.Ceiling(size.Width),(int)Math.Ceiling(size.Height),96,96,PixelFormats.Pbgra32);
        render.Render(rail);
        using(var drawing=graphic.RenderOpen()) {
            var gradient=new LinearGradientBrush(Color.FromRgb(15,24,46),Color.FromRgb(53,89,121),35);
            drawing.DrawRectangle(gradient,null,new Rect(0,0,width,height));
            drawing.DrawEllipse(DockTheme.Solid(Color.FromArgb(89,116,83,179)),null,new Point(235,340),142,134);
            drawing.DrawImage(render,new Rect(width-size.Width-DockTheme.EdgeGap,(height-size.Height)/2,size.Width,size.Height));
        }
        var output=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        output.Render(graphic);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(output));
        using(var stream=File.Create(file))encoder.Save(stream);
    }

    static void CheckCatalog(string directory) {
        string personal=Directory.CreateDirectory(Path.Combine(directory,"Launcher","Personal")).FullName;
        string shared=Directory.CreateDirectory(Path.Combine(directory,"Launcher","Shared")).FullName;
        string sub=Directory.CreateDirectory(Path.Combine(personal,"Tools")).FullName;
        var localApp=Path.Combine(sub,"Calendar.lnk");
        File.WriteAllText(localApp,"Temporary fixture");
        File.WriteAllText(Path.Combine(shared,"Calendar.lnk"),"Temporary fixture");
        File.WriteAllText(Path.Combine(shared,"Photos.LNK"),"Temporary fixture");
        File.WriteAllText(Path.Combine(shared,"Readme.txt"),"Temporary fixture");
        var items=LauncherCatalog.Read(new[]{personal,shared,Path.Combine(directory,"NotInstalled")});
        if(items.Length!=2 || items[0].Path!=localApp || items[1].Name!="Photos")
            throw new InvalidOperationException("The dock launcher lost nested applications or duplicated shared links.");
    }

    static void RenderDocks(DesktopDock dock,string file,params string[] pins) {
        const int width=700;
        int height=DockTheme.All.Length*100;
        var graphic=new DrawingVisual();
        using(var drawing=graphic.RenderOpen()) {
            var back=new LinearGradientBrush(Color.FromRgb(15,24,46),Color.FromRgb(53,89,121),35);
            drawing.DrawRectangle(back,null,new Rect(0,0,width,height));
            drawing.DrawEllipse(DockTheme.Solid(Color.FromArgb(89,116,83,179)),null,new Point(425,141),142,134);
            for(int i=0;i<DockTheme.All.Length;i++) {
                var theme=DockTheme.All[i];
                dock.Apply(theme,pins,widgets:AllWidgets);
                var rail=dock.TestRail;
                var pinned=dock.TestItem("pin:"+pins[0]);
                var image=(Image)((Grid)((Grid)pinned.Content).Children[0]).Children[1];
                if(image.Source==null || !(image.Source is BitmapSource))
                    throw new InvalidOperationException("Theme switching lost a pinned icon.");
                rail.Measure(new Size(width,120));
                var size=rail.DesiredSize;
                rail.Arrange(new Rect(size));
                rail.UpdateLayout();
                if(size.Width<=0 || size.Height<DockTheme.TileSize)
                    throw new InvalidOperationException("A theme rail did not lay out.");
                var pixels=new RenderTargetBitmap((int)Math.Ceiling(size.Width),(int)Math.Ceiling(size.Height),96,96,PixelFormats.Pbgra32);
                pixels.Render(rail);
                drawing.DrawImage(pixels,new Rect((width-size.Width)/2,12+i*100,size.Width,size.Height));
            }
        }
        var output=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        output.Render(graphic);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(output));
        using(var stream=File.Create(file))encoder.Save(stream);
    }

    public static void CheckIcons(Window window,DesktopData data) {
        var names=new[]{"Frost","Midnight","Aurora","InkIcons","WhiteIcons"};
        var palettes=new[]{IconArt.FrostPalette(),IconArt.MidnightPalette(),IconArt.AuroraPalette(),IconArt.InkPalette(),IconArt.WhitePalette()};
        var colors=new HashSet<int>();
        var alphas=new HashSet<int>();
        using(var art=new System.Drawing.Bitmap(96,96)) {
            using(var paint=System.Drawing.Graphics.FromImage(art)) {
                paint.FillEllipse(System.Drawing.Brushes.White,8,8,80,80);
                paint.FillEllipse(System.Drawing.Brushes.Gray,17,27,18,18);
            }
            for(int i=0;i<palettes.Length;i++) {
                ((Button)window.FindName(names[i])).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(!data.State.Gradient.SequenceEqual(palettes[i]) || data.State.IconBackgroundTransparency.HasValue ||
                   ((Slider)window.FindName("IconBackgroundTransparency")).Value!=IconArt.BackgroundTransparency(palettes[i],null))
                    throw new InvalidOperationException("The new icon theme did not select its own transparency.");
                using(var icon=IconArt.Tile(palettes[i],art,false))
                using(var fullyClear=IconArt.Tile(palettes[i],art,false,192,100)) {
                    var glyph=icon.GetPixel(96,96);
                    int body=icon.GetPixel(96,21).A;
                    colors.Add(glyph.ToArgb());
                    alphas.Add(body);
                    if(icon.GetPixel(0,0).A!=0 || body<20 || body>180 || glyph.A<248 ||
                       fullyClear.GetPixel(96,21).A!=0 || fullyClear.GetPixel(96,96).ToArgb()!=glyph.ToArgb())
                        throw new InvalidOperationException("Icon alpha mismatch for "+names[i]+". Body "+body+" and glyph "+glyph.A);
                }
            }
        }
        if(colors.Count!=palettes.Length || alphas.Count<4)
            throw new InvalidOperationException("The new icon themes were not visually distinct.");
    }
}
