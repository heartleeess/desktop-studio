using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal sealed class RunningWindow {
    public IntPtr Handle;
    public uint ProcessId;
    public string Title;
    public string Executable;
}

internal static class TaskWindows {
    delegate bool EnumProc(IntPtr window,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback,IntPtr data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window,uint command);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window,uint flag);
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window,uint message,IntPtr wp,IntPtr lp);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint from,uint to,bool attach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window,int command);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint processId);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window,StringBuilder text,int capacity);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window,StringBuilder text,int capacity);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int GetWindowLong(IntPtr window,int index);
    [DllImport("user32.dll",EntryPoint="GetClassLongPtrW")] static extern IntPtr GetClassLongPtr(IntPtr window,int index);
    [DllImport("user32.dll",EntryPoint="GetClassLongW")] static extern uint GetClassLong(IntPtr window,int index);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr window,uint message,IntPtr param,IntPtr data,uint flags,uint timeout,out IntPtr result);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window,int attribute,out int value,int size);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access,bool inherit,uint processId);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process,int flags,StringBuilder path,ref int capacity);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern int SHDefExtractIcon(string path,int index,uint flags,out IntPtr large,IntPtr small,uint size);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    const int ToolWindow=0x80, AppWindow=0x40000, NoActivate=0x8000000;

    internal static IntPtr ForegroundRoot() {
        var active=GetForegroundWindow();
        var root=GetAncestor(active,2);
        return root==IntPtr.Zero ? active : root;
    }

    static bool IsShellClass(string name) {
        switch(name) {
            case "Progman": case "WorkerW": case "Shell_TrayWnd": case "Shell_SecondaryTrayWnd": return true;
            default: return false;
        }
    }
    internal static bool IsShellSurface(IntPtr window) {
        var name=new StringBuilder(96);
        return GetClassName(window,name,name.Capacity)>0 && IsShellClass(name.ToString());
    }
    public static List<RunningWindow> List(IntPtr studio,IntPtr bar) {
        var result=new List<RunningWindow>();
        var executables=new Dictionary<uint,string>();
        var text=new StringBuilder(512);var className=new StringBuilder(128);
        EnumWindows((window,data)=>{
            if(window==studio || window==bar || !IsWindowVisible(window))return true;
            int style=GetWindowLong(window,-20);
            if((style&AppWindow)==0 && ((style&(ToolWindow|NoActivate))!=0 || GetWindow(window,4)!=IntPtr.Zero))
                return true;
            int cloaked;
            if(DwmGetWindowAttribute(window,14,out cloaked,4)==0 && cloaked!=0)return true;
            text.Clear();
            if(GetWindowText(window,text,text.Capacity)==0)return true;
            className.Clear();GetClassName(window,className,className.Capacity);
            if(IsShellClass(className.ToString()))return true;
            uint process;
            if(GetWindowThreadProcessId(window,out process)!=0) {
                string executable;
                if(!executables.TryGetValue(process,out executable)) {
                    executable=ExecutablePath(process);
                    executables[process]=executable;
                }
                result.Add(new RunningWindow{Handle=window,ProcessId=process,Title=text.ToString(),Executable=executable});
            }
            return true;
        },IntPtr.Zero);
        return result;
    }
    public static IntPtr ActiveHandle(ICollection<IntPtr> known) {
        var active=GetForegroundWindow();
        return known.Contains(active) ? active : GetAncestor(active,3);
    }
    static bool Matches(RunningWindow item) {
        uint process;
        return IsWindow(item.Handle) && GetWindowThreadProcessId(item.Handle,out process)!=0 && process==item.ProcessId;
    }
    internal static bool Close(RunningWindow item) {
        const uint closeMessage=0x0010;
        return Matches(item) && PostMessage(item.Handle,closeMessage,IntPtr.Zero,IntPtr.Zero);
    }
    public static bool Focus(RunningWindow item) {return Matches(item) && Activate(item.Handle);}
    public static bool Toggle(RunningWindow item) {
        if(!Matches(item))return false;
        return IsActive(item.Handle) && !IsIconic(item.Handle) ? Minimize(item.Handle) : Activate(item.Handle);
    }
    static bool IsActive(IntPtr window) {
        var foreground=GetForegroundWindow();
        return foreground==window || GetAncestor(foreground,3)==window;
    }
    internal static bool Minimize(IntPtr window) {return ShowWindowAsync(window,6);}
    internal static bool Activate(IntPtr window) {
        if(IsIconic(window))ShowWindowAsync(window,9);
        return SetForegroundWindow(window);
    }
    internal static bool ActivateForLauncher(IntPtr window) {
        if(Activate(window))return true;
        IntPtr active=GetForegroundWindow();
        if(active==IntPtr.Zero)return false;
        uint process;
        uint foreground=GetWindowThreadProcessId(active,out process),current=GetCurrentThreadId();
        if(foreground==0 || foreground==current || !AttachThreadInput(current,foreground,true))return false;
        try {return SetForegroundWindow(window);}
        finally {AttachThreadInput(current,foreground,false);}
    }

    static IntPtr ClassIcon(IntPtr window,int index) {
        return IntPtr.Size==8 ? GetClassLongPtr(window,index) : new IntPtr(unchecked((int)GetClassLong(window,index)));
    }
    static BitmapSource ReadIcon(IntPtr handle) {
        if(handle==IntPtr.Zero)return null;
        try {
            var source=Imaging.CreateBitmapSourceFromHIcon(handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        } catch(ArgumentException){return null;}
        catch(System.ComponentModel.Win32Exception){return null;}
    }
    static BitmapSource GetWindowIcon(IntPtr window) {
        IntPtr handle;
        SendMessageTimeout(window,0x7f,new IntPtr(1),IntPtr.Zero,2,20,out handle);
        if(handle==IntPtr.Zero)handle=ClassIcon(window,-14);
        if(handle==IntPtr.Zero) {
            SendMessageTimeout(window,0x7f,new IntPtr(2),IntPtr.Zero,2,20,out handle);
            if(handle==IntPtr.Zero)handle=ClassIcon(window,-34);
        }
        return ReadIcon(handle);
    }
    static string ExecutablePath(uint processId) {
        var process=OpenProcess(0x1000,false,processId);
        if(process==IntPtr.Zero)return null;
        try {
            int capacity=1024;
            var path=new StringBuilder(capacity);
            return QueryFullProcessImageName(process,0,path,ref capacity) ? path.ToString() : null;
        } finally {CloseHandle(process);}
    }
    static readonly Dictionary<string,BitmapSource> ExecutableIcons=new Dictionary<string,BitmapSource>(StringComparer.OrdinalIgnoreCase);
    static BitmapSource GetExecutableIcon(uint processId) {
        string path=ExecutablePath(processId);
        if(String.IsNullOrEmpty(path) || String.Equals(System.IO.Path.GetFileName(path),"ApplicationFrameHost.exe",StringComparison.OrdinalIgnoreCase))
            return null;
        BitmapSource image;
        lock(ExecutableIcons)if(ExecutableIcons.TryGetValue(path,out image))return image;
        IntPtr handle;
        int result=SHDefExtractIcon(path,0,0,out handle,IntPtr.Zero,256);
        try {image=result==0 ? ReadIcon(handle) : null;}
        finally {if(handle!=IntPtr.Zero)DestroyIcon(handle);}
        if(image==null || image.PixelWidth<128) {
            using(var icon=ShellIconArtwork.ReadFile(path))
            using(var crop=icon==null ? null : IconArt.CropForeground(icon)) {
                if(crop!=null && (image==null || crop.Width>image.PixelWidth))
                    image=(BitmapSource)IconArt.View(crop);
            }
        }
        lock(ExecutableIcons) {
            if(ExecutableIcons.Count>=64)ExecutableIcons.Clear();
            ExecutableIcons[path]=image;
        }
        return image;
    }
    public static BitmapSource Icon(RunningWindow window) {
        var windowIcon=GetWindowIcon(window.Handle);
        if(windowIcon!=null && windowIcon.PixelWidth>=128)return windowIcon;
        var resource=GetExecutableIcon(window.ProcessId);
        if(resource!=null && (windowIcon==null || resource.PixelWidth>windowIcon.PixelWidth))return resource;
        return windowIcon ?? ReadIcon(System.Drawing.SystemIcons.Application.Handle);
    }
}
