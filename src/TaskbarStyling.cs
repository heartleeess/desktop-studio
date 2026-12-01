using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

// The previous settings file only supplies the flag for the optional reset.
public sealed class TaskbarAppearance {
    public bool Enabled {get;set;}
}

internal static class LegacyTaskbar {
    const string StopName=@"Local\DesktopStudio.RoundedTB.Stop";
    static readonly string Plugins=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"TaskbarPlugins");
    static readonly string TaskbarX=Path.Combine(Plugins,"TaskbarX","TaskbarX.exe");
    static readonly string Rounded=Path.Combine(Plugins,"RoundedTB","RoundedTB.Plugin.exe");
    static readonly string Recovery=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DesktopStudio","taskbar-workarea.state");

    [StructLayout(LayoutKind.Sequential)]
    struct AppBarData {
        public int Size;
        public IntPtr Window;
        public uint Callback,Edge;
        public int Left,Top,Right,Bottom;
        public IntPtr State;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls,string title);
    [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint message,ref AppBarData data);

    internal static void Restore() {
        StopRounded();
        StopTaskbarX();
        RestoreWorkArea();
    }
    static bool Owned(Process process,string path) {
        try {return String.Equals(process.MainModule.FileName,path,StringComparison.OrdinalIgnoreCase);}
        catch(InvalidOperationException){return false;}
        catch(System.ComponentModel.Win32Exception){return false;}
    }
    static void StopRounded() {
        var processes=Process.GetProcessesByName("RoundedTB.Plugin");
        try {
            var owned=processes.Where(process=>Owned(process,Rounded)).ToArray();
            if(owned.Length==0)return;
            if(owned.Length!=processes.Length)
                throw new InvalidOperationException("Открыта другая копия прежнего плагина RoundedTB.");
            try {using(var stop=EventWaitHandle.OpenExisting(StopName))stop.Set();}
            catch(WaitHandleCannotBeOpenedException) {}
            foreach(var process in owned)
                if(!process.WaitForExit(3500))throw new InvalidOperationException("RoundedTB не завершил восстановление панели.");
        } finally {
            foreach(var process in processes)process.Dispose();
        }
    }
    static void StopTaskbarX() {
        var processes=Process.GetProcessesByName("TaskbarX");
        try {
            var owned=processes.Where(process=>Owned(process,TaskbarX)).ToArray();
            if(owned.Length==0)return;
            if(owned.Length!=processes.Length)
                throw new InvalidOperationException("Открыта другая копия TaskbarX.");
            using(var stop=Process.Start(new ProcessStartInfo(TaskbarX,"-stop"){
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(TaskbarX)
            })) {
                if(stop==null || !stop.WaitForExit(4500) || stop.ExitCode!=0)
                    throw new InvalidOperationException("TaskbarX не подтвердил восстановление панели.");
            }
        } finally {
            foreach(var process in processes)process.Dispose();
        }
    }
    static void RestoreWorkArea() {
        if(!File.Exists(Recovery))return;
        ulong state;
        // The legacy worker stored only ABS_ALWAYSONTOP and ABS_AUTOHIDE.
        if(!UInt64.TryParse(File.ReadAllText(Recovery).Trim(),out state) || state>3)
            throw new InvalidOperationException("Не удалось прочитать предыдущую настройку рабочей области.");
        var tray=FindWindow("Shell_TrayWnd",null);
        if(tray==IntPtr.Zero)throw new InvalidOperationException("Панель Windows пока недоступна.");
        var data=new AppBarData{Size=Marshal.SizeOf(typeof(AppBarData)),Window=tray};
        if((SHAppBarMessage(4,ref data).ToUInt64()&1)!=(state&1)) {
            data.State=new IntPtr((long)state);
            SHAppBarMessage(10,ref data);
        }
        if((SHAppBarMessage(4,ref data).ToUInt64()&1)!=(state&1))
            throw new InvalidOperationException("Windows не подтвердила восстановление рабочей области.");
        File.Delete(Recovery);
    }
}
