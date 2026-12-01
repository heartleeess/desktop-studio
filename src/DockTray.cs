using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Accessibility;

internal sealed class DockTrayItem {
    public readonly string Name;
    readonly Action open;

    public DockTrayItem(string name,Action open) {
        Name=name;
        this.open=open;
    }

    public void Open() {open();}
}

internal static class DockTray {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
    [DllImport("oleacc.dll")]
    static extern int AccessibleObjectFromWindow(IntPtr window,uint id,ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IAccessible value);

    const uint ClientObject=unchecked((uint)-4);

    static IAccessible Access(IntPtr window) {
        var iid=typeof(IAccessible).GUID;
        IAccessible accessible;
        return window!=IntPtr.Zero && AccessibleObjectFromWindow(window,ClientObject,ref iid,out accessible)==0 ?
            accessible : null;
    }

    static IEnumerable<IntPtr> Toolbars(IntPtr wrapper) {
        if(wrapper==IntPtr.Zero)yield break;
        IntPtr toolbar=IntPtr.Zero;
        while((toolbar=FindWindowEx(wrapper,toolbar,"ToolbarWindow32",null))!=IntPtr.Zero)yield return toolbar;
    }

    public static DockTrayItem[] Read() {
        var taskbar=FindWindow("Shell_TrayWnd",null);
        if(taskbar==IntPtr.Zero)return new DockTrayItem[0];
        var notify=FindWindowEx(taskbar,IntPtr.Zero,"TrayNotifyWnd",null);
        var pager=notify==IntPtr.Zero ? IntPtr.Zero : FindWindowEx(notify,IntPtr.Zero,"SysPager",null);
        var overflow=FindWindow("NotifyIconOverflowWindow",null);
        var result=new List<DockTrayItem>();
        foreach(var toolbar in Toolbars(pager).Concat(Toolbars(notify)).Concat(Toolbars(overflow)).Distinct())
            ReadToolbar(toolbar,result);
        return result.ToArray();
    }

    static void ReadToolbar(IntPtr toolbar,List<DockTrayItem> result) {
        var accessible=Access(toolbar);
        if(accessible==null)return;
        try {
            int count=accessible.accChildCount;
            for(int index=1;index<=count;index++) {
                string name=accessible.get_accName(index);
                if(String.IsNullOrWhiteSpace(name) || String.IsNullOrEmpty(accessible.get_accDefaultAction(index)))continue;
                int child=index;
                result.Add(new DockTrayItem(name,()=>Open(toolbar,child,name)));
            }
        } catch(COMException) {
            // Explorer may replace a toolbar while its notification icons are changing.
        } catch(ArgumentException) {
        } finally {Marshal.ReleaseComObject(accessible);}
    }

    static void Open(IntPtr toolbar,int index,string name) {
        var accessible=Access(toolbar);
        if(accessible==null)throw new InvalidOperationException("Значок трея недоступен.");
        try {
            int count=accessible.accChildCount;
            if(index<=count && String.Equals(accessible.get_accName(index),name,StringComparison.Ordinal)) {
                accessible.accDoDefaultAction(index);
                return;
            }
            for(int current=1;current<=count;current++) {
                if(!String.Equals(accessible.get_accName(current),name,StringComparison.Ordinal))continue;
                accessible.accDoDefaultAction(current);
                return;
            }
            throw new InvalidOperationException("Значок больше не отображается в трее.");
        } finally {Marshal.ReleaseComObject(accessible);}
    }
}