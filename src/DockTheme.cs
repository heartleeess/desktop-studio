using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

internal sealed class DockTheme {
    public static readonly DockTheme[] All={
        new DockTheme("Mist","Иней","Светлое стекло", "#B6E3F4FF","#8BA1CEE4","#B973A3BF","#24485F",
            "#142C41","#356587"),
        new DockTheme("Onyx","Графит","Тёмное стекло", "#D9525868","#DB181C27","#E2394154","#DBE4FF",
            "#7A8EB3","#E5ECFF"),
        new DockTheme("Orchid","Аврора","Сиреневый перелив", "#D4B08CEE","#AD534385","#CE346B8A","#CAF9F5",
            "#82BCD5","#E5D9FF"),
        new DockTheme("Noir","Чёрная","Чёрное стекло", "#F04B4B53","#EE303038","#F03C3C42","#F3F3F5",
            "#030305","#17181C"),
        new DockTheme("Porcelain","Белая","Молочное стекло", "#F0CDD0D6","#D6A9ADB7","#EAC0C5CF","#262628",
            "#D7DFEA","#FFFFFF")
    };
    public readonly string Id,Name,Description;
    public readonly Color Accent;
    public const double TileSize=64,SlotPitch=54,IconSize=46,RailRadius=24,EdgeGap=16,HoverScale=1.12,HoverLift=4;
    public readonly Brush Face,Divider,Glyph;
    readonly Color iconDark,iconLight;

    DockTheme(string id,string name,string description,string top,string bottom,string edge,string accent,
        string iconShadow,string iconHighlight) {
        Id=id;
        Name=name;
        Description=description;
        Accent=ColorOf(accent);
        iconDark=ColorOf(iconShadow);
        iconLight=ColorOf(iconHighlight);
        Glyph=Solid(iconLight);
        Face=Gradient(top,bottom,edge,new Point(.1,0),new Point(.72,1));
        Divider=Solid(Color.FromArgb(86,Accent.R,Accent.G,Accent.B));
    }
    static Color ColorOf(string color) {return (Color)ColorConverter.ConvertFromString(color);}
    public static Brush Solid(Color color) {
        var brush=new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
    static Brush Gradient(string start,string middle,string end,Point from,Point to) {
        var brush=new LinearGradientBrush {StartPoint=from,EndPoint=to};
        brush.GradientStops.Add(new GradientStop(ColorOf(start),0));
        brush.GradientStops.Add(new GradientStop(ColorOf(middle),.62));
        brush.GradientStops.Add(new GradientStop(ColorOf(end),1));
        brush.Freeze();
        return brush;
    }
    public ImageSource TintIcon(ImageSource source) {
        var bitmap=source as BitmapSource;
        if(bitmap==null)return source;
        const double maxSize=160;
        double scale=Math.Min(1,maxSize/Math.Max(bitmap.PixelWidth,bitmap.PixelHeight));
        if(scale<1)bitmap=new TransformedBitmap(bitmap,new ScaleTransform(scale,scale));
        if(bitmap.Format!=PixelFormats.Bgra32)bitmap=new FormatConvertedBitmap(bitmap,PixelFormats.Bgra32,null,0);
        int width=bitmap.PixelWidth,height=bitmap.PixelHeight,stride=width*4;
        var pixels=new byte[stride*height];
        bitmap.CopyPixels(pixels,stride,0);
        for(int i=0;i<pixels.Length;i+=4) {
            if(pixels[i+3]==0)continue;
            int luminance=(19*pixels[i]+183*pixels[i+1]+54*pixels[i+2]+128)>>8;
            pixels[i]=Mix(iconDark.B,iconLight.B,luminance);
            pixels[i+1]=Mix(iconDark.G,iconLight.G,luminance);
            pixels[i+2]=Mix(iconDark.R,iconLight.R,luminance);
        }
        var result=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,pixels,stride);
        result.Freeze();
        return result;
    }

    static byte Mix(byte start,byte end,int lightness) {
        return (byte)((start*(255-lightness)+end*lightness+127)/255);
    }

    public static DockTheme Find(string id) {return Array.Find(All,theme=>theme.Id==id);}
    public Border Rail() {
        return new Border{CornerRadius=new CornerRadius(RailRadius),Background=Face,
            SnapsToDevicePixels=true,UseLayoutRounding=true};
    }
    public FrameworkElement Preview(double width=135) {
        var panel=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center};
        var rail=Rail();
        rail.Width=width;
        rail.Height=33;
        rail.CornerRadius=new CornerRadius(RailRadius*.57);
        rail.Child=panel;
        for(int i=0;i<5;i++) {
            var icon=new Rectangle{Width=i==2 ? 8 : 7,Height=i==2 ? 8 : 7,
                RadiusX=i%2==0 ? 2 : 3.5,RadiusY=i%2==0 ? 2 : 3.5,Fill=Glyph,
                Opacity=i==2 ? 1 : .76,Margin=new Thickness(6,0,6,0)};
            panel.Children.Add(icon);
        }
        return rail;
    }
}
