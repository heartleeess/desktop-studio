using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using D = System.Drawing;

internal static class SystemIconSmoke {
    sealed class Storage : ISystemIconStore {
        readonly Dictionary<string,SystemIconValue> values=new Dictionary<string,SystemIconValue>(StringComparer.OrdinalIgnoreCase);
        readonly string source;
        public bool Full,FailNextFull;
        public int Refreshes;

        public Storage(string source) {this.source=source;}
        static string Key(SystemDesktopIcon icon,string name) {return icon.Id+"|"+name;}
        public SystemIconValue Read(SystemDesktopIcon icon,string name) {
            SystemIconValue value;
            return values.TryGetValue(Key(icon,name),out value) ? value : new SystemIconValue{Name=name};
        }
        public string Registered(SystemDesktopIcon icon,string name) {return source+",0";}
        public void Write(SystemDesktopIcon icon,SystemIconValue value) {
            if(value.Name=="full" && FailNextFull) {
                FailNextFull=false;
                throw new IOException("Synthetic write failure");
            }
            var key=Key(icon,value.Name);
            if(value.Data==null)values.Remove(key);
            else values[key]=value;
        }
        public bool BinHasItems() {return Full;}
        public void Notify(bool systemIcons) {Refreshes++;}
    }

    static void Check(bool state,string message) {
        if(!state)throw new InvalidOperationException(message);
    }

    internal static void Run(string temp) {
        string directory=Directory.CreateDirectory(Path.Combine(temp,"SystemIconFixtures")).FullName;
        string original=Path.Combine(directory,"original.ico");
        using(var model=new D.Bitmap(128,128)) {
            using(var paint=D.Graphics.FromImage(model))
                paint.FillEllipse(D.Brushes.CornflowerBlue,12,12,104,104);
            IconArt.Save(model,original);
        }
        var bin=SystemDesktopIcon.All.First(item=>item.RecycleBin);
        var storage=new Storage(original);
        var prior=new SystemIconValue{Name="empty",Data=original+",0",Expand=true};
        storage.Write(bin,prior);
        storage.Write(bin,new SystemIconValue{Name="foreign",Data="Leave other values alone"});
        var desktop=new DesktopData(directory,directory,storage);
        var icons=desktop.List();
        Check(icons.Count==SystemDesktopIcon.All.Length && icons.All(item=>item.SystemIcon!=null),
            "The Windows desktop namespace was not listed with filesystem shortcuts.");
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        var firefox=Path.Combine(directory,"Firefox.lnk");
        dynamic link=shell.CreateShortcut(firefox);
        link.TargetPath=System.Reflection.Assembly.GetExecutingAssembly().Location;
        link.IconLocation=original+",0";
        link.Save();
        using(var large=ShellIconArtwork.ReadFile(firefox))
            Check(large!=null && large.Width==256,"The shell did not return 256-pixel dock artwork.");
        icons=desktop.List();
        Check(icons.Any(item=>item.Path==firefox) && desktop.Apply(icons,IconArt.InkPalette(),null).StartsWith("Обновлено: 6"),
            "The same theme did not apply to Firefox and the Windows icons.");
        string empty=storage.Read(bin,"empty").Data,full=storage.Read(bin,"full").Data;
        Check(empty!=full && storage.Read(bin,"").Data==empty && storage.Refreshes==1,
            "The Recycle Bin did not preserve its two states.");
        storage.Full=true;
        var reopened=new DesktopData(directory,directory,storage);
        Check(reopened.Apply(reopened.List(),IconArt.WhitePalette(),null).StartsWith("Обновлено: 6") &&
            storage.Read(bin,"").Data==storage.Read(bin,"full").Data && storage.Read(bin,"full").Data!=full,
            "Reapplying a theme lost the current Recycle Bin state.");
        using(var artwork=reopened.Artwork(icons.First(item=>item.SystemIcon==bin),false)) {
            Check(artwork!=null && artwork.Width==256 && artwork.GetPixel(128,33).A>10,
                "The shell icon did not render a high-resolution frame.");
        }
        string before=storage.Read(bin,"empty").Data;
        storage.FailNextFull=true;
        Check(reopened.Apply(icons.Where(item=>item.SystemIcon==bin),IconArt.InkPalette(),null).StartsWith("Обновлено: 0") &&
            storage.Read(bin,"empty").Data==before,"Failed Recycle Bin update did not roll back.");
        Check(reopened.Restore(icons.Where(item=>item.Path==firefox)).StartsWith("Восстановлено: 1") &&
            storage.Read(bin,"full").Data!=null && (string)shell.CreateShortcut(firefox).IconLocation==original+",0",
            "A selected file restore changed an unselected system icon.");
        Check(reopened.Restore(icons.Where(item=>item.SystemIcon!=null)).StartsWith("Восстановлено: 5") && storage.Read(bin,"full").Data==null &&
            storage.Read(bin,"").Data==null && storage.Read(bin,"empty").Data==prior.Data && storage.Read(bin,"empty").Expand &&
            storage.Read(bin,"foreign").Data=="Leave other values alone" &&
            (string)shell.CreateShortcut(firefox).IconLocation==original+",0",
            "The previous icon values were not restored exactly.");
    }
}
