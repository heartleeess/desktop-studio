using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using D = System.Drawing;

internal sealed class IconArtworkStore {
    readonly string library,originals;
    public IconArtworkStore(string settingsRoot) {
        library=Path.Combine(Path.GetFullPath(settingsRoot),"IconArtwork");
        originals=Path.Combine(library,"Originals");
    }

    internal string LibraryPath {get{return library;}}

    public IDisposable BeginEditing() {
        Directory.CreateDirectory(library);
        return new FileStream(Path.Combine(library,"edit.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
    }

    static string SourceKey(Backup entry,string variant) {
        string key;
        return entry!=null && entry.SourcePngs!=null && entry.SourcePngs.TryGetValue(variant,out key) &&
            key!=null && key.Length==64 && key.All(Uri.IsHexDigit) ? key : null;
    }

    public D.Bitmap ReadOriginal(Backup entry,string variant) {
        string key=SourceKey(entry,variant);
        if(key==null)return null;
        return ReadPng(Path.Combine(originals,key+".png"));
    }

    public D.Bitmap Capture(Backup entry,string variant,Func<D.Bitmap> read) {
        var saved=ReadOriginal(entry,variant);
        if(saved!=null)return saved;
        var source=read();
        if(source==null)return null;
        try {
            byte[] png;
            using(var buffer=new MemoryStream()) {
                source.Save(buffer,D.Imaging.ImageFormat.Png);
                png=buffer.ToArray();
            }
            string key;
            using(var hash=SHA256.Create())
                key=BitConverter.ToString(hash.ComputeHash(png)).Replace("-","").ToLowerInvariant();
            Directory.CreateDirectory(originals);
            var file=Path.Combine(originals,key+".png");
            if(!File.Exists(file) || !File.ReadAllBytes(file).SequenceEqual(png)) {
                string temporary=file+"."+Guid.NewGuid().ToString("N")+".tmp";
                try {
                    File.WriteAllBytes(temporary,png);
                    if(File.Exists(file))File.Replace(temporary,file,null);
                    else File.Move(temporary,file);
                } finally {if(File.Exists(temporary))File.Delete(temporary);}
            }
            if(entry.SourcePngs==null)entry.SourcePngs=new Dictionary<string,string>();
            entry.SourcePngs[variant]=key;
            return source;
        } catch {source.Dispose();throw;}
    }

    public string OriginalIco(Backup entry,string variant) {
        string key=SourceKey(entry,variant);
        if(key==null)return null;
        string file=Path.Combine(originals,key+".ico");
        if(File.Exists(file))return file;
        using(var png=ReadOriginal(entry,variant)) {
            if(png==null)return null;
            IconArt.Save(png,file);
            return file;
        }
    }

    public Batch NewBatch() {return new Batch(library);}

    static D.Bitmap ReadPng(string file) {
        if(!File.Exists(file))return null;
        try {
            using(var stream=File.OpenRead(file))
            using(var decoded=new D.Bitmap(stream))
                return new D.Bitmap(decoded);
        } catch(ArgumentException){return null;}
        catch(System.Runtime.InteropServices.ExternalException){return null;}
    }

    internal sealed class Batch : IDisposable {
        readonly string staging,finished;
        int next;
        bool published;
        public Batch(string library) {
            string key=Guid.NewGuid().ToString("N");
            staging=Path.Combine(library,"Buffer",key);
            finished=Path.Combine(library,"Themes",key);
            Directory.CreateDirectory(staging);
        }

        public string Save(D.Bitmap image,string label) {
            string safe=new string(label.Take(32).Select(c=>Char.IsLetterOrDigit(c) || c=='-' ? c : '_').ToArray());
            string stem=(++next).ToString("D4",CultureInfo.InvariantCulture)+"-"+safe;
            string png=Path.Combine(staging,stem+".png");
            image.Save(png,D.Imaging.ImageFormat.Png);
            using(var prepared=ReadPng(png)) {
                if(prepared==null)throw new IOException("Не удалось прочитать подготовленный PNG.");
                IconArt.Save(prepared,Path.Combine(staging,stem+".ico"));
            }
            return Path.Combine(finished,stem+".ico");
        }

        public void Publish() {
            Directory.CreateDirectory(Path.GetDirectoryName(finished));
            Directory.Move(staging,finished);
            published=true;
        }

        public void Dispose() {
            if(!published && Directory.Exists(staging))Directory.Delete(staging,true);
        }
    }
}
