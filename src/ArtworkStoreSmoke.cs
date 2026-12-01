using System;
using System.IO;
using System.Linq;
using D = System.Drawing;
using System.Web.Script.Serialization;

internal static class ArtworkStoreSmoke {
    static void Check(bool state,string message) {
        if(!state)throw new InvalidOperationException(message);
    }

    internal static void Run(string temp) {
        string area=Directory.CreateDirectory(Path.Combine(temp,"ArtworkFixtures")).FullName;
        string desk=Directory.CreateDirectory(Path.Combine(area,"Desktop")).FullName;
        string state=Directory.CreateDirectory(Path.Combine(area,"AppData")).FullName;
        string asset=Path.Combine(area,"original.ico");
        using(var model=new D.Bitmap(256,256)) {
            using(var g=D.Graphics.FromImage(model))
                g.FillEllipse(D.Brushes.CornflowerBlue,20,20,216,216);
            IconArt.Save(model,asset);
        }
        var link=new Shortcut{Path=Path.Combine(desk,"Game.url")};
        var ordinary=new Shortcut{Path=Path.Combine(desk,"Local.lnk")};
        const string pair="steam://rungameid/1422450";
        File.WriteAllText(link.Path,"[InternetShortcut]\r\nURL="+pair+"\r\nIconFile="+asset+"\r\nIconIndex=0\r\n");
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic created=shell.CreateShortcut(ordinary.Path);
        created.TargetPath=System.Reflection.Assembly.GetExecutingAssembly().Location;
        created.Arguments="--shape-fixture";
        created.IconLocation=asset+",0";
        created.Save();
        string before=(string)created.IconLocation;
        var data=new DesktopData(state,desk);
        string library=Path.Combine(state,"IconArtwork");
        string themes=Path.Combine(library,"Themes");
        string originals=Path.Combine(library,"Originals");
        var missing=new Shortcut{Path=Path.Combine(desk,"Missing.lnk")};
        Check(data.Apply(new[]{ordinary,missing},IconArt.AuroraPalette(),null,57).StartsWith("Обновлено: 0") &&
            (string)shell.CreateShortcut(ordinary.Path).IconLocation==before && !Directory.Exists(themes),
            "An incomplete staging batch was applied to the desktop.");
        Check(data.Apply(new[]{link,ordinary},IconArt.AuroraPalette(),null,57).StartsWith("Обновлено: 2"),
            "The complete staging batch was not committed.");
        var final=Directory.GetDirectories(themes).Single();
        Check(Directory.GetFiles(final,"*.png").Length==2 && Directory.GetFiles(final,"*.ico").Length==2,
            "The committed batch is missing its PNGs or ICOs.");
        Check(((string)shell.CreateShortcut(ordinary.Path).IconLocation).StartsWith(final,StringComparison.OrdinalIgnoreCase),
            "The shortcut does not reference the published batch.");
        string archived=Directory.GetFiles(originals,"*.png").Single();
        byte[] beforeSource=File.ReadAllBytes(archived);
        File.Delete(asset);
        data=new DesktopData(state,desk);
        Check(data.Apply(new[]{link,ordinary},IconArt.WhitePalette(),null,100).StartsWith("Обновлено: 2") &&
            Directory.GetDirectories(themes).Length==2 && Directory.GetFiles(originals,"*.png").Length==1 &&
            File.ReadAllBytes(archived).SequenceEqual(beforeSource),
            "Reapplication changed or replaced the original PNG.");
        using(var original=data.Artwork(link,true))
        using(var applied=data.Artwork(link,false)) {
            Check(original!=null && original.GetPixel(128,128).B>200 && applied!=null &&
                applied.GetPixel(128,128).B<160 && applied.GetPixel(36,28).A==0,
                "The theme was not generated from the saved original PNG.");
        }
        Check(data.Restore(new[]{link,ordinary}).StartsWith("Восстановлено: 2") && File.Exists(archived) &&
            (string)shell.CreateShortcut(ordinary.Path).Arguments=="--shape-fixture" &&
            File.ReadAllText(link.Path).Contains(pair),
            "Restoring changed shortcut actions or removed the original PNG.");
        foreach(var item in new[]{link,ordinary})
            using(var restored=data.Artwork(item,false))
                Check(restored!=null && restored.GetPixel(128,128).B>200,"The original PNG did not restore the shortcut icon.");
    }
}
