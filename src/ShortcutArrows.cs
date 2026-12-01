using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

internal static class ShortcutArrows {
    const string ShellIcons=@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons";
    const string Arrow="29";
    static string IconPath {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32","DesktopStudio-ClearOverlay.ico");}}
    static string IconValue {get{return IconPath+",0";}}
    static string LegacyValue {get{return Path.Combine(Path.GetDirectoryName(IconPath),"DesktopStudio-BlankShortcut.ico")+",0";}}
    static RegistryKey OpenMachine() {
        return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);
    }
    static bool Matches(object value) {return String.Equals(value as string,IconValue,StringComparison.OrdinalIgnoreCase);}
    static bool IsOwned(object value) {return Matches(value) || String.Equals(value as string,LegacyValue,StringComparison.OrdinalIgnoreCase);}
    internal static bool IsHidden() {
        using(var machine=OpenMachine())
        using(var key=machine.OpenSubKey(ShellIcons))
            return key!=null && IsOwned(key.GetValue(Arrow));
    }
    static bool Elevated() {
        using(var identity=WindowsIdentity.GetCurrent())
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
    internal static int Request(bool hide) {
        try {
            using(var helper=Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,
                "--shortcut-arrows "+(hide ? "hide" : "show")){UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory})) {
                if(helper==null)return 2;
                helper.WaitForExit();
                return helper.ExitCode;
            }
        } catch(System.ComponentModel.Win32Exception ex) {return ex.NativeErrorCode==1223 ? 3 : 2;}
    }
    internal static int Apply(bool hide) {
        if(!Elevated())return 2;
        try {
            using(var machine=OpenMachine())
            using(var key=machine.OpenSubKey(ShellIcons,true) ?? (hide ? machine.CreateSubKey(ShellIcons) : null)) {
                if(key==null)return 0;
                var current=key.GetValue(Arrow);
                if(current!=null && !IsOwned(current))return 4;
                if(hide) {
                    var blank=MakeBlank();
                    string file=IconPath;
                    if(!File.Exists(file)) {
                        using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                            output.Write(blank,0,blank.Length);
                    }
                    if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0 ||
                        !File.ReadAllBytes(file).SequenceEqual(blank))return 2;
                    key.SetValue(Arrow,IconValue,RegistryValueKind.String);
                } else if(current!=null)key.DeleteValue(Arrow,false);
            }
            return IsHidden()==hide ? 0 : 2;
        } catch(IOException){return 2;}
        catch(UnauthorizedAccessException){return 2;}
        catch(System.Security.SecurityException){return 2;}
    }
    [DllImport("shell32.dll")] static extern void SHChangeNotify(int evt,uint flags,IntPtr item,IntPtr unused);
    internal static void Refresh() {SHChangeNotify(0x08000000,0,IntPtr.Zero,IntPtr.Zero);}
    internal static byte[] MakeBlank() {
        int[] sizes={16,24,32,48,64,96,128,256};
        using(var stream=new MemoryStream())
        using(var data=new BinaryWriter(stream)) {
            data.Write((ushort)0);data.Write((ushort)1);data.Write((ushort)sizes.Length);
            int cursor=6+16*sizes.Length;
            foreach(int size in sizes) {
                int bitmapSize=40+size*size*4+((size+31)/32)*4*size;
                data.Write((byte)(size%256));data.Write((byte)(size%256));
                data.Write((byte)0);data.Write((byte)0);data.Write((ushort)1);data.Write((ushort)32);
                data.Write(bitmapSize);data.Write(cursor);cursor+=bitmapSize;
            }
            foreach(int size in sizes) {
                int bytes=((size+31)/32)*4*size;
                data.Write(40);data.Write(size);data.Write(size*2);data.Write((ushort)1);data.Write((ushort)32);
                data.Write(0);data.Write(size*size*4);data.Write(0);data.Write(0);data.Write(0);data.Write(0);
                var pixels=new byte[size*size*4];
                // A nonzero alpha channel prevents the image list from treating the bitmap as opaque.
                for(int i=3;i<pixels.Length;i+=4)pixels[i]=1;
                data.Write(pixels);
                data.Write(Enumerable.Repeat((byte)255,bytes).ToArray());
            }
            return stream.ToArray();
        }
    }
}
