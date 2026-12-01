using System;
using System.Runtime.InteropServices;

internal interface IDockAudio : IDisposable {
    double Level {get;set;}
    bool Muted {get;set;}
}

internal sealed class DockAudio : IDockAudio {
    static readonly Guid EnumeratorClass=new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");

    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceEnumerator {
        void EnumAudioEndpoints(int flow,int state,out IntPtr collection);
        void GetDefaultAudioEndpoint(int flow,int role,out IDevice device);
    }
    [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice {
        void Activate(ref Guid iid,uint context,IntPtr parameters,[MarshalAs(UnmanagedType.IUnknown)] out object value);
    }
    [ComImport,Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEndpointVolume {
        void RegisterControlChangeNotify(IntPtr callback);
        void UnregisterControlChangeNotify(IntPtr callback);
        void GetChannelCount(out uint channels);
        void SetMasterVolumeLevel(float decibels,IntPtr context);
        void SetMasterVolumeLevelScalar(float level,IntPtr context);
        void GetMasterVolumeLevel(out float decibels);
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel(uint channel,float decibels,IntPtr context);
        void SetChannelVolumeLevelScalar(uint channel,float level,IntPtr context);
        void GetChannelVolumeLevel(uint channel,out float decibels);
        void GetChannelVolumeLevelScalar(uint channel,out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool muted,IntPtr context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }

    IEndpointVolume endpoint;

    public DockAudio() {
        const int render=0,multimedia=1;
        const uint inProcess=1;
        var enumerator=(IDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(EnumeratorClass));
        IDevice device=null;
        try {
            enumerator.GetDefaultAudioEndpoint(render,multimedia,out device);
            var iid=typeof(IEndpointVolume).GUID;
            object volume;
            device.Activate(ref iid,inProcess,IntPtr.Zero,out volume);
            endpoint=(IEndpointVolume)volume;
        } finally {
            if(device!=null)Marshal.ReleaseComObject(device);
            Marshal.ReleaseComObject(enumerator);
        }
    }

    public double Level {
        get {float value;endpoint.GetMasterVolumeLevelScalar(out value);return value;}
        set {endpoint.SetMasterVolumeLevelScalar((float)Math.Max(0,Math.Min(1,value)),IntPtr.Zero);}
    }
    public bool Muted {
        get {bool value;endpoint.GetMute(out value);return value;}
        set {endpoint.SetMute(value,IntPtr.Zero);}
    }

    public void Dispose() {
        if(endpoint==null)return;
        Marshal.ReleaseComObject(endpoint);
        endpoint=null;
    }
}