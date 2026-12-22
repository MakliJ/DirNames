using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

internal static partial class DirNames {
    const string Ready = "Переименовать", Same = "Имя совпадает", Many = "Несколько вариантов";
    const string Only1 = "Только в первой", Only2 = "Только во второй";
    const string Taken = "Имя занято", Duplicate = "Конфликт имён", UnsafeName = "Имя не подходит";
    const string ConfirmPair = "Проверь пару", Deferred = "Пропущен";
    sealed class Group {
        public int Id;
        public string Status, Proposed;
        public bool Absorbed, Review, Manual, Skip;
        public bool Paired { get { return !Review && A.Count==1 && B.Count==1; } }
        public List<Item> A = new List<Item>(), B = new List<Item>();
        public string Target { get { return Join(B[0].Dir,Proposed); } }
        public string NewName { get { return Status==Ready ? Proposed : ""; } }
    }
    // Key independent of the file's name, parent directory, timestamp and position.
    static void Collect(List<Item> files, bool first, bool sizeOnly, List<Group> groups, Dictionary<string,Group> keys) {
        foreach (var item in files) {
            string key = Number(item.Bytes);
            if (!sizeOnly) key += "|" + Extension(item.Name);
            Group g;
            if (!keys.TryGetValue(key,out g)) {
                g = new Group { Id=groups.Count+1 };
                keys.Add(key,g);
                groups.Add(g);
            }
            (first ? g.A : g.B).Add(item);
        }
    }
    static List<Group> MatchGroups(Listing a, Listing b, MatchOptions rule) {
        var groups = new List<Group>();
        var keys = new Dictionary<string,Group>(CI);
        Collect(a.Files,true,rule.IgnoreExtension,groups,keys);
        Collect(b.Files,false,rule.IgnoreExtension,groups,keys);
        if(rule.Tolerance>0) MatchRemaining(groups,rule);
        return groups;
    }
    static void Resolve(List<Group> groups, Listing b) {
        var destinations = new Dictionary<string,Group>(CI);
        var occupied = new Queue<string>();
        foreach (var g in groups) {
            if (g.Skip) g.Status=Deferred;
            else if (g.A.Count==0) g.Status=Only2;
            else if (g.B.Count==0) g.Status=Only1;
            else if (g.A.Count!=1 || g.B.Count!=1) g.Status=Many;
            else if (g.Review) g.Status=ConfirmPair;
            else {
                string current=g.B[0].Name;
                g.Proposed=NameWithOwnExtension(g.A[0].Name,current);
                Group prev;
                // A dotted stem would give an extensionless file a new extension.
                // A longer target suffix can also exceed the Windows name limit.
                if (!ValidLeaf(g.Proposed) || Extension(g.Proposed)!=Extension(current)) g.Status=UnsafeName;
                else if (g.Proposed==current) g.Status=Same;
                else if (b.Dirs.Contains(g.Target) || b.FilteredNames.Contains(g.Target)) g.Status=Taken;
                else if (destinations.TryGetValue(g.Target,out prev)) {
                    g.Status=Duplicate;
                    prev.Status=Duplicate;
                } else {
                    destinations.Add(g.Target,g);
                    g.Status=Ready;
                }
            }
        }
        // Propagate collisions through a chain. A cycle with no external blocker is safe.
        foreach (var g in groups) if (g.Status!=Ready) foreach(var second in g.B) occupied.Enqueue(second.PathName);
        while (occupied.Count>0) {
            Group g;
            if (destinations.TryGetValue(occupied.Dequeue(),out g) && g.Status==Ready) {
                g.Status=Taken;
                occupied.Enqueue(g.B[0].PathName);
            }
        }
    }
    static string Csv(string s) {
        // Excel must not interpret a filename as a formula. The plan holds the exact raw name.
        string t=s.TrimStart(' ','\t','\u00a0','\ufeff');
        if (t.Length>0 && "=+-@＝＋－＠".IndexOf(t[0])>=0) s="'"+s;
        return "\"" + s.Replace("\"","\"\"") + "\"";
    }
    static void WriteRow(TextWriter w, Group g, Group opposite, Item a, Item b,Result result) {
        Item f = a ?? b;
        if (InWindow) result.Rows.Add(new ViewRow(g,a,b,result));
        w.Write(String.Join(";", new [] {
            Csv(a==null ? "" : a.Name), Csv(b==null ? "" : b.Name), Number(f.Bytes),
            Csv(result.SizeOnly && a==null ? "" : Extension(f.Name)),
            Csv(a==null ? "" : (opposite.Status==Only2 ? "Нет пары" : opposite.Status)),
            Csv(b==null ? "" : (g.Status==Only2 ? "Нет пары" : g.Status)),
            Csv(a==null ? "" : a.Dir), Csv(b==null ? "" : b.Dir),
            Number(g.Id), Number(g.A.Count), Number(g.B.Count)
        }));
        w.Write(";"+Csv(opposite.NewName)+";"+Csv(g.NewName));
        if (result.SizeOnly) w.Write(";"+Csv(b==null ? "" : Extension(b.Name))+";"+Csv("Без учёта расширения"));
        decimal? delta=a==null || b==null ? (decimal?)null : Difference(a.Bytes,b.Bytes);
        w.Write(";"+(a==null ? "" : Number(a.Bytes))+";"+(b==null ? "" : Number(b.Bytes))+
            ";"+(delta.HasValue ? delta.Value.ToString("0.############################",Ru) : "")+";"+Csv(Via(g)));
        w.WriteLine();
    }
    static void Record(Group g,List<Op> operations,ref int skipped) {
        if(g.Status==Ready) {
            var f=g.B[0];
            operations.Add(new Op{ Dir=f.Dir, Old=f.Name, New=g.Proposed, Bytes=f.Bytes });
        } else if (g.Status!=Same) skipped+=g.B.Count;
    }
    static Result Compare(string pathA, string pathB, string csv, MatchOptions rule) {
        pathA=Path.GetFullPath(pathA);
        pathB=Path.GetFullPath(pathB);
        csv=Path.GetFullPath(csv);
        string planPath=csv+".plan";
        Check(!File.Exists(csv) && !File.Exists(planPath) && !File.Exists(csv+".undo") && !File.Exists(csv+".reverse.undo"),
            "Таблица или её служебные файлы уже существуют. Укажи новое имя CSV.");
        var result=new Result{Csv=csv,Rule=rule};
        Listing a=Input(pathA,1,result), b=Input(pathB,2,result);
        // A redirected DIR can list its own TXT at zero bytes. Such files are never user data here.
        foreach(var side in new [] {a,b}) {
            result.SkippedEntries+=side.Files.RemoveAll(f=>CI.Equals(f.PathName,pathA) || CI.Equals(f.PathName,pathB)
                || CI.Equals(f.PathName,Executable) || Under(f.Dir,ReportDirectory));
            if(rule.MinimumMB.HasValue) {
                long floor=rule.Limit;
                // Excluded items are never candidates or CSV rows, but their names remain occupied.
                result.Filtered+=side.Files.RemoveAll(delegate(Item f) {
                    if(f.Bytes>floor) return false;
                    side.FilteredNames.Add(f.PathName);
                    return true;
                });
            }
        }
        result.Source=a; result.Target=b;
        result.Groups=MatchGroups(a,b,rule);
        return Report(result);
    }
    static Result Report(Result result,Result previous=null) {
        Listing a=result.Source,b=result.Target;
        string csv=result.Csv, planPath=csv+".plan";
        bool sizeOnly=result.SizeOnly;
        result.Root=b.Root; result.First=a.Root; result.Total=b.Files.Count;
        var groups=result.Groups;
        var inverse=new List<Group>(groups.Count);
        foreach (var g in groups) {
            g.Id=inverse.Count+1;
            inverse.Add(new Group { Id=g.Id, A=g.B, B=g.A, Review=g.Review, Manual=g.Manual, Skip=g.Skip });
        }
        Resolve(groups,b);
        Resolve(inverse,a);
        var plan=new Batch { Root=b.Root, First=a.Root, SizeOnly=sizeOnly };
        string p=Guid.NewGuid().ToString("N");
        string csvTmp=csv+"."+p+".tmp", planTmp=csvTmp+".plan";
        try {
            using (var stream = new FileStream(csvTmp, FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using (var w = new StreamWriter(stream,new UTF8Encoding(true),65536)) {
                // Keep the original names and action columns in place. Show each actual destination separately.
                w.WriteLine("Имя в папке 1;Имя в папке 2;Байт;"+(sizeOnly ? "Расширение 1" : "Расширение")+
                    ";Если менять папку 1;Если менять папку 2;Папка 1;Папка 2;Группа;В папке 1;В папке 2"+
                    ";Новое имя в папке 1;Новое имя в папке 2"+
                    (sizeOnly ? ";Расширение 2;Сравнение" : "")+";Байт 1;Байт 2;Дельта, %;Подбор");
                foreach (var g in groups) {
                    var other=inverse[g.Id-1];
                    Record(g,plan.Ops,ref plan.Skipped);
                    Record(other,plan.Other,ref plan.OtherSkipped);
                    if(g.Status==Ready) {
                        if(g.Manual) result.ManualCount++;
                        else if(g.A[0].Bytes!=g.B[0].Bytes) result.Approximate++;
                    }
                    if (g.Paired) WriteRow(w,g,other,g.A[0],g.B[0],result);
                    else {
                        // Keep all candidates with one group number. Never manufacture pairs or an N x M product.
                        foreach(var f in g.A) WriteRow(w,g,other,f,null,result);
                        foreach(var f in g.B) WriteRow(w,g,other,null,f,result);
                    }
                }
            }
            plan.ReportHash=Digest(csvTmp);
            plan.Write(planTmp,false);
            if(previous==null) {
                File.Move(csvTmp,csv);
                File.Move(planTmp,planPath);
            } else SaveRevision(previous,csvTmp,planTmp);
        } finally {
            CleanTemp(csvTmp);
            CleanTemp(planTmp);
        }
        result.Count=plan.Ops.Count;
        result.PlanHash=plan.ContentHash;
        Console.WriteLine("Готова таблица   " + csv);
        if (sizeOnly) Console.WriteLine("Сопоставление без учёта расширения. Каждый файл сохранит своё расширение.");
        if (result.Rule.MinimumMB.HasValue) Console.WriteLine("Исключено по порогу размера   "+result.Filtered);
        if (result.Rule.Tolerance>0) Console.WriteLine("Допуск от размера образца {0}%. В папке 2 по допуску к переименованию   {1}",result.Rule.Tolerance,result.Approximate);
        Console.WriteLine("Файлы не изменены. Исключено файлов и каталогов при чтении   "+result.SkippedEntries);
        Console.WriteLine("В папке 1 можно изменить имён   {0}   {1}", plan.Other.Count,a.Root);
        Console.WriteLine("В папке 2 можно изменить имён   {0}   {1}", plan.Ops.Count,b.Root);
        Console.WriteLine("Выбери одно направление. Команды для проверки без изменений");
        Console.WriteLine("  DirNames.exe rename \"{0}\" {1}",csv,QuoteFolder(a.Root));
        Console.WriteLine("  DirNames.exe rename \"{0}\" {1}",csv,QuoteFolder(b.Root));
        return result;
    }
    static string QuoteFolder(string s) {
        return s.EndsWith("\\",StringComparison.Ordinal) ? s : "\"" + s + "\"";
    }
    static void CleanTemp(string p) {
        try { File.Delete(p); }
        catch (Exception e) { Console.Error.WriteLine("Не удалось убрать временный файл " + p + ". " + e.Message); }
    }
}
