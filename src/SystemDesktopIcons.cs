using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

internal sealed class SystemDesktopIcon {
    public static readonly SystemDesktopIcon[] All={
        new SystemDesktopIcon("{645FF040-5081-101B-9F08-00AA002F954E}","Корзина",null,true),
        new SystemDesktopIcon("{20D04FE0-3AEA-1069-A2D8-08002B30309D}","Этот компьютер",@"%SystemRoot%\System32\imageres.dll,-109"),
        new SystemDesktopIcon("{59031A47-3F72-44A7-89C5-5595FE6B30EE}","Файлы пользователя",@"%SystemRoot%\System32\shell32.dll,-235"),
        new SystemDesktopIcon("{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}","Сеть",@"%SystemRoot%\System32\imageres.dll,-25"),
        new SystemDesktopIcon("{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}","Панель управления",null)
    };
    public readonly string Id,Name,Fallback;
    public readonly bool RecycleBin;
    SystemDesktopIcon(string id,string name,string fallback,bool bin=false) {
        Id=id;Name=name;Fallback=fallback;RecycleBin=bin;
    }
    public string Path {get{return "::"+Id;}}
    public static SystemDesktopIcon Find(string path) {
        return path!=null && path.StartsWith("::",StringComparison.Ordinal)
            ? Array.Find(All,item=>String.Equals(item.Path,path,StringComparison.OrdinalIgnoreCase)) : null;
    }
    public string[] Values {get{return RecycleBin ? new[]{"","empty","full"} : new[]{""};}}
}

public sealed class SystemIconValue {
    public string Name {get;set;}
    public string Data {get;set;}
    public bool Expand {get;set;}
}
internal interface ISystemIconStore {
    SystemIconValue Read(SystemDesktopIcon icon,string name);
    string Registered(SystemDesktopIcon icon,string name);
    void Write(SystemDesktopIcon icon,SystemIconValue value);
    bool BinHasItems();
    void Notify(bool systemIcons);
}
internal sealed class WindowsSystemIcons : ISystemIconStore {
    const string Explorer=@"Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\";
    [StructLayout(LayoutKind.Sequential,Pack=8)]
    struct BinInfo {public int Size;public long Bytes,Items;}
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern int SHQueryRecycleBin(string root,ref BinInfo info);
    static string Key(SystemDesktopIcon icon) {return Explorer+icon.Id+@"\DefaultIcon";}
    public SystemIconValue Read(SystemDesktopIcon icon,string name) {
        using(var key=Registry.CurrentUser.OpenSubKey(Key(icon))) {
            var raw=key==null ? null : key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
            if(raw==null)return new SystemIconValue{Name=name};
            var type=key.GetValueKind(name);
            if(type!=RegistryValueKind.ExpandString && type!=RegistryValueKind.String)
                throw new InvalidOperationException("Для этого значка уже задано нестандартное значение Windows.");
            return new SystemIconValue{Name=name,Data=(string)raw,Expand=type==RegistryValueKind.ExpandString};
        }
    }
    public string Registered(SystemDesktopIcon icon,string name) {
        using(var key=Registry.ClassesRoot.OpenSubKey(@"CLSID\"+icon.Id+@"\DefaultIcon"))
            return key==null ? null : key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }
    public void Write(SystemDesktopIcon icon,SystemIconValue value) {
        if(value.Data==null) {
            using(var key=Registry.CurrentUser.OpenSubKey(Key(icon),true))
                if(key!=null)key.DeleteValue(value.Name,false);
        } else {
            using(var key=Registry.CurrentUser.CreateSubKey(Key(icon)))
                key.SetValue(value.Name,value.Data,value.Expand ? RegistryValueKind.ExpandString : RegistryValueKind.String);
        }
    }
    public bool BinHasItems() {
        var info=new BinInfo{Size=Marshal.SizeOf(typeof(BinInfo))};
        return SHQueryRecycleBin(null,ref info)==0 && info.Items>0;
    }
    public void Notify(bool systemIcons) {
        ShellIconArtwork.RefreshDesktop(systemIcons);
        try {DesktopView.RefreshIcons();}
        catch(COMException ex) {System.Diagnostics.Trace.TraceWarning(ex.Message);}
        catch(InvalidOperationException ex) {System.Diagnostics.Trace.TraceWarning(ex.Message);}
    }
}

internal sealed class SystemIconEdits {
    readonly ISystemIconStore store;
    public SystemIconEdits(ISystemIconStore store) {this.store=store;}
    public SystemIconValue[] Capture(SystemDesktopIcon icon) {
        return icon.Values.Select(name=>store.Read(icon,name)).ToArray();
    }
    public string CurrentState(SystemDesktopIcon icon) {
        return !icon.RecycleBin ? "" : store.BinHasItems() ? "full" : "empty";
    }

    public System.Drawing.Bitmap Artwork(SystemDesktopIcon icon,string name,SystemIconValue[] original) {
        var setting=(original ?? Capture(icon)).FirstOrDefault(entry=>Same(entry.Name,name));
        var art=Extract(setting==null ? null : setting.Data) ?? Extract(store.Registered(icon,name));
        if(art!=null)return art;
        string fallback=icon.RecycleBin ? @"%SystemRoot%\System32\imageres.dll,"+(Same(name,"full") ? "-54" : "-55") : icon.Fallback;
        return Extract(fallback) ?? ShellIconArtwork.ReadNamespace(icon.Path);
    }

    static System.Drawing.Bitmap Extract(string reference) {
        if(String.IsNullOrWhiteSpace(reference))return null;
        int split=reference.LastIndexOf(','),index=0;
        if(split>=0 && Int32.TryParse(reference.Substring(split+1),out index))reference=reference.Substring(0,split);
        return DesktopData.ReadArtwork(reference,index);
    }

    public void Apply(SystemDesktopIcon icon,SystemIconValue[] values) {
        if(values==null || values.Length!=icon.Values.Length || !icon.Values.All(name=>values.Count(value=>Same(value.Name,name))==1))
            throw new InvalidDataException("Сохранённые настройки значка неполные.");
        var before=Capture(icon);
        try {
            foreach(var value in values)store.Write(icon,value);
        } catch {
            foreach(var value in before)store.Write(icon,value);
            throw;
        }
    }
    public void Notify(bool systemIcons) {store.Notify(systemIcons);}
    static bool Same(string left,string right) {return String.Equals(left,right,StringComparison.OrdinalIgnoreCase);}
}
