using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal static partial class DirNames {
    enum Decision { Pair, Split, Skip, Restore }
    sealed class Candidate {
        public Item A,B;
        public string Name { get; set; }
        public string Folder { get; set; }
        public long Bytes { get; set; }
        public string SizeText { get { return Bytes.ToString("N0",Ru); } }
        public decimal? Delta { get; set; }
        public string DeltaText { get { return Percent(Delta); } }
        public bool Within { get; set; }
        public string Verdict { get { return !Within ? "Вне допуска" : Delta==0 ? "Размер совпадает" : "В допуске"; } }
        public string Proposed { get; set; }
    }

    static List<Candidate> Candidates(Result data,ViewRow row) {
        var choices=new List<Candidate>();
        bool needReference=row.B!=null;
        foreach(var other in data.Rows) {
            if(other.Skipped || (other.A!=null && other.B!=null)) continue;
            Item a=needReference ? other.A : row.A, b=needReference ? row.B : other.B;
            if(a==null || b==null || (!data.SizeOnly && !CI.Equals(Extension(a.Name),Extension(b.Name)))) continue;
            Item file=needReference ? a : b;
            decimal? diff=Difference(a.Bytes,b.Bytes);
            choices.Add(new Candidate {
                A=a,B=b,Name=file.Name,Folder=file.Dir,Bytes=file.Bytes,Delta=diff,
                Within=diff<=data.Rule.Tolerance,Proposed=NameWithOwnExtension(a.Name,b.Name)
            });
        }
        return choices.OrderBy(c=>c.Delta??Decimal.MaxValue).ThenBy(c=>c.Name,CI).ThenBy(c=>c.Folder,CI).ToList();
    }

    // Work on a snapshot. A manual choice never silently rematches other files.
    // Recompute name conflicts for both directions before presenting the new plan.
    static Result Revise(Result before,Decision action,ViewRow row,Candidate choice) {
        bool pairing=action==Decision.Pair;
        Check(row!=null && before.Rows.Contains(row),"Выдели строку в текущей таблице.");
        if(pairing) {
            Check(!row.Skipped && (row.A==null || row.B==null) && choice!=null &&
                  (row.A==null || row.A==choice.A) && (row.B==null || row.B==choice.B),
                  "Сначала разъедини выбранную пару.");
            Check(before.SizeOnly || CI.Equals(Extension(choice.A.Name),Extension(choice.B.Name)),
                  "Расширения различаются. Для такого подбора включи «Не учитывать расширение».");
            Check(ValidLeaf(choice.Proposed) && Extension(choice.Proposed)==Extension(choice.B.Name),
                  "Не удаётся составить допустимое имя, сохранив расширение файла.");
        }
        Item a=pairing ? choice.A : row.A, b=pairing ? choice.B : row.B;
        var updated=new List<Group>(before.Groups.Count+2);
        bool foundA=false,foundB=false,wasManual=false;
        int insert=-1;
        foreach(var g in before.Groups) {
            bool hitA=a!=null && g.A.Contains(a), hitB=b!=null && g.B.Contains(b);
            if(hitA || hitB) {
                if(pairing) Check(!g.Skip && !g.Paired,"Файл уже занят или пропущен.");
                if((hitA && a==row.A) || (hitB && b==row.B)) insert=updated.Count;
                foundA|=hitA; foundB|=hitB; wasManual|=g.Manual;
            }
            var copy=new Group {
                A=hitA ? g.A.FindAll(x=>x!=a) : g.A,
                B=hitB ? g.B.FindAll(x=>x!=b) : g.B,
                Manual=g.Manual,Skip=g.Skip,Review=g.Review
            };
            if(copy.A.Count+copy.B.Count==0) continue;
            if((hitA || hitB) && copy.A.Count>0 && copy.B.Count>0) copy.Review=true;
            updated.Add(copy);
        }
        Check(insert>=0 && (a==null || foundA) && (b==null || foundB),"Пара больше недоступна.");
        if(action==Decision.Split) {
            Check(a!=null && b!=null,"Выбери связанную пару.");
            updated.Insert(insert,new Group { A=new List<Item>{a} });
            updated.Insert(insert,new Group { B=new List<Item>{b} });
        } else {
            var group=new Group { Manual=pairing || wasManual,Skip=action==Decision.Skip };
            if(a!=null) group.A.Add(a);
            if(b!=null) group.B.Add(b);
            updated.Insert(insert,group);
        }
        return Report(new Result { Csv=before.Csv,Rule=before.Rule,Source=before.Source,Target=before.Target,
            Groups=updated,Filtered=before.Filtered,SkippedEntries=before.SkippedEntries },before);
    }

    // Keep a single CSV and plan per comparison. Never edit a report from another session.
    // An open, externally edited or already applied report must not be overwritten.
    static void SaveRevision(Result previous,string csvTmp,string planTmp) {
        string csv=previous.Csv,plan=csv+".plan";
        Check(InWindow && CI.Equals(Path.GetDirectoryName(csv),ReportDirectory),
            "Ручной выбор доступен только в текущем окне сравнения.");
        string backup=csvTmp+".bak";
        try {
            using(var file=new FileStream(plan,FileMode.Open,FileAccess.Read,FileShare.None)) {
                Check(!File.Exists(csv+".undo") && !File.Exists(csv+".reverse.undo"),
                    "По этой таблице уже меняли имена. Сравни папки заново.");
                var batch=Batch.Read(file,false,previous.Root);
                Check(batch.ContentHash==previous.PlanHash,"План изменён. Сравни папки заново.");
                using(var current=new FileStream(csv,FileMode.Open,FileAccess.Read,FileShare.None))
                    Check(Digest(current)==batch.ReportHash,"Таблица изменена. Сравни папки заново.");
                // While the plan is locked, no rename can consume the new CSV with the old plan.
                File.Replace(csvTmp,csv,backup);
            }
            try { File.Replace(planTmp,plan,null); }
            catch {
                File.Replace(backup,csv,null);
                throw;
            }
            CleanTemp(backup);
        } catch(IOException ex) {
            if((ex.HResult & 65535)==32 || (ex.HResult & 65535)==33)
                throw new IOException("Закрой таблицу CSV в другой программе и повтори выбор.",ex);
            throw;
        }
    }
}
