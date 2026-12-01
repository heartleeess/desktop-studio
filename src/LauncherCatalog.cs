using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal static class LauncherCatalog {
    public static Shortcut[] Read() {
        var shortcuts=Read(new[]{
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
        });
        var known=new HashSet<string>(shortcuts.Select(item=>item.Name),StringComparer.CurrentCultureIgnoreCase);
        var results=new List<Shortcut>(shortcuts);
        try {
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            dynamic folder=shell.NameSpace("shell:AppsFolder");
            if(folder!=null)foreach(dynamic entry in folder.Items()) {
                string name=(string)entry.Name,id=(string)entry.Path;
                string path=AppFolder+id;
                if(id!=null && id.Contains("!") && !String.IsNullOrWhiteSpace(name) &&
                   IsPackagedPath(path) && known.Add(name))
                    results.Add(new Shortcut{Path=path,DisplayName=name});
            }
        } catch(System.Runtime.InteropServices.COMException) {}
        catch(Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) {}
        return results.ToArray();
    }

    const string AppFolder=@"shell:AppsFolder\";
    internal static bool IsPackagedPath(string path) {
        if(path==null || !path.StartsWith(AppFolder,StringComparison.OrdinalIgnoreCase))return false;
        string id=path.Substring(AppFolder.Length);
        return id.Length>0 && id.All(part=>Char.IsLetterOrDigit(part) || part=='_' || part=='.' || part=='-' || part=='!');
    }

    internal static Shortcut[] Read(IEnumerable<string> roots) {
        var appNames=new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        var result=new List<Shortcut>();
        var folders=new Stack<string>(roots.Reverse().Where(path=>!String.IsNullOrEmpty(path)));
        while(folders.Count!=0) {
            var folder=folders.Pop();
            try {
                if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)continue;
                foreach(string path in Directory.EnumerateFiles(folder,"*.lnk")) {
                    if(!String.Equals(Path.GetExtension(path),".lnk",StringComparison.OrdinalIgnoreCase) ||
                        (File.GetAttributes(path)&FileAttributes.Hidden)!=0)continue;
                    string name=Path.GetFileNameWithoutExtension(path);
                    if(appNames.Add(name))result.Add(new Shortcut{Path=path});
                }
                foreach(string child in Directory.EnumerateDirectories(folder))folders.Push(child);
            } catch(IOException) {}
            catch(UnauthorizedAccessException) {}
        }
        return result.OrderBy(item=>item.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
}
