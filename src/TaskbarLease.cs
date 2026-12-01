using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

internal interface ITaskbarSurface {
    bool TryReadState(out uint state);
    void SetState(uint state);
    TaskbarWindow[] VisibleWindows();
    bool IsVisible(TaskbarWindow window);
    bool ChangeVisibility(TaskbarWindow window,bool show);
}
public struct TaskbarWindow {
    public long Handle {get;set;}
    public uint Owner {get;set;}
}
internal sealed class WindowsTaskbar : ITaskbarSurface {
    const string Primary="Shell_TrayWnd",Secondary="Shell_SecondaryTrayWnd";
    const uint GetState=4,SetAppBarState=10;
    [StructLayout(LayoutKind.Sequential)]
    struct AppBarData {
        public int Size;
        public IntPtr Window;
        public uint Callback,Edge;
        public int Left,Top,Right,Bottom;
        public IntPtr State;
    }
    delegate bool EnumWindow(IntPtr window,IntPtr unused);
    [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint message,ref AppBarData data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window,StringBuilder name,int capacity);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint owner);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindow visitor,IntPtr unused);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window,int command);

    static AppBarData Data() {
        return new AppBarData{Window=FindWindow(Primary,null),Size=Marshal.SizeOf(typeof(AppBarData))};
    }
    public bool TryReadState(out uint state) {
        var data=Data();
        state=0;
        if(data.Window==IntPtr.Zero)return false;
        state=SHAppBarMessage(GetState,ref data).ToUInt32()&3u;
        return true;
    }
    public void SetState(uint state) {
        var data=Data();
        if(data.Window==IntPtr.Zero)throw new InvalidOperationException("Панель Windows недоступна.");
        data.State=new IntPtr((int)state);
        SHAppBarMessage(SetAppBarState,ref data);
    }
    public TaskbarWindow[] VisibleWindows() {
        IntPtr tray=FindWindow(Primary,null);
        uint explorer;
        if(tray==IntPtr.Zero || GetWindowThreadProcessId(tray,out explorer)==0)return new TaskbarWindow[0];
        var name=new StringBuilder(96);
        var visible=new List<TaskbarWindow>();
        EnumWindows((handle,unused)=>{
            if(!IsWindowVisible(handle))return true;
            uint owner;
            if(GetWindowThreadProcessId(handle,out owner)==0 || owner!=explorer)return true;
            if(handle!=tray && (GetClassName(handle,name,name.Capacity)==0 || name.ToString()!=Secondary))return true;
            visible.Add(new TaskbarWindow{Handle=handle.ToInt64(),Owner=owner});
            return true;
        },IntPtr.Zero);
        return visible.ToArray();
    }
    static bool Matches(TaskbarWindow info) {
        if(info.Handle==0 || info.Owner==0)return false;
        var handle=new IntPtr(info.Handle);
        uint owner;
        if(GetWindowThreadProcessId(handle,out owner)==0 || info.Owner!=owner)return false;
        var name=new StringBuilder(96);
        if(GetClassName(handle,name,name.Capacity)==0)return false;
        string type=name.ToString();
        return type==Primary || type==Secondary;
    }
    public bool IsVisible(TaskbarWindow window) {
        return Matches(window) && IsWindowVisible(new IntPtr(window.Handle));
    }
    public bool ChangeVisibility(TaskbarWindow window,bool show) {
        // A restarted Explorer creates a different HWND. Ignore destroyed windows.
        if(!Matches(window) || IsVisible(window)==show)return true;
        return ShowWindowAsync(new IntPtr(window.Handle),show ? 8 : 0); // SW_SHOWNA or SW_HIDE
    }
}

public sealed class TaskbarRecovery {
    public uint State {get;set;}
    public TaskbarWindow[] Windows {get;set;}
}

internal sealed class TaskbarLease : IDisposable {
    readonly ITaskbarSurface surface;
    readonly string journal;
    readonly TaskbarRecovery original;
    readonly HashSet<TaskbarWindow> hidden;
    bool disposed;

    public TaskbarLease(ITaskbarSurface surface,string journal) {
        this.surface=surface;
        this.journal=journal;
        if(File.Exists(journal))throw new InvalidOperationException("Прежняя панель ещё не восстановлена.");
        uint state;
        if(!surface.TryReadState(out state))throw new InvalidOperationException("Панель Windows недоступна.");
        hidden=new HashSet<TaskbarWindow>(surface.VisibleWindows());
        original=new TaskbarRecovery{State=state,Windows=hidden.ToArray()};
        Checkpoint();
    }

    public bool Refresh() {
        uint state;
        if(!surface.TryReadState(out state))return false;
        var visible=surface.VisibleWindows();
        int count=hidden.Count;
        hidden.UnionWith(visible);
        if(hidden.Count!=count)Checkpoint();
        if((state&1)==0)surface.SetState(state|1);
        foreach(var window in visible)
            if(!surface.ChangeVisibility(window,false))
                return false;
        return surface.TryReadState(out state) && (state&1)!=0 && !visible.Any(surface.IsVisible);
    }

    void Checkpoint() {
        original.Windows=hidden.ToArray();
        string temp=journal+".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(journal));
        File.WriteAllText(temp,new JavaScriptSerializer().Serialize(original));
        if(File.Exists(journal))File.Replace(temp,journal,null);
        else File.Move(temp,journal);
    }

    public void Dispose() {
        if(disposed)return;
        disposed=true;
        Restore(surface,journal);
    }

    public static void Restore(ITaskbarSurface surface,string journal) {
        if(!File.Exists(journal))return;
        var recovery=new JavaScriptSerializer().Deserialize<TaskbarRecovery>(File.ReadAllText(journal));
        if(recovery==null || recovery.State>3 || recovery.Windows==null)
            throw new InvalidOperationException("Не удалось прочитать сохранённое состояние панели Windows.");
        bool restored=false;
        for(int attempt=0;attempt<8;attempt++) {
            uint state;
            if(surface.TryReadState(out state)) {
                if((state&1)!=(recovery.State&1))surface.SetState(recovery.State);
                else {restored=true;break;}
            }
            Thread.Sleep(60);
        }
        // Restore every known window even if Explorer has not yet applied its setting.
        foreach(var window in recovery.Windows)
            if(!surface.ChangeVisibility(window,true))restored=false;
        if(!restored)throw new InvalidOperationException("Explorer пока не подтвердил восстановление панели.");
        File.Delete(journal);
    }
}
