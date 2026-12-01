using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

internal sealed class IconPreset {
    public static readonly IconPreset[] All={
        new IconPreset("InkIcons","Чёрная","Чёрное стекло",IconArt.InkPalette()),
        new IconPreset("WhiteIcons","Белая","Молочное стекло",IconArt.WhitePalette()),
        new IconPreset("ClearGlass","Прозрачное","Тёплое прозрачное стекло",IconArt.ClearPalette(),true),
        new IconPreset("Lacquer","Бордо глянец","Глянцевый красный",IconArt.LacquerPalette()),
        new IconPreset("Violet","Фиолетовый","Лиловый градиент",IconArt.VioletPalette(),true),
        new IconPreset("Frost","Иней","Холодное прозрачное стекло",IconArt.FrostPalette()),
        new IconPreset("Midnight","Полночь","Синее дымчатое стекло",IconArt.MidnightPalette()),
        new IconPreset("Aurora","Аврора","Сиренево-бирюзовый перелив",IconArt.AuroraPalette())
    };
    public readonly string Id,Name,Description;
    public readonly string[] Colors;
    public readonly bool KeepOpacity;
    IconPreset(string id,string name,string description,string[] colors,bool keepOpacity=false) {
        Id=id;Name=name;Description=description;Colors=colors;KeepOpacity=keepOpacity;
    }
    public bool Matches(string[] palette) {return Colors.SequenceEqual(palette,StringComparer.OrdinalIgnoreCase);}
    public FrameworkElement Preview() {
        var strip=new StackPanel{Width=112,Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center};
        using(var render=new IconArt.TileRenderer(Colors,84))
        for(int i=0;i<3;i++) {
            using(var bitmap=render.Render(null,i==1,i==2 ? "Aa" : null)) {
                var image=new Image{Source=IconArt.View(bitmap),Width=30,Height=30,Margin=new Thickness(3,0,3,0)};
                RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
                strip.Children.Add(image);
            }
        }
        return strip;
    }
}
