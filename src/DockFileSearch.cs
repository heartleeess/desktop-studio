using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal static class DockFileSearch {
    const int Limit=64;
    static readonly Guid Downloads=new Guid("374DE290-123F-4565-9164-39C4925E467B");

    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid folder,uint flags,IntPtr token,out IntPtr path);

    sealed class Match {
        public readonly string Name,Path;
        public readonly int Rank;
        public Match(string name,string path,int rank) {Name=name;Path=path;Rank=rank;}
    }

    static int Compare(Match left,Match right) {
        int rank=left.Rank.CompareTo(right.Rank);
        if(rank!=0)return rank;
        int name=StringComparer.CurrentCultureIgnoreCase.Compare(left.Name,right.Name);
        return name!=0 ? name : StringComparer.OrdinalIgnoreCase.Compare(left.Path,right.Path);
    }

    internal static int Rank(string name,string query) {
        return Rank(name,query,query.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries));
    }

    static int Rank(string name,string query,string[] words) {
        const StringComparison comparison=StringComparison.CurrentCultureIgnoreCase;
        if(query.Length==0 || name.Equals(query,comparison))return 0;
        if(name.StartsWith(query,comparison))return name.LastIndexOf('.')==query.Length ? 0 : 1;
        int offset=name.IndexOf(query,comparison);
        if(offset>0) {
            do {
                char separator=name[offset-1];
                if(separator==' ' || separator=='-' || separator=='_')return 2;
                offset=name.IndexOf(query,offset+1,comparison);
            } while(offset>0);
            return 3;
        }
        foreach(string word in words)if(name.IndexOf(word,comparison)<0)return -1;
        return 3;
    }

    public static string[] Find(string query,CancellationToken cancellation,Action<string[]> progress) {
        return Find(query,PersonalFolders(),true,cancellation,progress);
    }

    internal static string[] Find(string query,IEnumerable<string> roots,bool useIndex,CancellationToken cancellation,
        Action<string[]> progress=null) {
        query=query.Trim();
        if(query.Length==0)return new string[0];
        var matches=new SortedSet<Match>(Comparer<Match>.Create(Compare));
        var words=query.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
        bool changed=false;
        Action<string> add=path=>{
            string name=Path.GetFileName(path);
            int rank=Rank(name,query,words);
            if(rank<0)return;
            var hit=new Match(name,path,rank);
            if(matches.Count==Limit && Compare(hit,matches.Max)>=0)return;
            if(matches.Add(hit)) {
                if(matches.Count>Limit)matches.Remove(matches.Max);
                changed=true;
            }
        };

        if(useIndex)ReadIndex(query,add,cancellation);
        cancellation.ThrowIfCancellationRequested();
        if(matches.Count>0 && progress!=null)progress(Paths(matches));
        var elapsed=Stopwatch.StartNew();
        changed=false;
        var folders=new Queue<string>(roots.Where(IsLocalPath).Distinct(StringComparer.OrdinalIgnoreCase));
        var visited=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while(folders.Count>0) {
            cancellation.ThrowIfCancellationRequested();
            string folder=folders.Dequeue();
            if(!visited.Add(folder))continue;
            try {
                foreach(string file in Directory.EnumerateFiles(folder)) {
                    cancellation.ThrowIfCancellationRequested();
                    add(file);
                }
                foreach(string child in Directory.EnumerateDirectories(folder)) {
                    cancellation.ThrowIfCancellationRequested();
                    try {
                        var attributes=File.GetAttributes(child);
                        if((attributes&(FileAttributes.System|FileAttributes.Hidden|FileAttributes.ReparsePoint))==0)
                            folders.Enqueue(child);
                    } catch(IOException) {}
                    catch(UnauthorizedAccessException) {}
                }
            } catch(IOException) {}
            catch(UnauthorizedAccessException) {}
            if(progress!=null && changed && elapsed.ElapsedMilliseconds>=180) {
                progress(Paths(matches));
                changed=false;
                elapsed.Restart();
            }
        }
        return Paths(matches);
    }

    static string[] Paths(IEnumerable<Match> matches) {return matches.Select(match=>match.Path).ToArray();}

    static bool IsLocalPath(string path) {
        return !String.IsNullOrEmpty(path) && path.Length>=3 && Char.IsLetter(path[0]) &&
            path[1]==':' && (path[2]=='\\' || path[2]=='/') && path.IndexOf('\0')<0;
    }

    static IEnumerable<string> PersonalFolders() {
        foreach(var folder in new[]{Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.MyPictures,Environment.SpecialFolder.MyMusic,Environment.SpecialFolder.MyVideos})
            yield return Environment.GetFolderPath(folder);

        string downloads=null;
        IntPtr value;
        var id=Downloads;
        int status=SHGetKnownFolderPath(ref id,0,IntPtr.Zero,out value);
        try {
            if(status==0 && value!=IntPtr.Zero)downloads=Marshal.PtrToStringUni(value);
        } finally {if(value!=IntPtr.Zero)Marshal.FreeCoTaskMem(value);}
        yield return downloads ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
        foreach(string variable in new[]{"OneDrive","OneDriveConsumer","OneDriveCommercial"})
            yield return Environment.GetEnvironmentVariable(variable);
    }

    internal static string LiteralPattern(string token) {
        var safe=new StringBuilder("%");
        foreach(char character in token) {
            if(character=='\'')safe.Append("''");
            else if(character=='%' || character=='_' || character=='[' || character==']')
                safe.Append('[').Append(character).Append(']');
            else safe.Append(character);
        }
        return safe.Append('%').ToString();
    }

    internal static string IndexedPath(string address) {
        Uri location;
        if(!Uri.TryCreate(address,UriKind.Absolute,out location) || !location.IsFile || location.IsUnc)return null;
        return IsLocalPath(location.LocalPath) ? location.LocalPath : null;
    }

    static void ReadIndex(string query,Action<string> add,CancellationToken cancellation) {
        var tokens=query.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
        string conditions=String.Join(" AND ",tokens.Select(token=>"System.FileName LIKE '"+LiteralPattern(token)+"'"));
        if(conditions.Length==0 || query.IndexOf('\0')>=0)return;
        try {
            using(var connection=new OleDbConnection("Provider=Search.CollatorDSO.1;Extended Properties='Application=Windows';")) {
                connection.Open();
                cancellation.ThrowIfCancellationRequested();
                string sql="SELECT TOP 500 System.ItemUrl FROM SystemIndex WHERE SCOPE='file:' AND System.ItemType <> 'Directory' AND "+conditions;
                using(var command=new OleDbCommand(sql,connection){CommandTimeout=2})
                using(var result=command.ExecuteReader()) {
                    while(result.Read()) {
                        cancellation.ThrowIfCancellationRequested();
                        string path=result.IsDBNull(0) ? null : IndexedPath(result.GetValue(0) as string);
                        if(path!=null && File.Exists(path))add(path);
                    }
                }
            }
        } catch(OleDbException ex) {Trace.TraceWarning("Windows Search: "+ex.Message);}
        catch(InvalidOperationException ex) {Trace.TraceWarning("Windows Search: "+ex.Message);}
    }
}