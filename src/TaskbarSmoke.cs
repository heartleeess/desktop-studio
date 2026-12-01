using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal static class TaskbarSmoke {
    sealed class FakeExplorer : ITaskbarSurface {
        public bool Available=true;
        public uint State;
        public int StateWrites,VisibilityWrites;
        public readonly Dictionary<TaskbarWindow,bool> Bars=new Dictionary<TaskbarWindow,bool>();
        public bool TryReadState(out uint state) {
            state=State;
            return Available;
        }
        public void SetState(uint state) {State=state;StateWrites++;}
        public TaskbarWindow[] VisibleWindows() {return Bars.Where(item=>item.Value).Select(item=>item.Key).ToArray();}
        public bool IsVisible(TaskbarWindow window) {return Bars.ContainsKey(window) && Bars[window];}
        public bool ChangeVisibility(TaskbarWindow window,bool show) {
            if(!Bars.ContainsKey(window) || Bars[window]==show)return true;
            VisibilityWrites++;
            Bars[window]=show;
            return true;
        }
    }
    static void Require(bool result,string message) {
        if(!result)throw new InvalidOperationException(message);
    }
    internal static void Check(string directory) {
        string journal=Path.Combine(directory,"test-taskbar-session.json");
        var explorer=new FakeExplorer{State=2};
        var main=new TaskbarWindow{Handle=21,Owner=10};
        var second=new TaskbarWindow{Handle=22,Owner=10};
        var untouched=new TaskbarWindow{Handle=23,Owner=10};
        explorer.Bars[main]=true;
        explorer.Bars[second]=true;
        explorer.Bars[untouched]=false;
        using(var lease=new TaskbarLease(explorer,journal)) {
            Require(File.Exists(journal) && explorer.State==2,"Taskbar state was altered before the recovery file existed.");
            Require(lease.Refresh() && explorer.State==3 && explorer.VisibleWindows().Length==0,
                "The native taskbars remained visible in replacement mode.");
            int before=explorer.VisibilityWrites;
            Require(lease.Refresh() && explorer.StateWrites==1 && explorer.VisibilityWrites==before,
                "An unchanged taskbar is being restyled every tick.");
            explorer.Bars[second]=true;
            Require(lease.Refresh() && !explorer.Bars[second],"The secondary taskbar reappeared.");
        }
        Require(!File.Exists(journal) && explorer.State==2 && explorer.Bars[main] && explorer.Bars[second] &&
            !explorer.Bars[untouched],"Releasing the dock did not restore the exact prior taskbar visibility.");

        explorer.State=1; // User already enabled Windows autohide.
        var broken=new TaskbarLease(explorer,journal);
        Require(broken.Refresh(),"Could not acquire the preconfigured taskbar.");
        var restarted=new TaskbarWindow{Handle=main.Handle,Owner=11};
        explorer.Bars.Remove(main);
        explorer.Bars.Remove(second);
        explorer.Bars[restarted]=true;
        Require(broken.Refresh() && explorer.VisibleWindows().Length==0,"Explorer restart did not hide the recreated taskbar.");
        TaskbarLease.Restore(explorer,journal); // Simulate recovery after an interrupted worker.
        Require(explorer.State==1 && explorer.Bars[restarted] && !explorer.Bars[untouched] &&
            !File.Exists(journal),"The recovery record did not restore the user's autohide setting.");
        broken.Dispose();

        explorer.Available=false;
        bool refused=false;
        try {using(var missing=new TaskbarLease(explorer,journal)) {}}
        catch(InvalidOperationException){refused=true;}
        Require(refused && !File.Exists(journal),"The dock leased a missing taskbar.");
    }
}
