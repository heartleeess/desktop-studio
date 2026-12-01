using System;
using System.Runtime.InteropServices;
using D = System.Drawing;

internal static class ShellIconArtwork {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct FileInfo {
        public IntPtr Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)] public string Kind;
    }

    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SHGetFileInfo(string path,uint attributes,out FileInfo info,uint size,uint flags);
    [DllImport("shell32.dll",EntryPoint="SHGetFileInfoW")] static extern IntPtr GetPidlInfo(IntPtr pidl,uint attributes,out FileInfo info,uint size,uint flags);
    [DllImport("shell32.dll")] static extern int SHGetImageList(int size,ref Guid iid,out IntPtr list);
    [DllImport("comctl32.dll")] static extern IntPtr ImageList_GetIcon(IntPtr list,int index,uint flags);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern int SHParseDisplayName(string name,IntPtr bind,out IntPtr pidl,uint input,out uint attributes);
    [DllImport("shell32.dll")] static extern void SHChangeNotify(int change,uint flags,IntPtr item,IntPtr second);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    const uint IconFlag=0x100,IndexFlag=0x4000,PidlFlag=8;
    static readonly uint InfoSize=(uint)Marshal.SizeOf(typeof(FileInfo));

    static D.Bitmap TakeIcon(IntPtr handle) {
        if(handle==IntPtr.Zero)return null;
        try {using(var icon=D.Icon.FromHandle(handle))return icon.ToBitmap();}
        finally {DestroyIcon(handle);}
    }

    static D.Bitmap FromImageList(int index,int size) {
        Guid iid=new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
        IntPtr list;
        if(SHGetImageList(size,ref iid,out list)!=0 || list==IntPtr.Zero)return null;
        try {return TakeIcon(ImageList_GetIcon(list,index,1));}
        finally {Marshal.Release(list);}
    }

    public static D.Bitmap ReadFile(string path) {
        if(String.IsNullOrEmpty(path) || !System.IO.File.Exists(path))return null;
        FileInfo info;
        if(SHGetFileInfo(path,0,out info,InfoSize,IndexFlag)!=IntPtr.Zero) {
            var jumbo=FromImageList(info.Index,4);
            if(jumbo!=null)return jumbo;
        }
        return SHGetFileInfo(path,0,out info,InfoSize,IconFlag)!=IntPtr.Zero ? TakeIcon(info.Icon) : null;
    }

    public static D.Bitmap ReadFileType(string path) {
        const uint normal=128,useAttributes=16;
        string file="file"+System.IO.Path.GetExtension(path);
        FileInfo info;
        if(SHGetFileInfo(file,normal,out info,InfoSize,IndexFlag|useAttributes)==IntPtr.Zero)return null;
        return FromImageList(info.Index,4);
    }

    public static D.Bitmap ReadDirectory(string path) {
        const uint directory=16,useAttributes=16;
        FileInfo info;
        if(SHGetFileInfo(path,directory,out info,InfoSize,IndexFlag|useAttributes)==IntPtr.Zero)return null;
        return FromImageList(info.Index,4) ??
            (SHGetFileInfo(path,directory,out info,InfoSize,IconFlag|useAttributes)!=IntPtr.Zero ? TakeIcon(info.Icon) : null);
    }

    [DllImport("shell32.dll")] static extern int SHGetSpecialFolderLocation(IntPtr owner,int folder,out IntPtr pidl);

    public static D.Bitmap ReadNamespace(string path,int imageList=4) {
        IntPtr pidl;
        uint attributes;
        if(SHParseDisplayName(path,IntPtr.Zero,out pidl,0,out attributes)!=0 || pidl==IntPtr.Zero)return null;
        try {
            FileInfo info;
            if(GetPidlInfo(pidl,0,out info,InfoSize,IndexFlag|PidlFlag)!=IntPtr.Zero) {
                var icon=FromImageList(info.Index,imageList);
                if(icon!=null)return icon;
            }
            return GetPidlInfo(pidl,0,out info,InfoSize,IconFlag|PidlFlag)!=IntPtr.Zero ? TakeIcon(info.Icon) : null;
        } finally {Marshal.FreeCoTaskMem(pidl);}
    }

    public static void RefreshDesktop(bool systemIcons) {
        if(systemIcons)RefreshSystemIcons();
        const uint flush=0x1000;
        SHChangeNotify(0x08000000,flush,IntPtr.Zero,IntPtr.Zero);
        IntPtr desktop;
        if(SHGetSpecialFolderLocation(IntPtr.Zero,0,out desktop)==0 && desktop!=IntPtr.Zero) {
            try {SHChangeNotify(0x00001000,flush,desktop,IntPtr.Zero);}
            finally {Marshal.FreeCoTaskMem(desktop);}
        }
    }

    static void RefreshSystemIcons() {
        foreach(var entry in SystemDesktopIcon.All) {
            IntPtr pidl;
            uint attributes;
            if(SHParseDisplayName(entry.Path,IntPtr.Zero,out pidl,0,out attributes)!=0 || pidl==IntPtr.Zero)continue;
            try {SHChangeNotify(0x00002000,0,pidl,IntPtr.Zero);}
            finally {Marshal.FreeCoTaskMem(pidl);}
        }
    }
}
