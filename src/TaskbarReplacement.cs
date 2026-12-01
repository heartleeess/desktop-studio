using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using Microsoft.Win32.SafeHandles;

internal sealed class TaskbarReplacement : IDisposable {
    const string MutexName=@"Local\DesktopStudio.SingleTaskbar";
    const string EventName=@"Local\DesktopStudio.SingleTaskbar.";
    readonly Process worker;
    readonly EventWaitHandle stop;

    static string Journal {
        get {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DesktopStudio","dock-taskbar-session.json");
        }
    }
    sealed class ExitHandle : WaitHandle {
        public ExitHandle(Process process) {SafeWaitHandle=new SafeWaitHandle(process.Handle,false);}
    }

    TaskbarReplacement(Process worker,EventWaitHandle stop) {
        this.worker=worker;
        this.stop=stop;
    }
    public static TaskbarReplacement Start(Action ended) {
        string token=Guid.NewGuid().ToString("N");
        var stop=new EventWaitHandle(false,EventResetMode.ManualReset,EventName+token+".Stop");
        Process child=null;
        try {
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,EventName+token+".Ready"))
            using(var parent=Process.GetCurrentProcess()) {
                string executable=Assembly.GetExecutingAssembly().Location;
                child=Process.Start(new ProcessStartInfo(executable,
                    "--taskbar-replacement "+parent.Id.ToString(CultureInfo.InvariantCulture)+" "+token){
                    UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden
                });
                if(child==null)throw new InvalidOperationException("Не удалось запустить управление панелью Windows.");
                using(var exited=new ExitHandle(child)) {
                    if(WaitHandle.WaitAny(new WaitHandle[]{ready,exited},4500)!=0)
                        throw new InvalidOperationException("Не удалось переключить панель Windows. Если работает старый плагин, сбросьте его оформление.");
                }
                var replacement=new TaskbarReplacement(child,stop);
                child.Exited+=(s,e)=>ended();
                child.EnableRaisingEvents=true;
                return replacement;
            }
        } catch {
            stop.Set();
            if(child!=null) {
                child.WaitForExit(1500);
                child.Dispose();
            }
            stop.Dispose();
            throw;
        }
    }
    public void Dispose() {
        stop.Set();
        try {
            if(!worker.WaitForExit(2200))
                throw new InvalidOperationException("Explorer ещё восстанавливает панель Windows.");
            if(worker.ExitCode!=0)Recover();
        } finally {
            worker.Dispose();
            stop.Dispose();
        }
    }

    static bool Enter(Mutex mutex,int timeout) {
        try {return mutex.WaitOne(timeout);}
        catch(AbandonedMutexException){return true;}
    }

    public static void Recover() {
        string journal=Journal;
        if(!File.Exists(journal))return;
        using(var mutex=new Mutex(false,MutexName)) {
            if(!Enter(mutex,1600))return;
            try {TaskbarLease.Restore(new WindowsTaskbar(),journal);}
            finally {mutex.ReleaseMutex();}
        }
    }

    public static int Run(string id,string token) {
        Guid key;
        int pid;
        if(!Guid.TryParseExact(token,"N",out key) || !Int32.TryParse(id,NumberStyles.None,CultureInfo.InvariantCulture,out pid))
            return 2;
        try {
            using(var parent=Process.GetProcessById(pid))
            using(var current=Process.GetCurrentProcess())
            using(var exited=new ExitHandle(parent))
            using(var ready=EventWaitHandle.OpenExisting(EventName+token+".Ready"))
            using(var stop=EventWaitHandle.OpenExisting(EventName+token+".Stop"))
            using(var mutex=new Mutex(false,MutexName)) {
                if(parent.SessionId!=current.SessionId || !String.Equals(parent.MainModule.FileName,
                    Assembly.GetExecutingAssembly().Location,StringComparison.OrdinalIgnoreCase))return 2;
                if(!Enter(mutex,1000))return 2;
                try {
                    var end=new WaitHandle[]{stop,exited};
                    if(WaitHandle.WaitAny(end,0)!=WaitHandle.WaitTimeout)return 0;
                    string journal=Journal;
                    var taskbar=new WindowsTaskbar();
                    TaskbarLease.Restore(taskbar,journal);
                    LegacyTaskbar.Restore();
                    if(WaitHandle.WaitAny(end,0)!=WaitHandle.WaitTimeout)return 0;
                    using(var lease=new TaskbarLease(taskbar,journal)) {
                        do {
                            if(lease.Refresh())ready.Set();
                        } while(WaitHandle.WaitAny(end,180)==WaitHandle.WaitTimeout);
                    }
                    return 0;
                } finally {mutex.ReleaseMutex();}
            }
        } catch(Exception ex) {
            Trace.TraceWarning(ex.ToString());
            return 1;
        }
    }
}
