using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

internal enum DockKeyAction { Pass, Consume, Apps, Search, ReplayChord }

internal sealed class DockKeyGesture {
    public const uint LeftWindows=0x5b,RightWindows=0x5c,SearchKey=0x53;
    uint heldWindows,pendingWin,unforwardedWin;
    bool search,searchHeld;

    internal DockKeyAction Handle(uint key,bool up,bool enabled,bool modifiers,out uint replayWin) {
        replayWin=0;
        if(key==SearchKey && searchHeld) {
            if(up)searchHeld=false;
            return DockKeyAction.Consume;
        }
        if(key==LeftWindows || key==RightWindows) {
            uint bit=key==LeftWindows ? 1u : 2u;
            bool first=heldWindows==0;
            heldWindows=up ? heldWindows&~bit : heldWindows|bit;
            if(key==unforwardedWin) {
                if(up)unforwardedWin=0;
                return DockKeyAction.Consume;
            }
            if(up) {
                if(key!=pendingWin)return DockKeyAction.Pass;
                pendingWin=0;
                return !enabled ? DockKeyAction.Consume : search ? DockKeyAction.Search : DockKeyAction.Apps;
            }
            if(key==pendingWin)return DockKeyAction.Consume;
            if(first && enabled && !modifiers) {
                pendingWin=key;
                search=false;
                return DockKeyAction.Consume;
            }
        }
        if(pendingWin==0 || up)return DockKeyAction.Pass;
        if(key==SearchKey && enabled && !modifiers) {
            search=searchHeld=true;
            return DockKeyAction.Consume;
        }
        replayWin=pendingWin;
        pendingWin=0;
        return DockKeyAction.ReplayChord;
    }

    internal void ReplayFailed(uint key) {unforwardedWin=key;}

    internal static void Verify() {
        var route=new DockKeyGesture();
        uint replay;
        if(route.Handle(LeftWindows,false,true,false,out replay)!=DockKeyAction.Consume ||
           route.Handle(LeftWindows,false,true,false,out replay)!=DockKeyAction.Consume ||
           route.Handle(LeftWindows,true,true,false,out replay)!=DockKeyAction.Apps ||
           route.Handle(RightWindows,false,true,false,out replay)!=DockKeyAction.Consume ||
           route.Handle(SearchKey,false,true,false,out replay)!=DockKeyAction.Consume ||
           route.Handle(RightWindows,true,true,false,out replay)!=DockKeyAction.Search ||
           route.Handle(SearchKey,true,true,false,out replay)!=DockKeyAction.Consume ||
           route.Handle(LeftWindows,false,true,false,out replay)!=DockKeyAction.Consume ||
           route.Handle(0x52,false,true,false,out replay)!=DockKeyAction.ReplayChord || replay!=LeftWindows ||
           route.Handle(0x52,true,true,false,out replay)!=DockKeyAction.Pass ||
           route.Handle(LeftWindows,true,true,false,out replay)!=DockKeyAction.Pass ||
           route.Handle(RightWindows,false,true,false,out replay)!=DockKeyAction.Consume ||
           route.Handle(RightWindows,true,false,false,out replay)!=DockKeyAction.Consume ||
           route.Handle(LeftWindows,false,false,false,out replay)!=DockKeyAction.Pass ||
           route.Handle(LeftWindows,true,false,false,out replay)!=DockKeyAction.Pass ||
           route.Handle(RightWindows,false,true,true,out replay)!=DockKeyAction.Pass ||
           route.Handle(RightWindows,true,true,false,out replay)!=DockKeyAction.Pass)
            throw new InvalidOperationException("The dock lost a Win tap, search gesture or native chord.");
        if(route.Handle(LeftWindows,false,true,false,out replay)!=DockKeyAction.Consume ||
           route.Handle(RightWindows,false,true,false,out replay)!=DockKeyAction.ReplayChord || replay!=LeftWindows ||
           route.Handle(RightWindows,true,true,false,out replay)!=DockKeyAction.Pass ||
           route.Handle(LeftWindows,true,true,false,out replay)!=DockKeyAction.Pass ||
           route.Handle(LeftWindows,false,true,false,out replay)!=DockKeyAction.Consume ||
           route.Handle(0x52,false,true,false,out replay)!=DockKeyAction.ReplayChord)
            throw new InvalidOperationException("The dock lost a modifier while replaying a chord.");
        route.ReplayFailed(replay);
        if(route.Handle(LeftWindows,true,true,false,out replay)!=DockKeyAction.Consume)
            throw new InvalidOperationException("The dock forwarded an unmatched Win release after replay failed.");
    }
}

