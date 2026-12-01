using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

internal static class DockFileSearchSmoke {
    static void Check(bool state,string message) {
        if(!state)throw new InvalidOperationException(message);
    }

    internal static void Run(string temp) {
        var root=Directory.CreateDirectory(Path.Combine(temp,"FileSearchFixtures")).FullName;
        var archive=Directory.CreateDirectory(Path.Combine(root,"Archive")).FullName;
        var first=Path.Combine(root,"Отчёт 2026.txt");
        var second=Path.Combine(archive,"Отчёт 2026.txt");
        var variant=Path.Combine(archive,"Отчёт 2026 черновик.txt");
        var literal=Path.Combine(root,"O'Brien 100%_[qa].txt");
        var budget=Path.Combine(root,"Смета.pdf");
        foreach(string path in new[]{first,second,variant,literal,budget})File.WriteAllText(path,"Body-only needle");
        Directory.CreateDirectory(Path.Combine(root,"Отчёт 2026 папка"));
        var roots=new[]{root};
        var results=DockFileSearch.Find("ОТЧЁТ 2026",roots,false,CancellationToken.None);
        Check(results.Length==3 && results.Take(2).Contains(first) && results.Take(2).Contains(second) && results[2]==variant,
            "The file search missed duplicates, nesting, extension-free matches or exact-match priority.");
        Check(DockFileSearch.Find("2026 черн",roots,false,CancellationToken.None).SequenceEqual(new[]{variant}),
            "The file search missed parts of a filename.");
        Check(DockFileSearch.Find("O'Brien 100%_[qa]",roots,false,CancellationToken.None).SequenceEqual(new[]{literal}),
            "Special characters were treated as wildcards.");
        Check(DockFileSearch.Find("Body-only needle",roots,false,CancellationToken.None).Length==0,
            "The file search matched contents.");
        Check(DockFileSearch.LiteralPattern("O'Brien%_[]")=="%O''Brien[%][_][[][]]%",
            "A Windows Search expression did not escape all literal characters.");
        Check(DockFileSearch.IndexedPath("file:///C:/Test%20Folder/O%27Brien%25.txt")==@"C:\Test Folder\O'Brien%.txt" &&
            DockFileSearch.IndexedPath("file://server/share/example.txt")==null,
            "The Windows Search file URL was not translated to a local path.");
        try {
            DockFileSearch.Find("отчёт",roots,false,new CancellationToken(true));
            throw new InvalidOperationException("The file scan did not honor cancellation.");
        } catch(OperationCanceledException) {}

        using(var oldStarted=new ManualResetEventSlim())
        using(var allowOldToFinish=new ManualResetEventSlim())
        using(var oldFinished=new ManualResetEventSlim()) {
            bool oldCancelled=false;
            string opened=null;
            bool finished=false;
            var apps=new List<DockSearchHit>{
                new DockSearchHit{Name="Смета калькулятор",Kind=DockSearchKind.Apps,Open=()=>{}}
            };
            var pane=new DockSearchPane(DockTheme.All[0],apps,false,245,205,()=>{},()=>finished=true,true,
                (query,token,publish)=>{
                    if(query=="отчёт") {
                        oldStarted.Set();
                        if(!allowOldToFinish.Wait(3000))throw new InvalidOperationException("Old search timed out.");
                        oldCancelled=token.IsCancellationRequested;
                        publish(new[]{first});
                        oldFinished.Set();
                        return new[]{first};
                    }
                    return new[]{budget};
                },
                path=>new DockSearchHit{Path=path,Name=Path.GetFileName(path),Detail=Path.GetDirectoryName(path),
                    Kind=DockSearchKind.Files,Open=()=>opened=path});
            try {
                pane.SetQueryForTest("отчёт");
                PumpUntil(()=>oldStarted.IsSet,"The first query did not start.");
                pane.SetQueryForTest("смета");
                PumpUntil(()=>pane.SelectedName=="Смета.pdf","The exact filename did not take priority in All.");
                allowOldToFinish.Set();
                PumpUntil(()=>oldFinished.IsSet && oldCancelled,"Replacing a query did not cancel its older worker.");
                var tabs=(WrapPanel)pane.Surface.FindName("Categories");
                pane.Surface.Measure(new Size(245,205));
                pane.Surface.Arrange(new Rect(0,0,245,205));
                pane.Surface.UpdateLayout();
                Check(tabs.ActualHeight>=38,"The category controls did not wrap in a small search pane.");
                ((Button)pane.Surface.FindName("Files")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var matches=(ListBox)pane.Surface.FindName("Matches");
                Check(matches.Items.Count==1 && pane.SelectedName=="Смета.pdf","The Files tab retained an application or a stale query.");
                Check(((DockSearchHit)matches.SelectedItem).Detail==root,"The file location is not displayed.");
                ((Button)pane.Surface.FindName("Open")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(finished && opened==budget,"Opening a file did not pass its full path.");
            } finally {
                allowOldToFinish.Set();
                pane.Closed();
                if(oldStarted.IsSet)oldFinished.Wait(3000);
            }
        }
    }

    static void PumpUntil(Func<bool> done,string error) {
        var frame=new DispatcherFrame();
        var stopwatch=System.Diagnostics.Stopwatch.StartNew();
        var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(20)};
        timer.Tick+=(s,e)=>{if(done() || stopwatch.ElapsedMilliseconds>3000)frame.Continue=false;};
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Check(done(),error);
    }
}