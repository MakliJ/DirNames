using System;
using System.Collections.Generic;
using System.IO;

internal static partial class DirNames {
    static void Preflight(Batch b, bool undo) {
        if (b.Ops.Count>0) SetVerification(b.Root);
        var sources=new HashSet<string>(CI);
        var targets=new HashSet<string>(CI);
        var checkedDirs=new HashSet<string>(CI);
        foreach (var op in b.Ops) {
            if (checkedDirs.Add(op.Dir)) CheckFolders(op.Dir);
            if (undo) {
                // A journal is durable before the first move. Recover even after a process interruption.
                op.Current=null;
                foreach(string name in new [] {op.Old,op.Temp,op.New}) {
                    string candidate=op.PathOf(name);
                    if (ExistingName(candidate)!=name) continue;
                    string id;
                    try { id=Identify(candidate,op.Bytes); }
                    catch (InvalidDataException) { continue; } // A cycle can put another file here.
                    if (id!=op.Stamp) continue;
                    Check(op.Current==null,"Найдено несколько экземпляров файла. " + candidate);
                    op.Current=name;
                }
                Check(op.Current!=null,"Файл изменился или исчез. Восстановление остановлено. " + op.PathOf(op.Old));
            } else {
                string path=op.PathOf(op.Old);
                Check(ExistingName(path)==op.Old, "Файл отсутствует или изменилось имя. Обнови опись. " + path);
                op.Stamp=Identify(path,op.Bytes);
                op.Current=op.Old;
                op.Temp=".dn-"+Guid.NewGuid().ToString("N")+".tmp";
            }
            Check(sources.Add(op.PathOf(op.Current)) && targets.Add(op.PathOf(undo ? op.Old : op.New)),
                "Один путь участвует в нескольких операциях.");
        }
        foreach (var op in b.Ops) {
            string dest=op.PathOf(undo ? op.Old : op.New), temp=op.PathOf(op.Temp);
            Check(sources.Contains(dest) || ExistingName(dest)==null,"Имя уже занято. " + dest);
            Check(!targets.Contains(temp) && (op.Current==op.Temp || ExistingName(temp)==null),
                "Временное имя занято. " + temp);
        }
    }
    static void RunMoves(Batch batch, bool undo) {
        foreach (var op in batch.Ops) {
            string goal=undo ? op.Old : op.New;
            if (op.Current!=goal && op.Current!=op.Temp) MoveOne(op,op.Temp);
        }
        foreach (var op in batch.Ops) if (op.Current==op.Temp) MoveOne(op,undo ? op.Old : op.New);
        foreach (var op in batch.Ops) {
            string goal=undo ? op.Old : op.New, path=op.PathOf(goal);
            Check(ExistingName(path)==goal && Identify(path,op.Bytes)==op.Stamp,
                "Не удалось подтвердить результат. " + path);
        }
    }
    static void Describe(Batch b, bool undo) {
        Console.WriteLine("Меняем имена только в   " + b.Root);
        if(!undo) Console.WriteLine("Образец из таблицы      " + b.First);
        if (b.SizeOnly) Console.WriteLine("Сопоставление только по размеру. Расширения файлов сохраняются.");
        Console.WriteLine("Проверено операций {0}. Пропущено спорных, без пары и с конфликтами {1}.",b.Ops.Count,b.Skipped);
        for (int i=0;i<Math.Min(6,b.Ops.Count);i++) {
            Op op=b.Ops[i];
            Console.WriteLine("  {0} -> {1}",op.PathOf(op.Current),undo ? op.Old : op.New);
        }
        if (b.Ops.Count>6) Console.WriteLine("  Ещё " + Number(b.Ops.Count-6) + ". Полный список в CSV.");
    }
    static void Execute(string csv,string root,bool undo,bool apply,string previewHash=null) {
        string forwardJournal=csv+".undo", reverseJournal=csv+".reverse.undo";
        string journal=undo ? JournalFor(csv,root) : forwardJournal;
        string state=undo ? journal : csv+".plan";
        Check(File.Exists(state), undo ? "Нет журнала для отмены. " + state : "Файл плана должен лежать рядом с таблицей. " + state);
        bool archive=false;
        using (var locked = new FileStream(state,FileMode.Open,FileAccess.Read,FileShare.None)) {
            var b=undo ? Batch.Read(locked,true,root) : FromPlan(locked,csv,root);
            if (!undo) {
                Check(previewHash==null || b.ContentHash==previewHash,
                    "План изменился после просмотра. Сравни папки заново и проверь таблицу.");
                if(b.Reverse) journal=reverseJournal;
                Check(!File.Exists(journal),"В этой папке уже запускали переименование. Для возврата используй undo. Повторно файлы не изменены.");
                if (File.Exists(b.Reverse ? forwardJournal : reverseJournal))
                    Console.WriteLine("Другую папку уже переименовывали. Имена берутся из сохранённой таблицы.");
                foreach (var op in b.Ops) {
                    string from=op.PathOf(op.Old),to=op.PathOf(op.New);
                    Check(CI.Equals(b.First,b.Root) || !Under(op.Dir,b.First),
                        "Папки пересекаются. Выбери две отдельные папки, чтобы файлы образца не изменились.");
                    Check(!CI.Equals(from,csv) && !CI.Equals(from,state) && !CI.Equals(from,Executable),
                        "Служебный файл нельзя переименовать. "+from);
                    // Both journal names are reserved even when only one direction is applied.
                    Check(!CI.Equals(from,forwardJournal) && !CI.Equals(from,reverseJournal) &&
                          !CI.Equals(to,forwardJournal) && !CI.Equals(to,reverseJournal),
                        "Имя совпадает с журналом отмены. Сохрани таблицу вне сравниваемых папок.");
                }
            }
            Preflight(b,undo);
            Describe(b,undo);
            if (b.Ops.Count==0) { Console.WriteLine("Нет операций для выполнения."); return; }
            if (!apply) {
                Console.WriteLine("Проверка завершена. Файлы не изменены. Для выполнения добавь --apply.");
                return;
            }
            if (undo) {
                try { RunMoves(b,true); }
                catch (Exception ex) {
                    throw new IOException("Отмена не завершена. Журнал сохранён. Устрани причину и повтори undo. " + ex.Message,ex);
                }
                archive=true;
                Console.WriteLine("Исходные имена восстановлены. Проверено файлов " + b.Ops.Count + ".");
            } else {
                string tmp=journal+"."+Guid.NewGuid().ToString("N")+".tmp";
                try {
                    b.Write(tmp,true);
                    File.Move(tmp,journal);
                } finally { CleanTemp(tmp); }
                string undoCmd="DirNames.exe undo \""+csv+"\" "+QuoteFolder(root)+" --apply";
                Console.WriteLine("Команда отмены");
                Console.WriteLine("  " + undoCmd);
                Exception failure=null;
                using(var lockJournal=new FileStream(journal,FileMode.Open,FileAccess.Read,FileShare.None)) {
                    try { RunMoves(b,false); }
                    catch (Exception ex) {
                        failure=ex;
                        try { RunMoves(b,true); }
                        catch (Exception rollback) {
                            throw new IOException("Сбой переименования. " + ex.Message + "\nВозврат не завершён. " +
                                rollback.Message + "\nСохрани журнал и повтори после устранения причины\n  " + undoCmd,ex);
                        }
                    }
                }
                if (failure!=null) {
                    Archive(journal);
                    throw new IOException("Переименование прервано. Исходные имена восстановлены. " + failure.Message,failure);
                }
                Console.WriteLine("Переименовано и проверено файлов " + b.Ops.Count + ".");
            }
        }
        if (archive) Archive(journal);
    }
    static void Archive(string journal) {
        try { File.Move(journal,journal+"."+Guid.NewGuid().ToString("N").Substring(0,8)+".done"); }
        catch (Exception ex) {
            Console.Error.WriteLine("Файлы восстановлены. Не удалось перенести завершённый журнал в архив. " + ex.Message);
        }
    }
}
