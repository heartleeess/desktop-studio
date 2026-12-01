using System;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using D = System.Drawing;

internal static class DesktopView {
    const uint HiddenNameFlag=0x20000;
    static readonly Guid ShellWindowsClass=new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    static readonly Guid BrowserService=new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
    static readonly Guid ShellBrowserId=new Guid("000214E2-0000-0000-C000-000000000046");
    static readonly Guid FolderView2Id=new Guid("1AF3A467-214F-4298-908E-06B03E0B39F9");

    [ComImport,Guid("6D5140C1-7436-11CE-8034-00AA006009FA"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IServiceProvider {
        [PreserveSig] int QueryService(ref Guid service,ref Guid iid,out IntPtr result);
    }
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetView(IntPtr self,out IntPtr view);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int RefreshView(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ItemCount(IntPtr self,uint flags,out int count);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetItem(IntPtr self,int index,out IntPtr item);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetItemPosition(IntPtr self,IntPtr item,out D.Point position);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetItemPositions(IntPtr self,uint count,
        [In] IntPtr[] items,[In] D.Point[] positions,uint flags);
    [DllImport("shell32.dll")] static extern int SHGetNameFromIDList(IntPtr item,uint flags,out IntPtr name);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetSize(IntPtr self,out int mode,out int size);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetSize(IntPtr self,int mode,int size);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetFlags(IntPtr self,out uint flags);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetFlags(IntPtr self,uint mask,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr window,uint msg,IntPtr a,IntPtr b,uint flags,uint timeout,out IntPtr result);
    static T Function<T>(IntPtr obj,int slot) where T:class {
        var method=Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),slot*IntPtr.Size);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(method,typeof(T));
    }
    internal static void Open(Action<IntPtr,IntPtr> action) {
        object windows=null,desktop=null;IntPtr browser=IntPtr.Zero,shellView=IntPtr.Zero,view=IntPtr.Zero;
        try {
            windows=Activator.CreateInstance(Type.GetTypeFromCLSID(ShellWindowsClass));
            dynamic collection=windows;
            object location=0,root=null;int handle;
            desktop=collection.FindWindowSW(ref location,ref root,8,out handle,1);
            if(desktop==null)throw new InvalidOperationException("Рабочий стол Проводника недоступен.");
            var service=BrowserService;var iid=ShellBrowserId;
            Marshal.ThrowExceptionForHR(((IServiceProvider)desktop).QueryService(ref service,ref iid,out browser));
            if(browser==IntPtr.Zero)throw new InvalidOperationException("Проводник не вернул окно рабочего стола.");
            Marshal.ThrowExceptionForHR(Function<GetView>(browser,15)(browser,out shellView));
            if(shellView==IntPtr.Zero)throw new InvalidOperationException("Проводник не вернул представление рабочего стола.");
            iid=FolderView2Id;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(shellView,ref iid,out view));
            action(view,shellView);
        } finally {
            if(view!=IntPtr.Zero)Marshal.Release(view);
            if(shellView!=IntPtr.Zero)Marshal.Release(shellView);
            if(browser!=IntPtr.Zero)Marshal.Release(browser);
            if(desktop!=null && Marshal.IsComObject(desktop))Marshal.ReleaseComObject(desktop);
            if(windows!=null && Marshal.IsComObject(windows))Marshal.ReleaseComObject(windows);
        }
    }
    internal static IntPtr DesktopIconsList(IntPtr shellView) {
        IntPtr window;
        return Function<GetView>(shellView,3)(shellView,out window)==0 ?
            FindWindowEx(window,IntPtr.Zero,"SysListView32",null) : IntPtr.Zero;
    }
    static bool ReadHidden(IntPtr view,IntPtr shellView) {
        uint flags;
        Marshal.ThrowExceptionForHR(Function<GetFlags>(view,25)(view,out flags));
        var list=DesktopIconsList(shellView);
        IntPtr style;
        if(list!=IntPtr.Zero && SendMessageTimeout(list,0x1037,IntPtr.Zero,IntPtr.Zero,2,250,out style)!=IntPtr.Zero)
            return (style.ToInt64()&HiddenNameFlag)!=0;
        return (flags&HiddenNameFlag)!=0;
    }
    internal static void RefreshIcons() {
        Open((view,shell)=>Marshal.ThrowExceptionForHR(Function<RefreshView>(shell,8)(shell)));
    }
    static void ForEachFile(IntPtr view,Action<string,IntPtr> item) {
        const uint allItems=2,filesystemPath=0x80058000;
        int count;
        Marshal.ThrowExceptionForHR(Function<ItemCount>(view,7)(view,allItems,out count));
        var getItem=Function<GetItem>(view,6);
        for(int i=0;i<count;i++) {
            IntPtr pidl;
            if(getItem(view,i,out pidl)!=0 || pidl==IntPtr.Zero)continue;
            try {
                IntPtr name;
                if(SHGetNameFromIDList(pidl,filesystemPath,out name)!=0 || name==IntPtr.Zero)continue;
                try {item(Marshal.PtrToStringUni(name),pidl);}
                finally {Marshal.FreeCoTaskMem(name);}
            } finally {Marshal.FreeCoTaskMem(pidl);}
        }
    }