internal sealed class DockKeys : IDisposable {
    delegate IntPtr Hook(int code,IntPtr message,IntPtr payload);
    [StructLayout(LayoutKind.Sequential)] struct KeyEvent {
        public uint Key,Scan,Flags,Time;
        public UIntPtr Extra;
    }
    [StructLayout(LayoutKind.Sequential)] struct KeyInput {
        public ushort Key,Scan;
        public uint Flags,Time;
        public UIntPtr Extra;
    }
    [StructLayout(LayoutKind.Sequential)] struct MouseInput {
        public int X,Y;
        public uint Data,Flags,Time;
        public UIntPtr Extra;
    }
    [StructLayout(LayoutKind.Explicit)] struct InputData {
        [FieldOffset(0)] public KeyInput Key;
        [FieldOffset(0)] public MouseInput Mouse;
    }
    [StructLayout(LayoutKind.Sequential)] struct Input {
        public uint Type;
        public InputData Data;
    }
    [DllImport("user32.dll",SetLastError=true)] static extern IntPtr SetWindowsHookEx(int type,Hook callback,IntPtr module,uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr handle);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr handle,int code,IntPtr message,IntPtr payload);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern uint SendInput(uint count,Input[] input,int size);

    internal static readonly UIntPtr ReplayMarker=new UIntPtr(0x4453544b);
    readonly Dispatcher dispatcher;
    readonly Action<bool> open;
    readonly DockKeyGesture gesture=new DockKeyGesture();
    readonly Hook callback;
    Dispatcher hookDispatcher;
    IntPtr handle;
    public volatile bool Enabled;

    public DockKeys(Dispatcher dispatcher,Action<bool> open) {
        this.dispatcher=dispatcher;
        this.open=open;
        callback=Receive;
        // The global hook must keep processing input while the dock UI is busy.
        var worker=new Thread(RunHook){IsBackground=true,Name="Desktop Studio keyboard"};
        using(var ready=new ManualResetEventSlim()) {
            worker.Start(ready);
            ready.Wait();
        }
    }

    void RunHook(object state) {
        try {
            hookDispatcher=Dispatcher.CurrentDispatcher;
            handle=SetWindowsHookEx(13,callback,GetModuleHandle(null),0);
        } finally {((ManualResetEventSlim)state).Set();}
        if(handle==IntPtr.Zero)return;
        try {Dispatcher.Run();}
        finally {
            UnhookWindowsHookEx(handle);
            handle=IntPtr.Zero;
        }
    }

    public bool Installed {get{return handle!=IntPtr.Zero;}}

    static bool ModifierDown() {
        return GetAsyncKeyState(0x10)<0 || GetAsyncKeyState(0x11)<0 || GetAsyncKeyState(0x12)<0;
    }

    static Input Key(uint code,uint scan,uint extended) {
        const uint scancode=8;
        return new Input{Type=1,Data=new InputData{Key=new KeyInput{
            Key=scan==0 ? (ushort)code : (ushort)0,Scan=(ushort)scan,
            Flags=extended|(scan==0 ? 0u : scancode),Extra=ReplayMarker}}};
    }

    IntPtr Receive(int code,IntPtr message,IntPtr payload) {
        if(code==0) {
            var key=(KeyEvent)Marshal.PtrToStructure(payload,typeof(KeyEvent));
            if(key.Extra!=ReplayMarker) {
                bool up=(key.Flags&0x80)!=0;
                bool enabled=Enabled;
                bool needsModifiers=key.Key==DockKeyGesture.LeftWindows || key.Key==DockKeyGesture.RightWindows ||
                    key.Key==DockKeyGesture.SearchKey;
                uint replayWin;
                var action=gesture.Handle(key.Key,up,enabled,enabled && !up && needsModifiers && ModifierDown(),out replayWin);
                if(action==DockKeyAction.Consume)return new IntPtr(1);
                if(action==DockKeyAction.Search || action==DockKeyAction.Apps) {
                    dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>{
                        if(Enabled)open(action==DockKeyAction.Apps);
                    }));
                    return new IntPtr(1);
                }
                if(action==DockKeyAction.ReplayChord) {
                    // Replay both downs together so the system sees the modifier before the chord key.
                    var sequence=new[]{Key(replayWin,0,1),Key(key.Key,key.Scan,key.Flags&1)};
                    uint sent=SendInput((uint)sequence.Length,sequence,Marshal.SizeOf(typeof(Input)));
                    if(sent==(uint)sequence.Length)return new IntPtr(1);
                    if(sent==0)gesture.ReplayFailed(replayWin);
                }
            }
        }
        return CallNextHookEx(handle,code,message,payload);
    }

    public void Dispose() {
        Enabled=false;
        if(Installed)hookDispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
    }
}
