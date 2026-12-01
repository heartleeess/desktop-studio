using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using D = System.Drawing;

internal sealed class FolderIconBackup {
    public string IconResource {get;set;}
    public string IconFile {get;set;}
    public string IconIndex {get;set;}
    public string Logo {get;set;}
    public bool LogoCaptured {get;set;}
    public bool HadIni {get;set;}
    public int FolderFlags {get;set;}
    public int IniFlags {get;set;}
}

internal static class DesktopFolderIcon {
    const string Section=".ShellClassInfo";
    const FileAttributes FolderFlags=FileAttributes.ReadOnly|FileAttributes.System;
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern uint GetPrivateProfileString(
        string section,string key,string fallback,StringBuilder value,uint size,string path);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool WritePrivateProfileString(
        string section,string key,string value,string path);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern void SHChangeNotify(int change,uint flags,string path,IntPtr second);

    [DllImport("shlwapi.dll",CharSet=CharSet.Unicode)] static extern bool PathMakeSystemFolder(string folder);

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct FolderCustomSettings {
        public uint Size,Mask;
        public IntPtr ViewId,Template;
        public uint TemplateLength;
        public IntPtr TemplateVersion,InfoTip;
        public uint InfoTipLength;
        public IntPtr ClassId;
        public uint Flags;
        [MarshalAs(UnmanagedType.LPWStr)] public string Icon;
        public uint IconLength;
        public int IconIndex;
        [MarshalAs(UnmanagedType.LPWStr)] public string Logo;
        public uint LogoLength;
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int SHGetSetFolderCustomSettings(ref FolderCustomSettings settings,string folder,uint action);

    static void RefreshFolderArtwork(string folder,string icon,string logo) {
        const uint iconFile=0x10,thumbnail=0x20,forceWrite=2;
        var settings=new FolderCustomSettings{
            Size=(uint)Marshal.SizeOf(typeof(FolderCustomSettings)),
            Mask=logo==null ? iconFile : iconFile|thumbnail,
            Icon=icon,Logo=logo
        };
        // The native setter refreshes the thumbnail used by an open Explorer view.
        SHGetSetFolderCustomSettings(ref settings,folder,forceWrite);
    }

    static string Ini(string folder) {return Path.Combine(folder,"desktop.ini");}
    static string Read(string path,string key) {
        const string missing="\u0001";
        var value=new StringBuilder(32768);
        GetPrivateProfileString(Section,key,missing,value,(uint)value.Capacity,path);
        string text=value.ToString();
        return text==missing ? null : text;
    }

    public static bool IsPersonalFolder(string path,string desktop,bool visibleOnly) {
        if(String.IsNullOrEmpty(desktop) || !Directory.Exists(path) ||
           !String.Equals(Path.GetDirectoryName(Path.GetFullPath(path)),Path.GetFullPath(desktop),StringComparison.OrdinalIgnoreCase))return false;
        var flags=File.GetAttributes(path);
        return (flags&FileAttributes.ReparsePoint)==0 && (!visibleOnly || (flags&FileAttributes.Hidden)==0);
    }

    public static FolderIconBackup Capture(string folder) {
        string ini=Ini(folder);
        bool hasIni=File.Exists(ini);
        if(hasIni && (File.GetAttributes(ini)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("Настройки значка папки находятся по внешней ссылке.");
        return new FolderIconBackup{
            HadIni=hasIni,FolderFlags=(int)(File.GetAttributes(folder)&FolderFlags),
            IniFlags=hasIni ? (int)File.GetAttributes(ini) : 0,
            IconResource=hasIni ? Read(ini,"IconResource") : null,
            IconFile=hasIni ? Read(ini,"IconFile") : null,
            IconIndex=hasIni ? Read(ini,"IconIndex") : null,
            Logo=hasIni ? Read(ini,"Logo") : null,LogoCaptured=true
        };
    }

    public static D.Bitmap Artwork(string folder,FolderIconBackup saved) {
        var before=saved ?? Capture(folder);
        string source=before.IconResource ?? before.IconFile;
        if(!String.IsNullOrWhiteSpace(source)) {
            int index=0;
            if(before.IconResource!=null) {
                int comma=source.LastIndexOf(',');
                if(comma>=0 && Int32.TryParse(source.Substring(comma+1),out index))source=source.Substring(0,comma);
            } else Int32.TryParse(before.IconIndex,out index);
            source=Environment.ExpandEnvironmentVariables(source.Trim().Trim('"'));
            if(!Path.IsPathRooted(source))source=Path.Combine(folder,source);
            var custom=DesktopData.ReadArtwork(source,index);
            if(custom!=null)return custom;
        }
        return ShellIconArtwork.ReadDirectory(folder);
    }

    public static void Set(string folder,string icon) {
        string logo=Path.ChangeExtension(icon,".png");
        if(!File.Exists(logo))logo=null;
        Update(folder,icon+",0",icon,"0",logo,false);
        if(!PathMakeSystemFolder(folder)) {
            var flags=File.GetAttributes(folder);
            if((flags&FolderFlags)==0)File.SetAttributes(folder,flags|FileAttributes.ReadOnly);
        }
        RefreshFolderArtwork(folder,icon,logo);
        Notify(folder);
    }

    public static void Restore(string folder,FolderIconBackup backup) {
        string ini=Ini(folder);
        if(File.Exists(ini)) {
            string logo=backup.LogoCaptured ? backup.Logo : Read(ini,"Logo");
            Update(folder,backup.IconResource,backup.IconFile,backup.IconIndex,logo,!backup.HadIni);
            if(backup.HadIni && File.Exists(ini))File.SetAttributes(ini,(FileAttributes)backup.IniFlags);
        }
        var flags=File.GetAttributes(folder);
        File.SetAttributes(folder,(flags&~FolderFlags)|(FileAttributes)backup.FolderFlags);
        Notify(folder);
    }

    static void Update(string folder,string resource,string icon,string index,string logo,bool removeEmpty) {
        string ini=Ini(folder);
        bool exists=File.Exists(ini);
        var attributes=exists ? File.GetAttributes(ini) : FileAttributes.Normal;
        if((attributes&FileAttributes.ReparsePoint)!=0)
            throw new IOException("Настройки значка папки находятся по внешней ссылке.");
        string staging=Path.Combine(folder,Guid.NewGuid().ToString("N")+".ini");
        try {
            if(exists)File.Copy(ini,staging);
            else File.WriteAllText(staging,"["+Section+"]\r\n",Encoding.Unicode);
            File.SetAttributes(staging,FileAttributes.Normal);
            if(!WritePrivateProfileString(Section,"IconResource",resource,staging) ||
               !WritePrivateProfileString(Section,"IconFile",icon,staging) ||
               !WritePrivateProfileString(Section,"IconIndex",index,staging) ||
               !WritePrivateProfileString(Section,"Logo",logo,staging))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            WritePrivateProfileString(null,null,null,staging);
            bool empty=removeEmpty && (String.IsNullOrWhiteSpace(File.ReadAllText(staging)) ||
                String.Equals(File.ReadAllText(staging).Trim(),"["+Section+"]",StringComparison.OrdinalIgnoreCase));
            if(exists) {
                if((attributes&FileAttributes.ReadOnly)!=0)File.SetAttributes(ini,attributes&~FileAttributes.ReadOnly);
                try {
                    if(empty)File.Delete(ini);
                    else File.Replace(staging,ini,null);
                } finally {
                    if(File.Exists(ini))File.SetAttributes(ini,(attributes&~FileAttributes.Normal)|FileAttributes.Hidden|FileAttributes.System);
                }
            } else if(!empty) {
                File.Move(staging,ini);
                File.SetAttributes(ini,FileAttributes.Hidden|FileAttributes.System);
            }
        } finally {if(File.Exists(staging))File.Delete(staging);}
    }
    static void Notify(string folder) {
        SHChangeNotify(0x800,5,folder,IntPtr.Zero);
        SHChangeNotify(0x2000,5,folder,IntPtr.Zero);
        SHChangeNotify(0x1000,5,Path.GetDirectoryName(folder),IntPtr.Zero);
    }
}
