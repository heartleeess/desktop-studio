using System;
using System.IO;
using System.Linq;
using System.Text;
using D = System.Drawing;

internal static class ShortcutRepairSmoke {
    static void Check(bool state,string message) {
        if(!state)throw new InvalidOperationException(message);
    }

    internal static void Run(string temp) {
        string fixtures=Directory.CreateDirectory(Path.Combine(temp,"ShortcutRepairFixtures")).FullName;
        string folder=Directory.CreateDirectory(Path.Combine(fixtures,"zapret-discord.fixture")).FullName;
        string plain=Directory.CreateDirectory(Path.Combine(fixtures,"PlainFolder")).FullName;
        string ini=Path.Combine(folder,"desktop.ini");
        string contents=Path.Combine(folder,"settings.txt");
        File.WriteAllText(contents,"Keep these contents");
        string originalIcon=Path.Combine(fixtures,"original.ico");
        using(var model=new D.Bitmap(256,256)) {
            using(var paint=D.Graphics.FromImage(model)) {
                paint.Clear(D.Color.FromArgb(62,24,49,82));
                paint.FillEllipse(D.Brushes.CornflowerBlue,82,82,92,92);
                paint.FillEllipse(D.Brushes.White,104,104,48,48);
            }
            IconArt.Save(model,originalIcon);
        }
        File.WriteAllText(ini,"[.ShellClassInfo]\r\nIconResource="+originalIcon+",0\r\nInfoTip=Original text\r\nLogo=original.png\r\n",Encoding.Unicode);
        using(var plated=new D.Bitmap(256,256)) {
            using(var paint=D.Graphics.FromImage(plated)) {
                paint.Clear(D.Color.FromArgb(22,25,32));
                paint.FillEllipse(D.Brushes.CornflowerBlue,83,83,90,90);
            }
            using(var trimmed=IconArt.NormalizeArtwork(plated))
                Check(trimmed!=null && trimmed.Width<150 && trimmed.GetPixel(trimmed.Width/2,trimmed.Height/2).A>=190,
                    "An opaque outer plate still squeezes the Steam logo.");
        }
        using(var poster=new D.Bitmap(256,256)) {
            using(var paint=D.Graphics.FromImage(poster)) {
                paint.Clear(D.Color.DeepSkyBlue);
                paint.FillRectangle(D.Brushes.SandyBrown,0,132,256,124);
                paint.FillRectangle(D.Brushes.DarkSlateGray,92,42,72,177);
                paint.FillEllipse(D.Brushes.LightYellow,116,39,24,24);
            }
            using(var normalized=IconArt.NormalizeArtwork(poster))
                Check(normalized!=null && normalized.Width==256 && normalized.Height==256,
                    "The full-color poster was cut down to a detail.");
        }
        var originalIniFlags=File.GetAttributes(ini);
        var originalFolderFlags=File.GetAttributes(folder);

        string firefox=Path.Combine(fixtures,"Firefox.lnk");
        string deadlock=Path.Combine(fixtures,"Deadlock.url");
        const string url="steam://rungameid/1422450";
        File.WriteAllText(deadlock,"[InternetShortcut]\r\nURL="+url+"\r\nIconFile=original.ico\r\nIconIndex=0\r\n");
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic link=shell.CreateShortcut(firefox);
        link.TargetPath=System.Reflection.Assembly.GetExecutingAssembly().Location;
        link.WorkingDirectory=fixtures;
        link.Arguments="-profile Example";
        link.Description="Firefox fixture";
        link.IconLocation=originalIcon+",0";
        link.Save();
        File.SetAttributes(firefox,File.GetAttributes(firefox)|FileAttributes.ReadOnly);
        File.SetAttributes(deadlock,File.GetAttributes(deadlock)|FileAttributes.ReadOnly);
        try {
            var data=new DesktopData(fixtures,fixtures);
            var items=data.List();
            Check(items.Count==4 && items.Count(item=>item.Folder)==2,
                "Desktop folders were not listed along with the browser and game shortcuts.");
            string status=data.Apply(items,IconArt.AuroraPalette(),null,100);
            Check(status.StartsWith("Обновлено: 4"),"Repair fixtures failed to apply: "+status);
            link=shell.CreateShortcut(firefox);
            Check((string)link.IconLocation!=originalIcon+",0" && (string)link.Arguments=="-profile Example" &&
                (string)link.Description=="Firefox fixture" && (string)link.WorkingDirectory==fixtures &&
                (File.GetAttributes(firefox)&FileAttributes.ReadOnly)!=0,"Firefox metadata or its protection was lost.");
            Check(File.ReadAllText(ini).Contains("InfoTip=Original text") &&
                !File.ReadAllText(ini).Contains("IconResource="+originalIcon+",0") &&
                File.Exists(Path.Combine(plain,"desktop.ini")),"Folder settings were not preserved during apply.");
            var game=items.Single(item=>item.Path==deadlock);
            using(var entry=data.Artwork(game,false)) {
                int opaque=0;
                for(int x=0;x<entry.Width;x++)if(entry.GetPixel(x,entry.Height/2).A>=190)opaque++;
                Check(opaque>=146 && opaque<=174,"The Steam URL missed the uniform symbol size: "+opaque);
            }
            string steamExe=Path.Combine(fixtures,"steam.exe");
            File.Copy(System.Reflection.Assembly.GetExecutingAssembly().Location,steamExe);
            string steamLnk=Path.Combine(fixtures,"Steam launcher.lnk");
            dynamic steam=shell.CreateShortcut(steamLnk);
            steam.TargetPath=steamExe;
            steam.Arguments="-applaunch 1422450";
            steam.IconLocation=originalIcon+",0";
            steam.Save();
            var steamItem=new Shortcut{Path=steamLnk};
            Check(data.Apply(new[]{steamItem},IconArt.AuroraPalette(),null,100).StartsWith("Обновлено: 1"),
                "Deadlock size was lost when opening through the Steam executable shortcut.");
            using(var entry=data.Artwork(steamItem,false)) {
                int opaque=0;
                for(int x=0;x<entry.Width;x++)if(entry.GetPixel(x,entry.Height/2).A>=190)opaque++;
                Check(opaque>=146 && opaque<=174,"The Steam LNK missed the uniform symbol size: "+opaque);
            }
            var scoped=items.Concat(new[]{steamItem}).ToArray();
            status=data.Apply(scoped,IconArt.AuroraPalette(),null,57);
            Check(status.StartsWith("Обновлено: 5"),"Reapplying the shared glass backing failed: "+status);
            int plate=-1;
            foreach(var item in scoped) {
                using(var bitmap=data.Artwork(item,false)) {
                    // This point is inside the backing and outside every foreground.
                    int value=bitmap.GetPixel(44,40).A;
                    if(plate<0)plate=value;
                    Check(value==plate && value>50 && value<150,"A desktop item did not receive the shared backing: "+item.Name);
                }
            }
            var restored=new DesktopData(fixtures,fixtures);
            status=restored.Restore(scoped);
            Check(status.StartsWith("Восстановлено: 5"),"Repair fixtures failed to restore: "+status);
            Check(File.ReadAllText(deadlock).Contains(url) && File.ReadAllText(deadlock).Contains("IconFile=original.ico") &&
                (File.GetAttributes(deadlock)&FileAttributes.ReadOnly)!=0,"The original Steam shortcut or protection was lost.");
            Check((string)shell.CreateShortcut(firefox).IconLocation==originalIcon+",0" &&
                File.ReadAllText(ini).Contains("IconResource="+originalIcon+",0") &&
                File.ReadAllText(ini).Contains("InfoTip=Original text") && File.ReadAllText(ini).Contains("Logo=original.png") &&
                !File.Exists(Path.Combine(plain,"desktop.ini")) && File.GetAttributes(ini)==originalIniFlags &&
                File.GetAttributes(folder)==originalFolderFlags && File.ReadAllText(contents)=="Keep these contents",
                "Restoring the folder icon changed other folder data, metadata or the old Firefox icon.");
        } finally {
            File.SetAttributes(firefox,File.GetAttributes(firefox)&~FileAttributes.ReadOnly);
            File.SetAttributes(deadlock,File.GetAttributes(deadlock)&~FileAttributes.ReadOnly);
        }
    }
}
