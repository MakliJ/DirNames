using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Linq;
using System.Runtime.InteropServices;

internal static partial class DirNames {
    static bool InWindow=false;
    static readonly string Executable=System.Reflection.Assembly.GetExecutingAssembly().Location;
    static readonly string ReportDirectory=Join(Path.GetDirectoryName(Executable),"Таблицы");
#if WINDOWS_UI
    [DllImport("kernel32.dll")] static extern IntPtr GetConsoleWindow();
    [DllImport("kernel32.dll")] static extern uint GetConsoleProcessList([Out] uint[] ids,uint count);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr handle,int cmd);
    static bool OnlyOurConsole(){return GetConsoleProcessList(new uint[2],2)==1;}
    static void HideMyConsole(){ShowWindow(GetConsoleWindow(),0);}
#endif
    sealed class Result {
        public string Csv, Root, First, PlanHash;
        public int Count, Total, SkippedEntries, Filtered, Approximate, ManualCount;
        public MatchOptions Rule;
        public Listing Source,Target;
        public List<Group> Groups;
        public bool SizeOnly {get {return Rule.IgnoreExtension;}}
        public List<ViewRow> Rows=new List<ViewRow>();
    }
    sealed class ViewRow {
        public Item A,B;
        public bool Problem {get;set;}
        public bool Skipped {get;set;}
        public string Method {get;set;}
        public decimal? Delta {get;set;}
        public string DeltaText {get {return Percent(Delta);}}
        public string Details {
            get {
                return (A==null ? "" : "Образец   "+A.PathName+"   "+A.Bytes.ToString("N0",Ru)+" байт")+
                    (A==null || B==null ? "" : "\n")+(B==null ? "" : "Сейчас   "+B.PathName+"   "+B.Bytes.ToString("N0",Ru)+" байт");
            }
        }
        public string ReferencePath {get {return A==null ? "" : A.PathName;}}
        public string OldName {get;set;}
        public string Reference {get;set;}
        public string Desired {get;set;}
        public string After {get {return State=="Переименован" ? Desired : OldName;}}
        public string Location {get;set;}
        public string State {get;set;}
        public bool Warning {get;set;}
        public int Key {get;set;}
        public long Length {get;set;}
        public string SizeText {get {return Length.ToString("N0",Ru);}}
        public ViewRow(Group g,Item a,Item b,Result result) {
            A=a; B=b; Method=Via(g);
            if(a!=null && b!=null) Delta=Difference(a.Bytes,b.Bytes);
            Skipped=g.Skip;
            Problem=!Skipped && g.Status!=Ready && g.Status!=Same;
            OldName=b==null ? "" : b.Name;
            Reference=a==null ? "" : a.Name;
            Desired=g.NewName;
            string root=b==null ? result.First : result.Root;
            string dir=(b??a).Dir;
            Location=CI.Equals(dir,root) ? "Корень" : dir.Substring(WithSlash(root).Length);
            if (b==null) Location="Образец · "+Location;
            Length=(b??a).Bytes;
            Key=g.Id;
            State=g.Status==Only1 ? "Только в образце" : (g.Status==Only2 ? "Нет в образце" : g.Status);
            Warning=Problem;
        }
    }
    static Listing Input(string path,int n,Result result) {
        if (Directory.Exists(path)) {
            int skipped;
            var data=ScanFolder(path,Executable,ReportDirectory,out skipped);
            result.SkippedEntries+=skipped;
            return data;
        }
        Check(File.Exists(path),"Путь не найден. Проверь папку или выбери файл TXT.\n"+path);
        Check(new FileInfo(path).Length>0,"В файле нет списка. Выбери папку с файлами или непустой TXT.\n"+path);
        return Load(path,n);
    }
    // CSV v1 holds both directories, while plan v1 only records approved operations on side 2.
    // For an old report, pair only its approved rows, preserving their recorded absolute parents.
    static Batch ReverseLegacy(Batch original,Stream input) {
        var inv=new Batch{Root=original.First,First=original.Root,ReportHash=original.ReportHash,Reverse=true,Legacy=true};
        var byOld=new Dictionary<string,Op>(CI);
        foreach (var m in original.Ops) byOld.Add(Csv(m.Dir)+"|"+Csv(m.Old),m);
        var seen=new HashSet<string>(CI);
        var targets=new Dictionary<string,int>(CI);
        var row=new Regex("^\"([^\"]*)\";\"([^\"]*)\";\"Переименовать\";([0-9]+);\"([^\"]*)\";\"([^\"]+)\";\"([^\"]+)\";[0-9]+;1;1$");
        input.Position=0;
        using (var rd=new StreamReader(input,Utf8,true,65536,true)) {
            string line=rd.ReadLine();
            Check(line!=null && line.StartsWith("Имя сейчас (2);",StringComparison.Ordinal),"Неизвестный формат старой таблицы. Создай новую через match.");
            while ((line=rd.ReadLine())!=null) {
                var match=row.Match(line);
                if (!match.Success) {
                    if (Regex.IsMatch(line,"^\"[^\"]*\";\"[^\"]+\";\"(?!Имя совпадает\")")) inv.Skipped++;
                    continue;
                }
                var cols=match.Groups;
                string key="\""+cols[5].Value+"\"|\""+cols[1].Value+"\"";
                Op op;
                Check(byOld.TryGetValue(key,out op),"Строка не соответствует исходному плану.");
                byOld.Remove(key);
                string dir=Folder(cols[6].Value);
                Check(Csv(op.New)=="\""+cols[2].Value+"\"" && Number(op.Bytes)==cols[3].Value
                    && Under(dir,inv.Root) && seen.Add(Join(dir,op.New)),"Некорректная пара в старой таблице.");
                string dest=Join(dir,op.Old);
                int k; targets.TryGetValue(dest,out k); targets[dest]=k+1;
                inv.Ops.Add(new Op{ Dir=dir,Old=op.New,New=op.Old,Bytes=op.Bytes });
            }
        }
        Check(byOld.Count==0,"В старой таблице не хватает пар. Сформируй таблицу заново.");
        inv.Skipped+=inv.Ops.RemoveAll(op=>targets[op.PathOf(op.New)]>1);
        return inv;
    }
    static Batch FromPlan(FileStream plan,string csv,string root) {
        var batch=Batch.Read(plan,false,root);
        try {
            using (var report=new FileStream(csv,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)) {
                Check(Digest(report)==batch.ReportHash,"Таблица изменилась. Сравни папки заново и проверь новую таблицу.");
                if (batch.Legacy && batch.Reverse) batch=ReverseLegacy(batch,report);
            }
        } catch (IOException e) {
            if ((e.HResult & 65535)==32 || (e.HResult & 65535)==33)
                throw new IOException("Закрой таблицу в Excel и повтори команду. " + csv,e);
            throw;
        }
        Check(CI.Equals(batch.Root,root),"Целевая папка не совпадает с выбранной.");
        // Older plans may have copied the reference extension's casing. Preserve the target's
        // exact suffix on forward operations. Undo reads the original journal without this step.
        if (!batch.SizeOnly) {
            foreach (var op in batch.Ops) {
                if (Extension(op.Old)!=Extension(op.New)) op.New=NameWithOwnExtension(op.New,op.Old);
            }
            batch.Ops.RemoveAll(op=>op.Old==op.New);
        }
        if (batch.Legacy) {
            // In old listings a redirected TXT was often in its own folder at size zero.
            // Never rename the listing itself. A changed unrelated file must still fail preflight.
            batch.Skipped+=batch.Ops.RemoveAll(m=>m.Bytes==0 && CI.Equals(Extension(m.Old),".txt") &&
                IsOwnListing(m.PathOf(m.Old),batch.Root));
        }
        return batch;
    }
    static bool IsOwnListing(string path,string root) {
        try {
            CheckFolders(Path.GetDirectoryName(path));
            if((File.GetAttributes(path) & FileAttributes.ReparsePoint)!=0 || new FileInfo(path).Length<20) return false;
            using (var f=File.OpenRead(path)) {
                var enc=Detect(f);
                byte[] sample=new byte[16384];
                int size=f.Read(sample,0,sample.Length);
                string text;
                try { text=enc.GetString(sample,0,size); }
                catch(DecoderFallbackException) { text=Legacy(f).GetString(sample,0,size); }
                foreach(string line in text.Split('\n')) {
                    var m=DirectoryLine.Match(line.TrimEnd('\r'));
                    if(m.Success) return CI.Equals(Folder(m.Groups[1].Value),root);
                }
            }
        } catch(Exception) { return false; }
        return false;
    }
    static string JournalFor(string csv,string root) {
        foreach (string file in new[]{csv+".undo",csv+".reverse.undo"}) {
            if (!File.Exists(file)) continue;
            using (var s=File.OpenRead(file)) {
                var b=Batch.Read(s,true,null);
                if (CI.Equals(root,b.Root)) return file;
            }
        }
        throw new InvalidDataException("Нет журнала для отмены в выбранной папке. "+root);
    }
    static string LatestUndo(out string root,out int count) {
        root=null; count=0;
        if (!Directory.Exists(ReportDirectory)) return null;
        foreach(var f in new DirectoryInfo(ReportDirectory).GetFiles("*.undo").OrderByDescending(i=>i.LastWriteTimeUtc)) {
            try {
                string p=f.FullName;
                bool r=p.EndsWith(".csv.reverse.undo",StringComparison.OrdinalIgnoreCase);
                if (!r && !p.EndsWith(".csv.undo",StringComparison.OrdinalIgnoreCase)) continue;
                using(var s=f.OpenRead()) {
                    var b=Batch.Read(s,true,null);
                    root=b.Root; count=b.Ops.Count;
                    return p.Substring(0,p.Length-(r ? ".reverse.undo".Length : ".undo".Length));
                }
            } catch(IOException) { }
              catch(InvalidDataException) { }
        }
        return null;
    }
}