    internal static Dictionary<string,D.Point> IconPositions(IEnumerable<string> paths) {
        var result=new Dictionary<string,D.Point>(StringComparer.OrdinalIgnoreCase);
        var wanted=new HashSet<string>(paths,StringComparer.OrdinalIgnoreCase);
        if(wanted.Count==0)return result;
        try {
            Open((view,shell)=>{
                var get=Function<GetItemPosition>(view,11);
                ForEachFile(view,(path,pidl)=>{
                    D.Point point;
                    if(wanted.Contains(path) && get(view,pidl,out point)==0)result[path]=point;
                });
            });
        } catch(COMException) {}
        catch(InvalidOperationException) {}
        return result;
    }

    internal static void PositionIcons(Dictionary<string,D.Point> positions) {
        if(positions.Count==0)return;
        try {
            for(int attempt=0;attempt<6 && positions.Count>0;attempt++) {
                Open((view,shell)=>{
                    var get=Function<GetItemPosition>(view,11);
                    var set=Function<SetItemPositions>(view,16);
                    ForEachFile(view,(path,pidl)=>{
                        D.Point point,current;
                        if(positions.TryGetValue(path,out point) &&
                           ((get(view,pidl,out current)==0 && current==point) ||
                            set(view,1,new[]{pidl},new[]{point},0x80)==0))
                            positions.Remove(path);
                    });
                });
                if(positions.Count>0)System.Threading.Thread.Sleep(60);
            }
        } catch(COMException) {}
        catch(InvalidOperationException) {}
    }

    internal static void Read(out int size,out bool hidden) {
        int pixels=48;bool names=false;
        Open((view,shell)=>{
            int mode;
            Marshal.ThrowExceptionForHR(Function<GetSize>(view,36)(view,out mode,out pixels));
            names=ReadHidden(view,shell);
        });
        size=pixels;hidden=names;
    }
    internal static void Apply(int pixels,bool hide) {
        if(pixels<16 || pixels>256)throw new ArgumentOutOfRangeException("pixels");
        Open((view,shell)=>{
            int mode,previous;
            Marshal.ThrowExceptionForHR(Function<GetSize>(view,36)(view,out mode,out previous));
            if(previous!=pixels)Marshal.ThrowExceptionForHR(Function<SetSize>(view,35)(view,mode,pixels));
            if(ReadHidden(view,shell)==hide)return;
            int status=Function<SetFlags>(view,24)(view,HiddenNameFlag,hide ? HiddenNameFlag : 0);
            if(ReadHidden(view,shell)==hide)return;
            var list=DesktopIconsList(shell);IntPtr ignored;
            if(list!=IntPtr.Zero)SendMessageTimeout(list,0x1036,new IntPtr(HiddenNameFlag),hide ? new IntPtr(HiddenNameFlag) : IntPtr.Zero,2,250,out ignored);
            if(ReadHidden(view,shell)==hide)return;
            Marshal.ThrowExceptionForHR(status);
            throw new InvalidOperationException("Эта версия Проводника не применила настройку подписей.");
        });
    }
}
