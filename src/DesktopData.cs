using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Windows.Input;
using D = System.Drawing;

[Flags]
internal enum DockWidgets { None=0, Tray=1, Volume=2, Clock=4 }

internal sealed class Settings {
    public string InterfaceTheme { get; set; }
    public TaskbarAppearance TaskbarAppearance { get; set; }
    public string DockTheme { get; set; }
    public bool DockVertical { get; set; }
    public DockWidgets DockWidgets { get; set; }
    public string[] DockPins { get; set; }
    public string[] Gradient { get; set; }
    public int? IconBackgroundTransparency { get; set; }
    public Settings() {
        InterfaceTheme="Black"; Gradient=IconArt.WhitePalette();
    }
}
internal sealed class Backup {
    public string Path { get; set; }
    public string Icon { get; set; }
    public string Index { get; set; }
    public string Program { get; set; }
    public bool SteamAlias { get; set; }
    public string SteamArtwork { get; set; }
    public Dictionary<string,string> SourcePngs { get; set; }
    public SystemIconValue[] SystemValues { get; set; }
    public FolderIconBackup FolderIcon { get; set; }
}
internal sealed class Shortcut {
    public string Path { get; set; }
    public SystemDesktopIcon SystemIcon { get {return SystemDesktopIcon.Find(Path);} }
    public string Name { get {var native=SystemIcon;return DisplayName ?? (native!=null ? native.Name :
        Folder ? System.IO.Path.GetFileName(Path) : System.IO.Path.GetFileNameWithoutExtension(Path));} }
    public bool Common { get; set; }
    public bool Folder { get; set; }
    public string DisplayName { get; set; }
    public string DesktopPath { get; set; }
    public string SelectionPath { get {return DesktopPath ?? Path;} }
    public bool Web { get { return !Folder && System.IO.Path.GetExtension(Path).Equals(".url",StringComparison.OrdinalIgnoreCase); } }
    public bool Selected { get; set; }
    public bool Executable { get {return !Folder && System.IO.Path.GetExtension(Path).Equals(".exe",StringComparison.OrdinalIgnoreCase);} }
    public string Caption { get {return SystemIcon!=null ? Name+"  ·  системный" : Folder ? Name+"  ·  папка" : Executable ? Name+"  ·  через ярлык" : Common ? Name+"  ·  общий" : Name;} }
}
internal sealed class DesktopData {
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern uint GetPrivateProfileString(string part,string key,string fallback,StringBuilder value,uint length,string file);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool WritePrivateProfileString(string part,string key,string value,string file);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern void SHChangeNotify(int type,uint flags,string item,IntPtr zero);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern uint ExtractIconEx(string file,int index,IntPtr[] large,IntPtr[] small,uint amount);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern int SHDefExtractIcon(string file,int index,uint flags,out IntPtr icon,IntPtr small,uint size);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    readonly string root,personalDesktop,listedCommonDesktop;
    readonly SystemIconEdits systemIcons;
    readonly IconArtworkStore artworkStore;
    readonly JavaScriptSerializer json=new JavaScriptSerializer();
    readonly dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
    string BackupFile {get{return Path.Combine(root,"icons-backup.json");}}
    string SettingsFile {get{return Path.Combine(root,"settings.json");}}
    public Settings State {get;private set;}
    public DesktopData(string directory) : this(directory,Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),CommonDesktop,true,new SystemIconEdits(new WindowsSystemIcons())) {}
    internal DesktopData(string directory,string desktop,string common="") : this(directory,desktop,common,true,null) {}
    internal DesktopData(string directory,string desktop,ISystemIconStore store) : this(directory,desktop,"",true,new SystemIconEdits(store)) {}
    DesktopData(string directory,string desktop,string common,bool loadSettings,SystemIconEdits systemIcons) {
        this.systemIcons=systemIcons;
        listedCommonDesktop=common;
        personalDesktop=desktop;
        root=directory; Directory.CreateDirectory(root);
        artworkStore=new IconArtworkStore(root);
        if(!loadSettings)return;
        State=File.Exists(SettingsFile) ? json.Deserialize<Settings>(File.ReadAllText(SettingsFile)) : new Settings();
        if (State.Gradient==null || State.Gradient.Length!=2) State.Gradient=new Settings().Gradient;
    }
    static string Ini(Shortcut item,string key) {
        var value=new StringBuilder(32768);
        GetPrivateProfileString("InternetShortcut",key,"",value,(uint)value.Capacity,item.Path);
        return value.ToString();
    }
    List<Backup> Backups() {
        if (!File.Exists(BackupFile)) return new List<Backup>();
        using(var stream=File.Open(BackupFile,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var reader=new StreamReader(stream))
            return json.Deserialize<List<Backup>>(reader.ReadToEnd()) ?? new List<Backup>();
    }
    void Write(string path,object value) {
        string temp=path+".tmp";
        File.WriteAllText(temp,json.Serialize(value));
        if (File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path);
    }
    public void Save() { Write(SettingsFile,State); }
    public DesktopData NewIconSession() { return new DesktopData(root,personalDesktop,listedCommonDesktop,false,systemIcons); }
    public List<Shortcut> List(bool includePrograms=false) {
        var result=new List<Shortcut>();
        var savedAliases=Backups().Where(entry=>entry.Program!=null).ToArray();
        var aliases=savedAliases.Where(entry=>File.Exists(entry.Path)).ToDictionary(entry=>entry.Path,StringComparer.OrdinalIgnoreCase);
        var aliasTargets=new HashSet<string>(aliases.Values.Select(entry=>entry.Program),StringComparer.OrdinalIgnoreCase);
        var orphanTargets=new HashSet<string>(savedAliases.Where(entry=>!aliases.ContainsKey(entry.Path))
            .Select(entry=>entry.Program),StringComparer.OrdinalIgnoreCase);
        var folders=new[]{personalDesktop,listedCommonDesktop};
        foreach(string folder in folders.Distinct(StringComparer.OrdinalIgnoreCase)) {
            if (!Directory.Exists(folder)) continue;
            foreach(string file in Directory.EnumerateFiles(folder)) {
                if(aliasTargets.Contains(file))continue;
                var item=new Shortcut{Path=file,Common=folder!=folders[0]};
                Backup alias;
                if(aliases.TryGetValue(file,out alias))item.DesktopPath=alias.Program;
                var ext=Path.GetExtension(file);
                if(ext.Equals(".lnk",StringComparison.OrdinalIgnoreCase) || item.Web)result.Add(item);
                else if(includePrograms && !item.Common && item.Executable) {
                    var attributes=File.GetAttributes(file);
                    if((attributes&FileAttributes.ReparsePoint)==0 &&
                       ((attributes&FileAttributes.Hidden)==0 || orphanTargets.Contains(file)))result.Add(item);
                }
            }
        }
        if(Directory.Exists(personalDesktop))
            result.AddRange(Directory.EnumerateDirectories(personalDesktop)
                .Where(path=>!Same(path,artworkStore.LibraryPath) && DesktopFolderIcon.IsPersonalFolder(path,personalDesktop,true))
                .Select(path=>new Shortcut{Path=path,Folder=true}));
        if(systemIcons!=null)result.AddRange(SystemDesktopIcon.All.Select(icon=>new Shortcut{Path=icon.Path}));
        return result.OrderBy(s=>s.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    internal static bool IsDockPin(string path) {
        if(String.IsNullOrWhiteSpace(path) || path.IndexOfAny(Path.GetInvalidPathChars())>=0 ||
            !Path.IsPathRooted(path))return false;
        var extension=Path.GetExtension(path);
        return Same(extension,".lnk") || Same(extension,".url") || Same(extension,".exe");
    }

    internal string DockPinTarget(string path) {
        if(!IsDockPin(path) || !File.Exists(path))return null;
        var item=new Shortcut{Path=path};
        if(item.Web)return null;
        if(item.Executable)return path;
        try {
            dynamic link=shell.CreateShortcut(path);
            // A shortcut with arguments may launch a different profile or a game.
            if(!String.IsNullOrWhiteSpace((string)link.Arguments))return null;
            string target=Environment.ExpandEnvironmentVariables((string)link.TargetPath ?? "");
            return Same(Path.GetExtension(target),".exe") ? target : null;
        } catch(COMException){return null;}
    }

    Backup Original(Shortcut item) {
        return item.Web ? new Backup{Path=item.Path,Icon=Ini(item,"IconFile"),Index=Ini(item,"IconIndex")} :
            new Backup{Path=item.Path,Icon=(string)shell.CreateShortcut(item.Path).IconLocation};
    }
    static bool Same(string a,string b) {return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    string SteamGameId(Shortcut item) {
        if(item==null || item.SystemIcon!=null || item.Folder || item.Executable ||
           !File.Exists(item.Path))return null;
        if(item.Web) {
            Uri url;
            if(!Uri.TryCreate(Ini(item,"URL"),UriKind.Absolute,out url) || !Same(url.Scheme,"steam") ||
               (!Same(url.Host,"rungameid") && !Same(url.Host,"run")))return null;
            string first=url.AbsolutePath.Trim('/').Split('/')[0];
            uint id;
            return UInt32.TryParse(first,out id) && id>0 ? id.ToString() : null;
        }
        dynamic link=shell.CreateShortcut(item.Path);
        if(!Same(Path.GetFileName((string)link.TargetPath),"steam.exe"))return null;
        var app=System.Text.RegularExpressions.Regex.Match((string)link.Arguments ?? "",
            @"(?:^|\s)-applaunch\s+""?([0-9]+)(?:[""\s]|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return app.Success ? app.Groups[1].Value : null;
    }
    bool IsSteamGame(Shortcut item) {return SteamGameId(item)!=null;}

    static string IconReference(Shortcut item,Backup saved,out int index) {
        string source=saved.Icon ?? "";
        index=0;
        if(item.Web)int.TryParse(saved.Index,out index);
        else {
            int comma=source.LastIndexOf(',');
            if(comma>=0 && int.TryParse(source.Substring(comma+1),out index))source=source.Substring(0,comma);
        }
        source=Environment.ExpandEnvironmentVariables(source.Trim().Trim('"'));
        if(source.Length>0 && !Path.IsPathRooted(source))
            source=Path.Combine(Path.GetDirectoryName(item.Path),source);
        return source;
    }

    static D.Bitmap ReadSavedArtwork(Shortcut item,Backup saved) {
        int index;
        return ReadArtwork(IconReference(item,saved,out index),index);
    }

    string CachedSteamIcon(Backup saved) {
        Guid key;
        if(String.IsNullOrEmpty(saved.SteamArtwork) ||
           !Guid.TryParseExact(Path.GetFileNameWithoutExtension(saved.SteamArtwork),"N",out key))return null;
        return Path.Combine(root,"SteamArtwork",key.ToString("N")+".ico");
    }


    public D.Bitmap Artwork(Shortcut item,bool original) {
        var backup=original && item!=null && !item.Executable ? Backups().FirstOrDefault(x=>Same(x.Path,item.Path)) : null;
        return Artwork(item,original,backup);
    }
    D.Bitmap Artwork(Shortcut item,bool original,Backup backup) {
        if(item==null)return null;
        var native=item.SystemIcon;
        string variant=native!=null && systemIcons!=null ? systemIcons.CurrentState(native) : "";
        if(original) {
            var stored=artworkStore.ReadOriginal(backup,variant);
            if(stored!=null)return stored;
        }
        if(native!=null)return systemIcons==null ? null : systemIcons.Artwork(native,variant,backup==null ? null : backup.SystemValues);
        if(item.Folder)return DesktopFolderIcon.IsPersonalFolder(item.Path,personalDesktop,false) ?
            DesktopFolderIcon.Artwork(item.Path,backup==null ? null : backup.FolderIcon) : null;
        if(!File.Exists(item.Path))return null;
        if(item.Executable)return ReadArtwork(item.Path,0) ?? ShellIconArtwork.ReadFile(item.Path);
        var saved=backup ?? Original(item);
        var artwork=ReadSavedArtwork(item,saved);
        if(artwork!=null)return artwork;
        if(original && IsSteamGame(item)) {
            var cached=ReadArtwork(CachedSteamIcon(saved),0);
            if(cached!=null)return cached;
        }
        if(item.Web)return original && backup!=null ? null : ShellIconArtwork.ReadFile(item.Path);
        string target=(string)shell.CreateShortcut(item.Path).TargetPath;
        artwork=ReadArtwork(target,0) ?? ShellIconArtwork.ReadFile(target);
        if(artwork!=null || backup!=null)return artwork;
        return ShellIconArtwork.ReadFile(item.Path);
    }

    internal Dictionary<string,ImageSource> DockArt(string[] paths) {
        var result=new Dictionary<string,ImageSource>(StringComparer.OrdinalIgnoreCase);
        var backups=Backups();
        foreach(string path in paths) {
            try {
                using(var icon=Artwork(new Shortcut{Path=path},true,backups.FirstOrDefault(entry=>Same(entry.Path,path))))
                using(var crop=icon==null ? null : IconArt.CropForeground(icon))
                    result[path]=icon==null ? null : IconArt.View(crop ?? icon);
            } catch(Exception ex) {
                if(!(ex is IOException || ex is UnauthorizedAccessException || ex is COMException ||
                    ex is ArgumentException || ex is System.ComponentModel.Win32Exception))throw;
                Trace.TraceWarning("Dock shortcut icon could not be read: "+ex.Message);
            }
        }
        return result;
    }
    internal static D.Bitmap ReadArtwork(string source,int index) {
        if(String.IsNullOrWhiteSpace(source))return null;
        source=Environment.ExpandEnvironmentVariables(source.Trim().Trim('"'));
        if(!File.Exists(source))return null;
        try {
            if(source.EndsWith(".ico",StringComparison.OrdinalIgnoreCase)) {
                using(var stream=File.OpenRead(source)) {
                    var decoder=new IconBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                    var frame=decoder.Frames.OrderByDescending(f=>f.PixelWidth*f.PixelHeight).ThenByDescending(f=>f.Format.BitsPerPixel).First();
                    var png=new PngBitmapEncoder();
                    png.Frames.Add(frame);
                    using(var encoded=new MemoryStream()) {
                        png.Save(encoded);
                        encoded.Position=0;
                        using(var image=new D.Bitmap(encoded))return new D.Bitmap(image);
                    }
                }
            }
            var handles=new IntPtr[1];
            if(SHDefExtractIcon(source,index,0,out handles[0],IntPtr.Zero,256)!=0 || handles[0]==IntPtr.Zero) {
                if(handles[0]!=IntPtr.Zero)DestroyIcon(handles[0]);
                handles[0]=IntPtr.Zero;
                ExtractIconEx(source,index,handles,null,1);
            }
            if(handles[0]==IntPtr.Zero)return null;
            try {using(var icon=D.Icon.FromHandle(handles[0]))return icon.ToBitmap();}
            finally {DestroyIcon(handles[0]);}
        } catch(ArgumentException){return null;}
        catch(IOException){return null;}
        catch(NotSupportedException){return null;}
        catch(InvalidOperationException){return null;}
    }



    static string Optional(string value) {return String.IsNullOrEmpty(value) ? null : value;}
    static void SetIcon(dynamic shell,Shortcut item,string file,string index) {
        if(!File.Exists(item.Path))throw new FileNotFoundException("Ярлык удалён",item.Path);
        var attributes=File.GetAttributes(item.Path);
        bool readOnly=(attributes&FileAttributes.ReadOnly)!=0;
        if(readOnly)File.SetAttributes(item.Path,attributes&~FileAttributes.ReadOnly);
        try {
            using(File.Open(item.Path,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)) {}
            if(item.Web) {
                WriteUrlIcon(item,file,index);
            } else {
                dynamic link=shell.CreateShortcut(item.Path);
                string original=(string)link.IconLocation;
                try {
                    link.IconLocation=index==null ? (file ?? "") : file+","+index;
                    link.Save();
                    if(index!=null && !SameIconLocation((string)shell.CreateShortcut(item.Path).IconLocation,file,index))
                        throw new System.ComponentModel.Win32Exception(5,"Windows не сохранила значок ярлыка.");
                } catch {
                    dynamic rollback=shell.CreateShortcut(item.Path);
                    if(!Same((string)rollback.IconLocation,original)) {
                        rollback.IconLocation=original;
                        rollback.Save();
                    }
                    throw;
                }
            }
        } finally {
            if(readOnly && File.Exists(item.Path))File.SetAttributes(item.Path,File.GetAttributes(item.Path)|FileAttributes.ReadOnly);
        }
        SHChangeNotify(0x2000,5,item.Path,IntPtr.Zero);
    }
    static void WriteUrlIcon(Shortcut item,string file,string index) {
        string temp=Path.Combine(Path.GetDirectoryName(item.Path),Guid.NewGuid().ToString("N")+".tmp");
        try {
            File.Copy(item.Path,temp);
            if(!WritePrivateProfileString("InternetShortcut","IconFile",Optional(file),temp) ||
               !WritePrivateProfileString("InternetShortcut","IconIndex",Optional(index),temp))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            WritePrivateProfileString(null,null,null,temp);
            var staged=new Shortcut{Path=temp};
            if(!Same(Ini(staged,"IconFile"),file ?? "") || !Same(Ini(staged,"IconIndex"),index ?? ""))
                throw new IOException("Проводник не сохранил значок интернет-ярлыка.");
            File.Replace(temp,item.Path,null);
            WritePrivateProfileString(null,null,null,item.Path);
        } finally {
            if(File.Exists(temp))File.Delete(temp);
        }
    }
    static bool SameIconLocation(string location,string file,string index) {
        if(String.IsNullOrEmpty(location))return false;
        int split=location.LastIndexOf(',');
        return split>=0 && Same(location.Substring(0,split).Trim().Trim('"'),file) &&
            Same(location.Substring(split+1).Trim(),index);
    }

    const int SharedBatchSize=24;
    bool LiveDesktop {get{return Same(personalDesktop,Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));}}
    static string CommonDesktop {get{return Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);}}
    static bool IsSharedPath(string file) {
        return !String.IsNullOrEmpty(CommonDesktop) && Same(Path.GetDirectoryName(Path.GetFullPath(file)),CommonDesktop);
    }
    static bool AccessDenied(Exception ex) {
        var native=ex as System.ComponentModel.Win32Exception;
        return ex is UnauthorizedAccessException || ex.HResult==unchecked((int)0x80070005) ||
            (native!=null && native.NativeErrorCode==5);
    }
    void SetOrQueue(Shortcut item,string icon,string index,List<Backup> queued) {
        try {
            SetIcon(shell,item,icon,index);
        } catch(Exception ex) {
            if(!IsSharedPath(item.Path) || !AccessDenied(ex)) throw;
            queued.Add(new Backup{Path=item.Path,Icon=icon,Index=index});
        }
    }
    static void WriteShared(List<Backup> queued,Action<Backup> success,List<string> errors) {
        for(int start=0;start<queued.Count;start+=SharedBatchSize) {
            var batch=queued.Skip(start).Take(SharedBatchSize).ToArray();
            int mask;
            try {
                var payload=batch.Select(x=>new Backup{Path=Path.GetFileName(x.Path),Icon=x.Icon,Index=x.Index}).ToArray();
                var encoded=Convert.ToBase64String(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(payload)));
                var app=System.Reflection.Assembly.GetExecutingAssembly().Location;
                using(var child=Process.Start(new ProcessStartInfo(app,"--write-shared-icons "+encoded){
                    UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory})) {
                    if(child==null)throw new InvalidOperationException("Windows не запустила операцию с общими ярлыками.");
                    child.WaitForExit();
                    mask=child.ExitCode;
                    if(mask<0 || mask>=(1<<batch.Length)) throw new InvalidOperationException("Windows не выполнила операцию с общими ярлыками.");
                }
            } catch(Exception ex) {
                var native=ex as System.ComponentModel.Win32Exception;
                string message=native!=null && native.NativeErrorCode==1223 ?
                    "Запрос прав администратора отменён." : ex.Message;
                foreach(var item in queued.Skip(start))errors.Add(Path.GetFileName(item.Path)+": "+message);
                return;
            }
            for(int i=0;i<batch.Length;i++){
                if((mask&(1<<i))!=0)success(batch[i]);
                else errors.Add(Path.GetFileName(batch[i].Path)+": Windows не разрешила изменить общий ярлык.");
            }
        }
    }
    static string SharedTarget(string name) {
        if(String.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
            !String.Equals(Path.GetFileName(name),name,StringComparison.Ordinal) ||
            !new[]{".lnk",".url"}.Contains(Path.GetExtension(name),StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("Недопустимое имя ярлыка.");
        string target=Path.Combine(CommonDesktop,name);
        if(!IsSharedPath(target))throw new ArgumentException("Ярлык находится вне общего рабочего стола.");
        return target;
    }
    internal static int WriteSharedElevated(string encoded) {
        try {
            using(var identity=System.Security.Principal.WindowsIdentity.GetCurrent()) {
                if(!new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
                    return -1;
            }
            if(String.IsNullOrEmpty(CommonDesktop) || (File.GetAttributes(CommonDesktop)&FileAttributes.ReparsePoint)!=0)
                return -1;
            var payload=new JavaScriptSerializer().Deserialize<Backup[]>(Encoding.UTF8.GetString(Convert.FromBase64String(encoded)));
            if(payload==null || payload.Length==0 || payload.Length>SharedBatchSize)return -1;
            dynamic writer=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            int mask=0;
            for(int i=0;i<payload.Length;i++) {
                try {
                    var request=payload[i];
                    string target=SharedTarget(request.Path);
                    if((File.GetAttributes(target)&FileAttributes.ReparsePoint)!=0)continue;
                    SetIcon(writer,new Shortcut{Path=target},request.Icon,request.Index);
                    mask|=1<<i;
                } catch(Exception) {}
            }
            return mask;
        } catch(Exception) {return -1;}
    }
    internal static bool SharedScopeCheck() {
        if(!IsSharedPath(SharedTarget("DesktopStudio-test.lnk")))return false;
        foreach(string rejected in new[]{"..\\other.lnk","C:\\test.url","site.url:stream","app.exe"}) {
            try {SharedTarget(rejected);return false;}
            catch(ArgumentException) {}
        }
        return true;
    }
    const string ProgramAliasDescription="Desktop Studio: оформленный ярлык программы";
    const string SteamAliasDescription="Desktop Studio: оформленный ярлык Steam";

    string CreateProgramAlias(Shortcut item,string icon,Backup captured,List<Backup> backups,bool steam=false) {
        string file=Path.GetFullPath(item.Path);
        string desktop=personalDesktop;
        if((!item.Executable && !steam) || !Same(Path.GetDirectoryName(file),desktop) ||
           (File.GetAttributes(file)&(FileAttributes.ReparsePoint|FileAttributes.Hidden))!=0)
            throw new InvalidOperationException("Этот файл нельзя заменить оформленным ярлыком.");

        string name=Path.GetFileNameWithoutExtension(file);
        string alias=Path.ChangeExtension(file,".lnk");
        if(File.Exists(alias) || Directory.Exists(alias))
            alias=Path.Combine(desktop,name+" — стекло.lnk");
        if(File.Exists(alias) || Directory.Exists(alias))
            throw new IOException("Имя оформленного ярлыка уже занято.");
        string staging=Path.Combine(desktop,"."+Guid.NewGuid().ToString("N")+".lnk");
        var backup=new Backup{Path=alias,Icon=steam ? captured.Icon : file,Index=captured.Index,Program=file,
            SteamAlias=steam,SteamArtwork=captured.SteamArtwork,SourcePngs=captured.SourcePngs};
        bool moved=false,registered=false,replaced=false;
        try {
            dynamic link=shell.CreateShortcut(staging);
            link.TargetPath=file;
            link.WorkingDirectory=desktop;
            link.Description=steam ? SteamAliasDescription : ProgramAliasDescription;
            link.IconLocation=icon+",0";
            link.Save();

            replaced=backups.Remove(captured);
            backups.Add(backup);
            registered=true;
            Write(BackupFile,backups);
            File.Move(staging,alias);
            moved=true;
            File.SetAttributes(file,File.GetAttributes(file)|FileAttributes.Hidden);
        } catch {
            if(moved)File.Delete(alias);
            if(registered) {
                backups.Remove(backup);
                if(replaced)backups.Add(captured);
                Write(BackupFile,backups);
            }
            throw;
        } finally {if(File.Exists(staging))File.Delete(staging);}
        SHChangeNotify(0x2000,5,file,IntPtr.Zero);
        SHChangeNotify(0x2000,5,alias,IntPtr.Zero);
        return alias;
    }

    void RestoreProgramAlias(Backup entry) {
        string desktop=personalDesktop;
        if(!Same(Path.GetDirectoryName(entry.Program),desktop) || !Same(Path.GetDirectoryName(entry.Path),desktop))
            throw new InvalidOperationException("Файлы программы перенесены с рабочего стола.");
        if(File.Exists(entry.Program)) {
            var attrs=File.GetAttributes(entry.Program);
            if((attrs&FileAttributes.ReparsePoint)!=0)throw new IOException("Исходный файл был заменён ссылкой.");
            if(entry.SteamAlias) {
                var original=new Shortcut{Path=entry.Program};
                if(!Same(Ini(original,"IconFile"),entry.Icon ?? "") || !Same(Ini(original,"IconIndex"),entry.Index ?? "")) {
                    string icon,index;
                    OriginalLinkIcon(original,entry,out icon,out index);
                    SetIcon(shell,original,icon,index);
                }
            }
            File.SetAttributes(entry.Program,attrs&~FileAttributes.Hidden);
            SHChangeNotify(0x2000,5,entry.Program,IntPtr.Zero);
        }
        if(File.Exists(entry.Path)) {
            dynamic link=shell.CreateShortcut(entry.Path);
            string description=entry.SteamAlias ? SteamAliasDescription : ProgramAliasDescription;
            if((string)link.Description==description && Same((string)link.TargetPath,entry.Program)) {
                File.Delete(entry.Path);
                SHChangeNotify(0x2000,5,entry.Path,IntPtr.Zero);
            }
        }
    }

    sealed class PreparedIcon {
        public Shortcut Item;
        public Backup Original;
        public SystemIconValue[] SystemValues;
        public string Icon;
        public bool CreateSteamAlias;
    }

    public string Apply(IEnumerable<Shortcut> items,string[] palette,string custom,int? backgroundTransparency=null) {
        using(artworkStore.BeginEditing())
        using(var batch=artworkStore.NewBatch())
        using(var renderer=new IconArt.TileRenderer(palette,512,backgroundTransparency)) {
            var backups=Backups();
            var prepared=new List<PreparedIcon>();
            var errors=new List<string>();
            bool importIco=custom!=null && custom.EndsWith(".ico",StringComparison.OrdinalIgnoreCase);
            using(var imported=custom==null ? null : importIco ? ReadArtwork(custom,0) : new D.Bitmap(custom)) {
                if(custom!=null && imported==null)throw new IOException("Не удалось открыть выбранное изображение.");
                foreach(var item in items.GroupBy(entry=>entry.Path,StringComparer.OrdinalIgnoreCase).Select(group=>group.First())) {
                    try {
                        var saved=backups.FirstOrDefault(entry=>Same(entry.Path,item.Path) ||
                            (entry.SteamAlias && !File.Exists(entry.Path) && Same(entry.Program,item.Path)));
                        var work=PrepareIcon(item,saved,batch,renderer,imported,importIco);
                        prepared.Add(work);
                    } catch(Exception ex){errors.Add(item.Name+": "+ex.Message);}
                }
            }

            // Every image is written as PNG and reopened to produce the final ICO first.
            if(errors.Count!=0 || prepared.Count==0)return Report("Обновлено",0,errors);
            batch.Publish();
            foreach(var work in prepared)
                if(!work.Item.Executable && !backups.Contains(work.Original))backups.Add(work.Original);
            Write(BackupFile,backups);
            return CommitPrepared(prepared,backups);
        }
    }

    PreparedIcon PrepareIcon(Shortcut item,Backup saved,IconArtworkStore.Batch batch,IconArt.TileRenderer renderer,
        D.Bitmap imported,bool importIco) {
        var native=item.SystemIcon;
        var work=new PreparedIcon{Item=item};
        if(native!=null) {
            if(systemIcons==null)throw new InvalidOperationException("Системные значки недоступны.");
            work.Original=saved ?? new Backup{Path=item.Path,SystemValues=systemIcons.Capture(native)};
            var states=native.RecycleBin ? new[]{"empty","full"} : new[]{""};
            work.SystemValues=states.Select(state=>{
                using(var actual=artworkStore.Capture(work.Original,state,
                    ()=>systemIcons.Artwork(native,state,work.Original.SystemValues))) {
                    string label=native.RecycleBin ? item.Name+"-"+state : item.Name;
                    return new SystemIconValue{Name=state,
                        Data=PrepareImage(batch,renderer,actual,imported,importIco,false,label)+",0"};
                }
            }).ToArray();
        } else {
            if(item.Folder && !DesktopFolderIcon.IsPersonalFolder(item.Path,personalDesktop,false))
                throw new InvalidOperationException("Папка находится за пределами личного рабочего стола.");
            if(!item.Folder && !File.Exists(item.Path))throw new FileNotFoundException("Ярлык удалён.",item.Path);
            bool steam=IsSteamGame(item) || (saved!=null && saved.SteamAlias);
            work.CreateSteamAlias=steam && item.Web && !item.Common && LiveDesktop &&
                (File.GetAttributes(item.Path)&(FileAttributes.Hidden|FileAttributes.ReparsePoint))==0;
            work.Original=saved ?? (item.Folder
                ? new Backup{Path=item.Path,FolderIcon=DesktopFolderIcon.Capture(item.Path)}
                : item.Executable ? new Backup{Path=item.Path,Icon=item.Path} : Original(item));
            if(item.Folder && !work.Original.FolderIcon.LogoCaptured) {
                work.Original.FolderIcon.Logo=DesktopFolderIcon.Capture(item.Path).Logo;
                work.Original.FolderIcon.LogoCaptured=true;
            }
            var source=work.Original.SteamAlias ? new Shortcut{Path=work.Original.Program} : item;
            using(var actual=artworkStore.Capture(work.Original,"",()=>steam
                ? ReadSavedArtwork(source,work.Original) ?? ReadArtwork(CachedSteamIcon(work.Original),0)
                : Artwork(item,true,item.Folder ? work.Original : saved))) {
                using(var fallback=actual==null && imported==null && steam && saved==null
                    ? ShellIconArtwork.ReadFile(item.Path) : null)
                    work.Icon=PrepareImage(batch,renderer,actual ?? fallback,imported,importIco,source.Web,item.Name);
            }
        }
        return work;
    }

    static string PrepareImage(IconArtworkStore.Batch batch,IconArt.TileRenderer renderer,D.Bitmap original,
        D.Bitmap imported,bool importIco,bool web,string label) {
        if(importIco)return batch.Save(imported,label);
        using(var output=renderer.Render(imported ?? original,web,label))return batch.Save(output,label);
    }

    string CommitPrepared(List<PreparedIcon> prepared,List<Backup> backups) {
        int count=0;
        var errors=new List<string>();
        var queued=new List<Backup>();
        var positions=DesktopView.IconPositions(prepared.Where(work=>work.CreateSteamAlias || work.Item.Folder && LiveDesktop).Select(work=>work.Item.Path));
        var replacements=new Dictionary<string,D.Point>(StringComparer.OrdinalIgnoreCase);
        bool changedSystem=false;
        foreach(var work in prepared) {
            var item=work.Item;
            try {
                var native=item.SystemIcon;
                if(native!=null) {
                    var values=work.SystemValues.ToList();
                    if(native.RecycleBin) {
                        string active=systemIcons.CurrentState(native);
                        values.Add(new SystemIconValue{Name="",Data=values.First(value=>value.Name==active).Data});
                    }
                    systemIcons.Apply(native,values.ToArray());
                    changedSystem=true;
                } else if(item.Folder) {
                    if(!DesktopFolderIcon.IsPersonalFolder(item.Path,personalDesktop,false))
                        throw new InvalidOperationException("Папка больше недоступна на рабочем столе.");
                    var current=DesktopFolderIcon.Capture(item.Path);
                    try {DesktopFolderIcon.Set(item.Path,work.Icon);}
                    catch {DesktopFolderIcon.Restore(item.Path,current);throw;}
                    D.Point point;
                    if(positions.TryGetValue(item.Path,out point))replacements[item.Path]=point;
                } else if(item.Executable || work.CreateSteamAlias) {
                    string alias=CreateProgramAlias(item,work.Icon,work.Original,backups,work.CreateSteamAlias);
                    D.Point point;
                    if(positions.TryGetValue(item.Path,out point))replacements[alias]=point;
                } else SetOrQueue(item,work.Icon,"0",queued);
                if(!queued.Any(entry=>Same(entry.Path,item.Path)))count++;
            } catch(Exception ex){errors.Add(item.Name+": "+ex.Message);}
        }
        WriteShared(queued,item=>count++,errors);
        if(systemIcons!=null && count>0)systemIcons.Notify(changedSystem);
        DesktopView.PositionIcons(replacements);
        return Report("Обновлено",count,errors);
    }


    static string Report(string label,int count,List<string> errors) {
        return label+": "+count+(errors.Count==0 ? "" : ". Ошибки ("+errors.Count+"): "+String.Join(" · ",errors.Take(3)));
    }
    public string Restore(IEnumerable<Shortcut> selection) {
        var paths=new HashSet<string>(selection.SelectMany(item=>new[]{item.Path,item.SelectionPath}),
            StringComparer.OrdinalIgnoreCase);
        using(artworkStore.BeginEditing())return RestoreArtwork(paths);
    }
    string RestoreArtwork(HashSet<string> paths) {
        var backups=Backups();
        var selected=backups.Where(entry=>paths.Contains(entry.Path) || paths.Contains(entry.Program)).ToArray();
        int count=0;
        bool changedSystem=false;
        var errors=new List<string>();
        var queued=new List<Backup>();
        var positions=DesktopView.IconPositions(selected.Where(entry=>entry.SteamAlias && File.Exists(entry.Path) || entry.FolderIcon!=null && LiveDesktop)
            .Select(entry=>entry.Path));
        var replacements=new Dictionary<string,D.Point>(StringComparer.OrdinalIgnoreCase);
        foreach(var entry in selected) {
            var native=SystemDesktopIcon.Find(entry.Path);
            if(native!=null) {
                try {
                    if(systemIcons==null)throw new InvalidOperationException("Системные значки недоступны.");
                    systemIcons.Apply(native,entry.SystemValues);
                    changedSystem=true;
                    backups.Remove(entry);
                    Write(BackupFile,backups);
                    count++;
                } catch(Exception ex){errors.Add(native.Name+": "+ex.Message);}
                continue;
            }
            if(entry.FolderIcon!=null) {
                try {
                    if(!DesktopFolderIcon.IsPersonalFolder(entry.Path,personalDesktop,false))
                        throw new InvalidOperationException("Исходная папка недоступна на рабочем столе.");
                    DesktopFolderIcon.Restore(entry.Path,entry.FolderIcon);
                    D.Point point;
                    if(positions.TryGetValue(entry.Path,out point))replacements[entry.Path]=point;
                    backups.Remove(entry);
                    Write(BackupFile,backups);
                    count++;
                } catch(Exception ex){errors.Add(Path.GetFileName(entry.Path)+": "+ex.Message);}
                continue;
            }
            if(entry.Program!=null) {
                try {
                    RestoreProgramAlias(entry);
                    D.Point point;
                    if(positions.TryGetValue(entry.Path,out point))replacements[entry.Program]=point;
                    backups.Remove(entry);
                    Write(BackupFile,backups);
                    count++;
                }
                catch(Exception ex){errors.Add(Path.GetFileName(entry.Path)+": "+ex.Message);}
                continue;
            }
            if (!File.Exists(entry.Path)) continue;
            var item=new Shortcut{Path=entry.Path};
            try {
                string file,index;
                OriginalLinkIcon(item,entry,out file,out index);
                SetOrQueue(item,file,index,queued);
                if(queued.Any(x=>Same(x.Path,item.Path)))continue;
                backups.Remove(entry);
                Write(BackupFile,backups);
                count++;
            } catch(Exception ex){errors.Add(item.Name+": "+ex.Message);}
        }
        WriteShared(queued,done=>{
            backups.RemoveAll(entry=>Same(entry.Path,done.Path));
            Write(BackupFile,backups);
            count++;
        },errors);
        if(systemIcons!=null && (changedSystem || count>0))systemIcons.Notify(changedSystem);
        DesktopView.PositionIcons(replacements);
        return Report("Восстановлено",count,errors);
    }

    void OriginalLinkIcon(Shortcut item,Backup entry,out string file,out string index) {
        file=entry.Icon;
        index=item.Web ? (entry.Index ?? "") : null;
        int savedIndex;
        var source=IconReference(item,entry,out savedIndex);
        if(String.IsNullOrEmpty(source))return;
        using(var artwork=ReadArtwork(source,savedIndex)) {
            if(artwork!=null)return;
            string cached=artworkStore.OriginalIco(entry,"") ?? CachedSteamIcon(entry);
            if(File.Exists(cached)){file=cached;index="0";}
        }
    }
}

internal static class IconArt {
    const float GlyphSize=84f;


    internal static D.Bitmap CropForeground(D.Bitmap image) {
        var pixels=ReadPixels(image,false);
        int left=image.Width, top=image.Height, right=-1, bottom=-1;
        for(int y=0;y<image.Height;y++)for(int x=0;x<image.Width;x++) {
            if(pixels[(y*image.Width+x)*4+3]<35)continue;
            left=Math.Min(left,x);top=Math.Min(top,y);right=Math.Max(right,x);bottom=Math.Max(bottom,y);
        }
        if(right<left || bottom<top)return null;
        int pad=Math.Max(1,Math.Max(right-left,bottom-top)/28);
        var box=D.Rectangle.Intersect(new D.Rectangle(0,0,image.Width,image.Height),
            D.Rectangle.FromLTRB(left-pad,top-pad,right+pad+1,bottom+pad+1));
        return image.Clone(box,D.Imaging.PixelFormat.Format32bppArgb);
    }

    static D.Bitmap TrimTranslucentBacking(D.Bitmap image) {
        var pixels=ReadPixels(image,false);
        int width=image.Width,height=image.Height;
        var columns=new int[width];
        var rows=new int[height];
        int strong=0;
        for(int y=0;y<height;y++)for(int x=0;x<width;x++) {
            if(pixels[(y*width+x)*4+3]<220)continue;
            columns[x]++;
            rows[y]++;
            strong++;
        }
        if(strong<Math.Max(20,width*height/400))return null;
        int columnCutoff=Math.Max(1,columns.Max()/16),rowCutoff=Math.Max(1,rows.Max()/16);
        int left=Array.FindIndex(columns,value=>value>=columnCutoff);
        int right=Array.FindLastIndex(columns,value=>value>=columnCutoff);
        int top=Array.FindIndex(rows,value=>value>=rowCutoff);
        int bottom=Array.FindLastIndex(rows,value=>value>=rowCutoff);
        if(left<0 || top<0 || right-left<3 || bottom-top<3)return null;
        int pad=Math.Max(2,Math.Max(right-left,bottom-top)/29);
        var bounds=D.Rectangle.Intersect(new D.Rectangle(0,0,width,height),
            D.Rectangle.FromLTRB(left-pad,top-pad,right+pad+1,bottom+pad+1));
        using(var regular=CropForeground(image)) {
            if(regular==null || (bounds.Width>=regular.Width*.86 && bounds.Height>=regular.Height*.86))return null;
        }

        // Remove a translucent backing only when the opaque artwork occupies a smaller area.
        using(var crop=image.Clone(bounds,D.Imaging.PixelFormat.Format32bppArgb)) {
            var clean=ReadPixels(crop,false);
            for(int i=3;i<clean.Length;i+=4) {
                byte alpha=clean[i];
                if(alpha<106)clean[i]=0;
                else if(alpha<220)clean[i]=(byte)(220*(alpha-106)/114);
            }
            return FromPixels(clean,crop.Width,crop.Height);
        }
    }

    internal static D.Bitmap NormalizeArtwork(D.Image artwork) {
        if(artwork==null)return null;
        var bitmap=artwork as D.Bitmap;
        if(bitmap!=null)return NormalizeBitmap(bitmap);
        using(var copy=new D.Bitmap(artwork))return NormalizeBitmap(copy);
    }
    static D.Bitmap NormalizeBitmap(D.Bitmap art) {
        using(var soft=TrimTranslucentBacking(art))
        using(var badge=soft==null ? RemoveLightLogoBacking(art) : null)
        using(var monochrome=soft==null && badge==null && !HasSilhouette(art) ? ClearCutout(art) : null)
            return CropForeground(soft ?? badge ?? monochrome ?? art);
    }

    static D.Bitmap FromPixels(byte[] pixels,int width,int height) {
        var bitmap=new D.Bitmap(width,height,D.Imaging.PixelFormat.Format32bppArgb);
        var data=bitmap.LockBits(new D.Rectangle(0,0,width,height),D.Imaging.ImageLockMode.WriteOnly,D.Imaging.PixelFormat.Format32bppArgb);
        try {
            for(int y=0;y<height;y++)Marshal.Copy(pixels,y*width*4,IntPtr.Add(data.Scan0,y*data.Stride),width*4);
        } finally {bitmap.UnlockBits(data);}
        return bitmap;
    }


    public static D.Bitmap RemoveLightLogoBacking(D.Bitmap artwork) {
        const int maxSize=256;
        double scale=Math.Min(1,maxSize/(double)Math.Max(artwork.Width,artwork.Height));
        int width=Math.Max(1,(int)Math.Round(artwork.Width*scale));
        int height=Math.Max(1,(int)Math.Round(artwork.Height*scale));
        if(Math.Min(width,height)<16)return null;
        using(var source=new D.Bitmap(width,height,D.Imaging.PixelFormat.Format32bppArgb)) {
            using(var graphics=D.Graphics.FromImage(source)) {
                graphics.InterpolationMode=D.Drawing2D.InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(artwork,new D.Rectangle(0,0,width,height));
            }
            var pixels=ReadPixels(source,false);
            int minX=width,minY=height,maxX=0,maxY=0,opaque=0,bright=0;
            for(int y=0;y<height;y++)for(int x=0;x<width;x++) {
                int pixel=(y*width+x)*4;
                if(pixels[pixel+3]<220)continue;
                opaque++;
                if(MinChannel(pixels,pixel)>=220)bright++;
                minX=Math.Min(minX,x);minY=Math.Min(minY,y);
                maxX=Math.Max(maxX,x);maxY=Math.Max(maxY,y);
            }
            int area=(maxX-minX+1)*(maxY-minY+1);
            if(opaque<64 || opaque<area*.63 || bright<opaque*.045 || bright>opaque*.54)return null;
            // Read just inside the visible perimeter, excluding anti-aliased silhouette pixels.
            var edge=new List<int>();
            int centerX=(minX+maxX)/2,centerY=(minY+maxY)/2;
            for(int i=1;i<16;i++) {
                int y=minY+(maxY-minY)*i/16,x=minX+(maxX-minX)*i/16;
                SampleBackingEdge(pixels,width,minX,y,1,0,centerX-minX,edge);
                SampleBackingEdge(pixels,width,maxX,y,-1,0,maxX-centerX,edge);
                SampleBackingEdge(pixels,width,x,minY,0,1,centerY-minY,edge);
                SampleBackingEdge(pixels,width,x,maxY,0,-1,maxY-centerY,edge);
            }
            if(edge.Count<24 || edge.Count(value=>value>=205)>edge.Count*.24)return null;
            edge.Sort();
            int backing=edge[edge.Count*3/4];
            if(backing>165 || backing-edge[edge.Count/4]>36)return null;
            double low=Math.Max(116,backing+34),high=Math.Max(223,low+32);
            int retained=0;
            for(int i=0;i<pixels.Length;i+=4) {
                double coverage=Clamp((MinChannel(pixels,i)-low)/(high-low));
                coverage=coverage*coverage*(3-2*coverage);
                pixels[i+3]=(byte)Math.Round(pixels[i+3]*coverage);
                if(pixels[i+3]>160)retained++;
                pixels[i]=pixels[i+1]=pixels[i+2]=255;
            }
            if(retained<opaque*.04 || retained>opaque*.56)return null;
            var mask=new D.Bitmap(width,height,D.Imaging.PixelFormat.Format32bppArgb);
            var data=mask.LockBits(new D.Rectangle(0,0,width,height),D.Imaging.ImageLockMode.WriteOnly,D.Imaging.PixelFormat.Format32bppArgb);
            try {
                for(int y=0;y<height;y++)Marshal.Copy(pixels,y*width*4,IntPtr.Add(data.Scan0,y*data.Stride),width*4);
            } finally {mask.UnlockBits(data);}
            return mask;
        }
    }
    static int MinChannel(byte[] pixels,int index) {
        return Math.Min(pixels[index],Math.Min(pixels[index+1],pixels[index+2]));
    }
    static void SampleBackingEdge(byte[] pixels,int width,int x,int y,int dx,int dy,int length,List<int> values) {
        for(int offset=0;offset<length-2;offset++) {
            int i=((y+offset*dy)*width+x+offset*dx)*4;
            if(pixels[i+3]<242)continue;
            int inner=i+(dy*width+dx)*8;
            if(pixels[inner+3]>=242)values.Add(MinChannel(pixels,inner));
            return;
        }
    }
    public static string[] ClearPalette() {return new[]{"#AF9F8E","#FFF5E6"};}
    static bool IsClear(string[] palette) {
        return palette.SequenceEqual(ClearPalette(),StringComparer.OrdinalIgnoreCase);
    }

    static D.Bitmap ClearCutout(D.Image artwork) {
        const int size=192;
        var mask=new D.Bitmap(size,size,D.Imaging.PixelFormat.Format32bppArgb);
        using(var g=D.Graphics.FromImage(mask)) {
            g.InterpolationMode=D.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(artwork,new D.Rectangle(0,0,size,size));
        }
        byte[] pixels=ReadPixels(mask,false);
        var edge=new List<int>();
        for(int offset=size/5;offset<size*4/5;offset+=12) {
            for(int direction=0;direction<4;direction++) {
                int step=direction<2 ? 4 : size*4;
                int limit=size*step;
                int origin=direction<2 ? offset*size*4 : offset*4;
                if((direction&1)!=0){origin+=limit-step;step=-step;}
                for(int n=0;n<size-2;n++) {
                    int index=origin+n*step;
                    if(pixels[index+3]<225)continue;
                    int inward=index+step*2;
                    if(pixels[inward+3]>=225)edge.Add(inward);
                    break;
                }
            }
        }
        if(edge.Count<8){mask.Dispose();return null;}
        int representative=edge.OrderByDescending(i=>edge.Count(j=>PixelDifference(pixels,i,j)<27)).First();
        if(edge.Count(i=>PixelDifference(pixels,i,representative)<23)*4<edge.Count*3){mask.Dispose();return null;}
        byte b=pixels[representative],green=pixels[representative+1],r=pixels[representative+2];
        int strong=0,solid=0,flat=0;
        for(int i=0;i<pixels.Length;i+=4) {
            double diff=Math.Max(Math.Abs(pixels[i]-b),Math.Max(Math.Abs(pixels[i+1]-green),Math.Abs(pixels[i+2]-r)));
            if(pixels[i+3]>=192) {
                solid++;
                if(diff<24)flat++;
            }
            pixels[i+3]=(byte)Math.Round(pixels[i+3]*Clamp((diff-26)/100));
            if(pixels[i+3]>160)strong++;
        }
        if(flat<solid*.69 || strong<Math.Max(25,solid/32) || strong>solid*.52){mask.Dispose();return null;}
        var data=mask.LockBits(new D.Rectangle(0,0,size,size),D.Imaging.ImageLockMode.WriteOnly,D.Imaging.PixelFormat.Format32bppArgb);
        try {
            for(int y=0;y<size;y++)Marshal.Copy(pixels,y*size*4,IntPtr.Add(data.Scan0,y*data.Stride),size*4);
        } finally {mask.UnlockBits(data);}
        return mask;
    }
    static int PixelDifference(byte[] pixels,int a,int b) {
        return Math.Max(Math.Abs(pixels[a]-pixels[b]),Math.Max(Math.Abs(pixels[a+1]-pixels[b+1]),Math.Abs(pixels[a+2]-pixels[b+2])));
    }
    public static string[] InkPalette() {return new[]{"#050507","#242428"};}
    public static string[] WhitePalette() {return new[]{"#CFD0D2","#FCFCFC"};}
    public static string[] FrostPalette() {return new[]{"#7499B6","#F0FAFF"};}
    public static string[] MidnightPalette() {return new[]{"#141B2F","#637899"};}
    public static string[] AuroraPalette() {return new[]{"#7853A7","#86E5D4"};}
    static bool Matches(string[] palette,string[] preset) {
        return palette.SequenceEqual(preset,StringComparer.OrdinalIgnoreCase);
    }
    public static string[] SilverPalette() {return new[]{"#667482","#F0F3F6"};}
    public static string[] VioletPalette() {return new[]{"#34205D","#A475E0"};}
    public static string[] LacquerPalette() {return new[]{"#240003","#950709"};}
    static bool IsLacquer(string[] palette) {
        return palette.SequenceEqual(LacquerPalette(),StringComparer.OrdinalIgnoreCase);
    }
    public const string BordeauxDark="#4C0002";
    public const string BordeauxLight="#7B0002";
    static bool IsBordeaux(string[] palette) {
        return String.Equals(palette[0],BordeauxDark,StringComparison.OrdinalIgnoreCase) &&
            String.Equals(palette[1],BordeauxLight,StringComparison.OrdinalIgnoreCase);
    }
    public static readonly int[] Sizes={16,20,24,32,40,48,64,96,128,256};
    static double Clamp(double value) {return Math.Max(0,Math.Min(1,value));}
    static double Bell(double x) {return Math.Exp(-x*x);}
    static int Byte(double value) {return (int)Math.Round(Clamp(value)*255);}
    static double Linear(byte value) {return Math.Pow(value/255.0,2.2);}
    static int Display(double value) {return DisplayTable[(int)(Clamp(value)*16384+.5)];}
    static double Mix(double a,double b,double t) {return a+(b-a)*t;}
    static bool HasSilhouette(D.Image art) {
        var bitmap=art as D.Bitmap;
        if(bitmap==null)return false;
        int transparent=0;
        for(int i=0;i<16;i++) {
            int x=i*(bitmap.Width-1)/15, y=i*(bitmap.Height-1)/15;
            if(bitmap.GetPixel(x,0).A<48)transparent++;
            if(bitmap.GetPixel(x,bitmap.Height-1).A<48)transparent++;
            if(bitmap.GetPixel(0,y).A<48)transparent++;
            if(bitmap.GetPixel(bitmap.Width-1,y).A<48)transparent++;
        }
        return transparent>=10;
    }

    struct GlassSample {
        public float Coverage,Gradient,Diffuse,Absorption,Reflection,Shadow;
    }
    static readonly System.Collections.Concurrent.ConcurrentDictionary<int,Lazy<GlassSample[]>> GlassMaps=
        new System.Collections.Concurrent.ConcurrentDictionary<int,Lazy<GlassSample[]>>();
    static readonly byte[] DisplayTable=Enumerable.Range(0,16385)
        .Select(i=>(byte)Byte(Math.Pow(i/16384d,1/2.2))).ToArray();

    static GlassSample[] BuildGlassMap(int size) {
        var map=new GlassSample[size*size];
        var coordinates=new double[size];var powers=new double[size];var normals=new double[size];
        for(int i=0;i<size;i++) {
            double u=(i+.5-size*.5)/(size*.466);
            coordinates[i]=u;powers[i]=Math.Pow(Math.Abs(u),4.65);
            normals[i]=Math.Sign(u)*Math.Pow(Math.Abs(u),3.65);
        }
        for(int y=0;y<size;y++) for(int x=0;x<size;x++) {
            double distance=Math.Pow(powers[x]+powers[y],1/4.65);
            if(distance>=1+.5/(size*.466))continue;
            double u=coordinates[x],v=coordinates[y];
            double nx=normals[x],ny=normals[y];
            double normalLength=Math.Sqrt(nx*nx+ny*ny)+.00001;
            double depth=1-distance;
            double facing=Clamp((-.48*nx-.82*ny)/normalLength);
            double back=Clamp((.42*nx+.73*ny)/normalLength);
            double bend=.13*Bell((depth-.058)/.12)/normalLength;
            double px=u-nx*bend,py=v-ny*bend;
            map[y*size+x]=new GlassSample {
                Coverage=(float)Clamp((1-distance)*size*.466+.5),
                Gradient=(float)Clamp(.5+.31*px+.25*py),
                Diffuse=(float)(Bell((px+.30)/1.08)*Bell((py+.58)/.85)),
                Absorption=(float)(1-.13*Clamp((v+.18)/1.18)),
                Reflection=(float)(facing*facing*(.57*Bell((depth-.025)/.018)+.30*Bell((depth-.089)/.047))),
                Shadow=(float)(back*back*Bell((depth-.11)/.069))
            };
        }
        return map;
    }
    public static int BackgroundTransparency(string[] palette,int? requested) {
        if(requested.HasValue)return Math.Max(0,Math.Min(100,requested.Value));
        if(Matches(palette,InkPalette()))return 34;
        if(Matches(palette,WhitePalette()))return 44;
        if(Matches(palette,FrostPalette()))return 79;
        if(Matches(palette,MidnightPalette()))return 43;
        if(Matches(palette,AuroraPalette()))return 57;
        return IsBordeaux(palette) ? 64 : IsClear(palette) ? 76 : IsLacquer(palette) ? 68 : 34;
    }
    static D.Bitmap Glass(string[] palette,int size,int transparency) {
        var bitmap=new D.Bitmap(size,size,D.Imaging.PixelFormat.Format32bppArgb);
        var rect=new D.Rectangle(0,0,size,size);
        var data=bitmap.LockBits(rect,D.Imaging.ImageLockMode.WriteOnly,D.Imaging.PixelFormat.Format32bppArgb);
        var row=new int[size];
        bool bordeaux=IsBordeaux(palette);
        bool lacquer=IsLacquer(palette);
        bool ink=Matches(palette,InkPalette());
        bool frost=Matches(palette,FrostPalette());
        bool midnight=Matches(palette,MidnightPalette());
        bool aurora=Matches(palette,AuroraPalette());
        double background=(100-transparency)/100d;
        var geometry=GlassMaps.GetOrAdd(size,n=>new Lazy<GlassSample[]>(()=>BuildGlassMap(n))).Value;
        var first=D.ColorTranslator.FromHtml(palette[0]);var second=D.ColorTranslator.FromHtml(palette[1]);
        double r1=Linear(first.R),g1=Linear(first.G),b1=Linear(first.B);
        double r2=Linear(second.R),g2=Linear(second.G),b2=Linear(second.B);
        try {
            for(int y=0;y<size;y++) {
                int start=y*size;
                for(int x=0;x<size;x++) {
                    var sample=geometry[start+x];
                    if(sample.Coverage==0){row[x]=0;continue;}
                    double gradient=sample.Gradient,diffuse=sample.Diffuse,absorption=sample.Absorption;
                    double reflection=sample.Reflection;
                    double shaded=absorption*(1-.27*sample.Shadow);
                    if(aurora)gradient=Clamp(gradient+.17*(gradient-.5)+.12*(.45-diffuse));
                    double glow=(bordeaux ? .025 : ink ? .006 : midnight ? .047 : frost ? .24 : .16)*diffuse;
                    double whiten=lacquer ? .30*reflection : glow+(bordeaux ? .27 : ink ? .28 : frost ? .81 : .52)*reflection;
                    double opacity=background*(.89+.10*diffuse)+(1-background)*background*(frost ? .90 : .43)*reflection;
                    int a=Byte(sample.Coverage*opacity);
                    int r=Display(Mix(Mix(r1,r2,gradient)*shaded,1,whiten));
                    int g=Display(Mix(Mix(g1,g2,gradient)*shaded,lacquer ? .028 : bordeaux ? .13 : 1,whiten));
                    int b=Display(Mix(Mix(b1,b2,gradient)*shaded,lacquer ? .024 : bordeaux ? .10 : 1,whiten));
                    row[x]=(a<<24)|(r<<16)|(g<<8)|b;
                }
                Marshal.Copy(row,0,IntPtr.Add(data.Scan0,y*data.Stride),size);
            }
        } finally {bitmap.UnlockBits(data);}
        return bitmap;
    }

    static D.Color Blend(D.Color from,D.Color to,double amount) {
        return D.Color.FromArgb(
            (int)Math.Round(Mix(from.R,to.R,amount)),
            (int)Math.Round(Mix(from.G,to.G,amount)),
            (int)Math.Round(Mix(from.B,to.B,amount)));
    }
    static D.Imaging.ImageAttributes ArtworkTint(string[] palette,bool bordeaux) {
        var attributes=new D.Imaging.ImageAttributes();
        if(bordeaux) {
            attributes.SetColorMatrix(new D.Imaging.ColorMatrix {
                Matrix00=.16f,Matrix01=.044f,Matrix02=.038f,
                Matrix10=.31f,Matrix11=.086f,Matrix12=.074f,
                Matrix20=.06f,Matrix21=.018f,Matrix22=.015f,
                Matrix40=.42f,Matrix41=.17f,Matrix42=.15f
            });
            return attributes;
        }
        var clear=IsClear(palette);
        var shadow=clear ? D.Color.FromArgb(40,40,48) : D.ColorTranslator.FromHtml(palette[0]);
        var light=clear ? D.Color.FromArgb(255,251,242) : D.ColorTranslator.FromHtml(palette[1]);
        if(Matches(palette,InkPalette())) {
            shadow=D.Color.FromArgb(110,110,113);
            light=D.Color.FromArgb(242,242,245);
        } else if(Matches(palette,WhitePalette())) {
            shadow=D.Color.FromArgb(10,10,12);
            light=D.Color.FromArgb(60,60,63);
        } else if(Matches(palette,FrostPalette())) {
            shadow=D.Color.FromArgb(72,108,139);
            light=D.Color.FromArgb(232,249,255);
        } else if(Matches(palette,MidnightPalette())) {
            shadow=D.Color.FromArgb(100,116,154);
            light=D.Color.FromArgb(230,234,255);
        } else if(Matches(palette,AuroraPalette())) {
            shadow=D.Color.FromArgb(106,62,160);
            light=D.Color.FromArgb(208,255,238);
        }
        if(.2126*shadow.R+.7152*shadow.G+.0722*shadow.B>.2126*light.R+.7152*light.G+.0722*light.B) {
            var darker=light;light=shadow;shadow=darker;
        }
        if(!clear) {
            shadow=Blend(shadow,D.Color.White,.12);
            light=Blend(light,D.Color.White,.24);
        }
        // The original luminance preserves detail while the foreground takes its color from the gradient.
        float r=(light.R-shadow.R)/255f,g=(light.G-shadow.G)/255f,b=(light.B-shadow.B)/255f;
        attributes.SetColorMatrix(new D.Imaging.ColorMatrix {
            Matrix00=.2126f*r,Matrix01=.2126f*g,Matrix02=.2126f*b,
            Matrix10=.7152f*r,Matrix11=.7152f*g,Matrix12=.7152f*b,
            Matrix20=.0722f*r,Matrix21=.0722f*g,Matrix22=.0722f*b,
            Matrix40=shadow.R/255f,Matrix41=shadow.G/255f,Matrix42=shadow.B/255f
        });
        return attributes;
    }

    public sealed class TileRenderer : IDisposable {
        readonly string[] palette;
        readonly int size,backgroundTransparency;
        readonly bool bordeaux;
        D.Bitmap substrate;
        public TileRenderer(string[] gradient,int resolution,int? transparency=null) {
            palette=(string[])gradient.Clone();
            size=resolution;
            backgroundTransparency=BackgroundTransparency(palette,transparency);
            bordeaux=IsBordeaux(palette);
        }
        public D.Bitmap Render(D.Image artwork,bool web,string label=null) {
            if(substrate==null)substrate=Glass(palette,size,backgroundTransparency);
            using(var normalized=NormalizeArtwork(artwork))
                return PaintTile(palette,normalized,web,size,bordeaux,substrate,label);
        }
        public void Dispose() {
            if(substrate!=null)substrate.Dispose();
        }
    }
    public static D.Bitmap Tile(string[] palette,D.Image art,bool web,int resolution=192,int? transparency=null) {
        using(var renderer=new TileRenderer(palette,resolution,transparency))return renderer.Render(art,web);
    }

    // Shade the glyph as red lacquer while retaining the original coverage mask.
    static D.Bitmap LacquerGlyph(D.Image artwork) {
        using(var image=new D.Bitmap(artwork.Width,artwork.Height,D.Imaging.PixelFormat.Format32bppArgb)) {
            using(var g=D.Graphics.FromImage(image))g.DrawImageUnscaled(artwork,0,0);
            int w=image.Width,h=image.Height;
            var pixels=ReadPixels(image,false);
            int edge=Math.Max(1,Math.Min(w,h)/45);
            for(int y=0;y<h;y++)for(int x=0;x<w;x++) {
                int at=(y*w+x)*4;
                if(pixels[at+3]==0)continue;
                double u=(x+.5)/w,v=(y+.5)/h;
                double luma=(.2126*pixels[at+2]+.7152*pixels[at+1]+.0722*pixels[at])/255;
                double above=y<edge ? 0 : pixels[at-edge*w*4+3]/255d;
                double edgeLight=(1-above)*(.48+.52*(1-u))*Bell(v*1.15);
                double gloss=Bell((v-.09-.16*u)*14)*(.40+.38*(1-u));
                double red=66+104*luma+19*Bell((v-.14)*3)+48*edgeLight+37*gloss;
                pixels[at+2]=(byte)Math.Min(255,red);
                pixels[at+1]=(byte)(4+16*luma+21*edgeLight+10*gloss);
                pixels[at]=(byte)(6+12*luma+15*edgeLight+9*gloss);
            }
            return FromPixels(pixels,w,h);
        }
    }


    static D.Bitmap PaintTile(string[] palette,D.Image art,bool web,int resolution,bool bordeaux,D.Bitmap substrate,string label) {
        var result=new D.Bitmap(resolution,resolution,D.Imaging.PixelFormat.Format32bppArgb);
        using(var g=D.Graphics.FromImage(result)) {
            g.SmoothingMode=D.Drawing2D.SmoothingMode.AntiAlias;
            g.InterpolationMode=D.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode=D.Drawing2D.PixelOffsetMode.HighQuality;
            g.DrawImageUnscaled(substrate,0,0);
            g.ScaleTransform(resolution/128f,resolution/128f);
            if(art!=null) {
                float scale=GlyphSize/Math.Max(art.Width,art.Height);
                int width=(int)Math.Round(art.Width*scale),height=(int)Math.Round(art.Height*scale);
                var bounds=new D.Rectangle((128-width)/2,(126-height)/2,width,height);
                using(var shadow=new D.Imaging.ImageAttributes()) {
                    shadow.SetColorMatrix(new D.Imaging.ColorMatrix {Matrix00=0,Matrix11=0,Matrix22=0,Matrix33=.08f});
                    for(int ox=-2;ox<=2;ox+=2)for(int oy=2;oy<=6;oy+=2) {
                        var shifted=bounds;shifted.Offset(ox,oy);
                        g.DrawImage(art,shifted,0,0,art.Width,art.Height,D.GraphicsUnit.Pixel,shadow);
                    }
                }
                if(IsLacquer(palette)) {
                    using(var lacquer=LacquerGlyph(art))g.DrawImage(lacquer,bounds);
                } else {
                    using(var tint=ArtworkTint(palette,bordeaux))
                        g.DrawImage(art,bounds,0,0,art.Width,art.Height,D.GraphicsUnit.Pixel,tint);
                }
            } else {
                D.Color glyph=bordeaux ? D.Color.FromArgb(255,244,180,174) :
                    Matches(palette,InkPalette()) ? D.Color.FromArgb(241,241,245) :
                    Matches(palette,WhitePalette()) ? D.Color.FromArgb(53,53,56) :
                    Blend(D.ColorTranslator.FromHtml(palette[1]),D.Color.White,.52);
                if(!String.IsNullOrWhiteSpace(label)) {
                    var letters=String.Concat(label.Split(new[]{' ','-','_'},StringSplitOptions.RemoveEmptyEntries)
                        .Select(word=>new System.Globalization.StringInfo(word).SubstringByTextElements(0,1)).Take(2));
                    if(letters.Length>0) {
                        using(var font=new D.FontFamily("Segoe UI"))
                        using(var outline=new D.Drawing2D.GraphicsPath())
                        using(var transform=new D.Drawing2D.Matrix())
                        using(var brush=new D.SolidBrush(glyph)) {
                            outline.AddString(letters.ToUpperInvariant(),font,(int)D.FontStyle.Bold,64,new D.PointF(0,0),
                                D.StringFormat.GenericTypographic);
                            var rect=outline.GetBounds();
                            if(rect.Width>0 && rect.Height>0) {
                                float ratio=GlyphSize*.88f/Math.Max(rect.Width,rect.Height);
                                transform.Translate(-rect.X,-rect.Y,D.Drawing2D.MatrixOrder.Append);
                                transform.Scale(ratio,ratio,D.Drawing2D.MatrixOrder.Append);
                                transform.Translate((128-rect.Width*ratio)/2,(126-rect.Height*ratio)/2,D.Drawing2D.MatrixOrder.Append);
                                outline.Transform(transform);
                                g.FillPath(brush,outline);
                            }
                        }
                        return result;
                    }
                }
                using(var pen=new D.Pen(glyph,5.5f)) {
                    pen.StartCap=pen.EndCap=D.Drawing2D.LineCap.Round;
                    if(web) {
                        g.DrawEllipse(pen,33,33,62,62);g.DrawEllipse(pen,51,33,26,62);
                        g.DrawLine(pen,34,64,94,64);
                    } else {
                        g.DrawRectangle(pen,34,42,60,44);
                        g.DrawLine(pen,36,54,92,54);g.DrawLine(pen,47,68,59,68);
                    }
                }
            }
        }
        return result;
    }
    static byte[] ReadPixels(D.Bitmap bitmap,bool bottomUp) {
        int width=bitmap.Width,height=bitmap.Height,stride=width*4;
        var buffer=new byte[stride*height];
        var data=bitmap.LockBits(new D.Rectangle(0,0,width,height),D.Imaging.ImageLockMode.ReadOnly,D.Imaging.PixelFormat.Format32bppArgb);
        try {
            for(int i=0;i<height;i++)
                Marshal.Copy(IntPtr.Add(data.Scan0,(bottomUp ? height-1-i : i)*data.Stride),buffer,i*stride,stride);
        } finally {bitmap.UnlockBits(data);}
        return buffer;
    }
    public static ImageSource View(D.Bitmap bitmap) {
        var image=BitmapSource.Create(bitmap.Width,bitmap.Height,96,96,PixelFormats.Bgra32,null,
            ReadPixels(bitmap,false),bitmap.Width*4);
        image.Freeze();
        return image;
    }
    static byte[] Frame(D.Bitmap master,int size) {
        using(var bitmap=new D.Bitmap(size,size,D.Imaging.PixelFormat.Format32bppArgb))
        using(var stream=new MemoryStream()) {
            using(var g=D.Graphics.FromImage(bitmap)) {
                g.CompositingMode=D.Drawing2D.CompositingMode.SourceCopy;
                g.InterpolationMode=D.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode=D.Drawing2D.PixelOffsetMode.HighQuality;
                using(var attrs=new D.Imaging.ImageAttributes()) {
                    attrs.SetWrapMode(D.Drawing2D.WrapMode.TileFlipXY);
                    g.DrawImage(master,new D.Rectangle(0,0,size,size),0,0,master.Width,master.Height,D.GraphicsUnit.Pixel,attrs);
                }
            }
            if(size==256){bitmap.Save(stream,D.Imaging.ImageFormat.Png);return stream.ToArray();}
            using(var output=new BinaryWriter(stream,Encoding.UTF8,true)) {
                int maskStride=((size+31)/32)*4;
                var mask=new byte[maskStride*size];
                output.Write(40);output.Write(size);output.Write(2*size);
                output.Write((ushort)1);output.Write((ushort)32);output.Write(new byte[24]);
                var pixels=ReadPixels(bitmap,true);
                output.Write(pixels);
                for(int row=0;row<size;row++)for(int x=0;x<size;x++)
                    if(pixels[(row*size+x)*4+3]==0)mask[row*maskStride+x/8]|=(byte)(128>>(x%8));
                output.Write(mask);
            }
            return stream.ToArray();
        }
    }
    public static void Save(D.Bitmap master,string file) {
        var frames=Sizes.Select(size=>Frame(master,size)).ToArray();
        string temp=file+".tmp";
        try {
            using(var output=new BinaryWriter(File.Create(temp))) {
                output.Write((ushort)0);output.Write((ushort)1);output.Write((ushort)Sizes.Length);
                int offset=6+16*Sizes.Length;
                for(int i=0;i<Sizes.Length;i++) {
                    output.Write((byte)(Sizes[i]%256));output.Write((byte)(Sizes[i]%256));
                    output.Write((ushort)0);output.Write((ushort)1);output.Write((ushort)32);
                    output.Write(frames[i].Length);output.Write(offset);
                    offset+=frames[i].Length;
                }
                foreach(var frame in frames)output.Write(frame);
            }
            if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
        } finally {if(File.Exists(temp))File.Delete(temp);}
    }
}
