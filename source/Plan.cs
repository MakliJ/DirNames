using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

internal static partial class DirNames {
    // Checksums detect damaged or edited local files. They are not signatures.
    static string Digest(Stream stream) {
        using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(stream)).Replace("-","");
    }
    static string Digest(string path) {
        using (var s = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)) return Digest(s);
    }
    sealed class Op {
        public string Dir, Old, New, Temp, Stamp, Current;
        public long Bytes;
        public string PathOf(string name) { return Join(Dir,name); }
    }
    sealed class Batch {
        public string Root, First, ReportHash;
        public string ContentHash { get; private set; }
        public int Skipped, OtherSkipped;
        public bool Reverse, Legacy, SizeOnly;
        public readonly List<Op> Ops = new List<Op>();
        public readonly List<Op> Other = new List<Op>();
        // Record the matching rule for later preview and undo. Neither mode changes file extensions.
        static string Tag(bool journal, bool sizeOnly) {
            if (sizeOnly) return journal ? "DirNames/2/undo-size-only" : "DirNames/3/plan-size-only";
            return journal ? "DirNames/1/undo" : "DirNames/2/plan";
        }
        static void WriteOps(TextWriter w,List<Op> ops) {
            foreach(var op in ops) w.WriteLine(String.Join("\t",new [] {op.Dir,op.Old,op.New,Number(op.Bytes),op.Temp??"",op.Stamp??""}));
        }
        public void Write(string file, bool journal) {
            using (var s = new FileStream(file,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)) {
                s.Position=66;
                using (var w = new StreamWriter(s,Utf8,65536,true)) {
                    w.WriteLine(Tag(journal,SizeOnly));
                    w.WriteLine(Root);
                    w.WriteLine(First);
                    w.WriteLine(ReportHash);
                    w.WriteLine(Number(Skipped));
                    WriteOps(w,Ops);
                    if (!journal) {
                        w.WriteLine("Reverse\t"+Number(OtherSkipped));
                        WriteOps(w,Other);
                    }
                }
                s.Position=66;
                ContentHash=Digest(s);
                byte[] head = Encoding.ASCII.GetBytes(ContentHash+"\r\n");
                s.Position=0;
                s.Write(head,0,head.Length);
                s.Flush(true);
            }
        }
        public static Batch Read(FileStream s, bool journal, string root) {
            s.Position=0;
            byte[] head = new byte[66];
            Check(s.Read(head,0,66)==66 && Encoding.ASCII.GetString(head)==Digest(s)+"\r\n",
                "Контрольная сумма служебного файла не совпала. " + s.Name);
            s.Position=66;
            var oldNames = new HashSet<string>(CI);
            var newNames = new HashSet<string>(CI);
            var temps = new HashSet<string>(CI);
            var batch=new Batch { ContentHash=Encoding.ASCII.GetString(head,0,64) };
            using(var r=new StreamReader(s,Utf8,false,65536,true)) {
                string tag=r.ReadLine();
                batch.Legacy=!journal && tag=="DirNames/1/plan";
                batch.SizeOnly=tag==Tag(journal,true);
                Check(tag==Tag(journal,false) || batch.SizeOnly || batch.Legacy,"Неверный тип файла. " + s.Name);
                batch.Root=Folder(r.ReadLine());
                batch.First=Folder(r.ReadLine());
                batch.ReportHash=r.ReadLine();
                batch.Skipped=Int32.Parse(r.ReadLine(),Inv);
                if(journal) Check(root==null || CI.Equals(root,batch.Root),"Этот журнал относится к другой папке. "+batch.Root);
                else {
                    Check(CI.Equals(root,batch.Root) || CI.Equals(root,batch.First),
                        "Укажи одну из двух папок таблицы. Доступны «" + batch.First + "» и «" + batch.Root + "».");
                    batch.Reverse=!CI.Equals(root,batch.Root);
                    if(batch.Reverse && !batch.Legacy) {
                        string prev=batch.Root; batch.Root=batch.First; batch.First=prev;
                    }
                }
                bool other=false, dual=!journal && !batch.Legacy;
                string line;
                while ((line=r.ReadLine())!=null) {
                    if (dual && line.StartsWith("Reverse\t",StringComparison.Ordinal)) {
                        Check(!other,"Повреждён второй раздел плана.");
                        other=true;
                        if(batch.Reverse) batch.Skipped=Int32.Parse(line.Substring(8),Inv);
                        continue;
                    }
                    if(dual && other!=batch.Reverse) continue;
                    string[] f=line.Split('\t');
                    Check(f.Length==6,"Повреждена строка плана.");
                    var m=new Op{ Dir=Folder(f[0]),Old=f[1],New=f[2],Bytes=Int64.Parse(f[3],Inv),Temp=f[4],Stamp=f[5] };
                    Check(Under(m.Dir,batch.Root),"Операция за пределами выбранной папки.");
                    Leaf(m.Old);
                    Leaf(m.New);
                    string oldExt=Extension(m.Old), newExt=Extension(m.New);
                    // Version 1.2 and earlier could change extension case, including in an undo journal.
                    Check(m.Bytes>=0 && m.Old!=m.New && (batch.SizeOnly ? oldExt==newExt : CI.Equals(oldExt,newExt)) &&
                        oldNames.Add(m.PathOf(m.Old)) && newNames.Add(m.PathOf(m.New)), "Некорректная или повторная операция.");
                    if (journal) {
                        Leaf(m.Temp);
                        Check(m.Temp.StartsWith(".dn-",StringComparison.Ordinal) && temps.Add(m.PathOf(m.Temp)) &&
                            !String.IsNullOrEmpty(m.Stamp),"Некорректный журнал отмены.");
                    } else Check(m.Temp=="" && m.Stamp=="","Некорректный план.");
                    batch.Ops.Add(m);
                }
                Check(!dual || other,"В плане отсутствует второе направление.");
            }
            Check(!temps.Overlaps(oldNames) && !temps.Overlaps(newNames),"Конфликт имён временных файлов.");
            return batch;
        }
    }
}
