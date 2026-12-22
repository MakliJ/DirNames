// DirNames 1.4. Windows, .NET Framework 4.x.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Reflection;
[assembly: AssemblyTitle("DirNames")]
[assembly: AssemblyVersion("1.4.0.0")]

internal static partial class DirNames {
    static readonly StringComparer CI = StringComparer.OrdinalIgnoreCase;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    static readonly char[] InvalidChars = Path.GetInvalidFileNameChars();
    static readonly Regex Device = new Regex(@"^(?:con|prn|aux|nul|conin\$|conout\$|(?:com|lpt)[0-9¹²³]) *(?:\.|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static void Check(bool ok, string error) {
        if (!ok) throw new InvalidDataException(error);
    }
    static string Number(long n) { return n.ToString(Inv); }
    static string WithSlash(string p) { return p.EndsWith("\\", StringComparison.Ordinal) ? p : p + "\\"; }
    static string Join(string parent, string leaf) { return WithSlash(parent) + leaf; }
    static bool Under(string path, string folder) {
        return CI.Equals(path,folder) || path.StartsWith(WithSlash(folder),StringComparison.OrdinalIgnoreCase);
    }
    static bool ValidLeaf(string s) {
        return s.Length > 0 && s.Length <= 255 && s.IndexOfAny(InvalidChars) < 0 &&
            !s.EndsWith(".",StringComparison.Ordinal) && !s.EndsWith(" ",StringComparison.Ordinal) &&
            s.IndexOf('\uFFFD') < 0 && !Device.IsMatch(s);
    }
    static void Leaf(string s) {
        Check(ValidLeaf(s),
            "Недопустимое или искажённое имя «" + s + "». Повтори выгрузку через cmd /u.");
    }
    // Validate components before touching the filesystem. Preserve initial spaces in a leaf.
    static string Folder(string p) {
        if (p.EndsWith("\\", StringComparison.Ordinal)) p = p.Substring(0,p.Length - 1);
        bool drive = p.Length >= 2 && ((p[0] >= 'a' && p[0] <= 'z') || (p[0] >= 'A' && p[0] <= 'Z')) &&
            p[1] == ':' && (p.Length == 2 || p[2] == '\\');
        bool unc = p.StartsWith(@"\\",StringComparison.Ordinal) && p.IndexOf('\\',2) > 2;
        Check(drive || unc, "Нужен абсолютный путь к папке. Получено «" + p + "».");
        if (drive && p.Length == 2) return p + "\\";
        foreach (string part in p.Substring(drive ? 3 : 2).Split('\\')) Leaf(part);
        return p;
    }
    static string Extension(string name) {
        int i = name.LastIndexOf('.');
        return i <= 0 ? "" : name.Substring(i);
    }
    static string NameWithOwnExtension(string reference, string current) {
        int i=reference.LastIndexOf('.');
        return (i<=0 ? reference : reference.Substring(0,i)) + Extension(current);
    }
    static void Help() {
        Console.WriteLine(@"DirNames 1.4    Restore filenames / Восстановление имён файлов

  DirNames.exe match  ""C:\Example\Original"" ""C:\Example\Recovered"" ""pairs.csv""
                      [--ignore-extension] [--min-mb N] [--delta-percent P]
  DirNames.exe rename ""pairs.csv"" ""C:\Example\Recovered"" [--apply]
  DirNames.exe undo   ""pairs.csv"" ""C:\Example\Recovered"" [--apply]
  DirNames.exe --license    Show the MIT license / Показать лицензию MIT

Replace the example paths with your own. Match two folders or DIR /N /C /S listings.
By default, match by exact size and extension. Add --ignore-extension to match by size
alone. Files always keep their own extensions. Review the pairs before applying.
--min-mb 10 skips files up to and including 10 MB on both sides (1 MB = 1,048,576 bytes).
--delta-percent 1 allows up to 1% of the reference size after exact matches.
The last path selects the folder to change. Omit --apply for a preview.
Names come from the other side of the saved comparison. Double-click to open the GUI.

Замени пути из примера своими.
Для match укажи две папки или списки TXT из DIR /N /C /S.
По умолчанию сравниваются размер и расширение. Добавь к match флаг --ignore-extension,
чтобы сравнить только размер. Файлы сохранят свои расширения. Проверь пары.
--min-mb 10 исключит файлы до 10 МБ включительно с обеих сторон (1 МБ = 1 048 576 байт).
--delta-percent 1 допустит разницу до 1% от размера образца после точного подбора.
Для rename укажи ту из двух папок, где нужно изменить имена.
Имена возьмутся из другой колонки таблицы. Без --apply файлы не меняются.
Двойной щелчок по DirNames.exe открывает окно выбора папок.");
    }
    [STAThread]
    static int Main(string[] args) {
        try {
#if WINDOWS_UI
            if (args.Length==0 || (args.Length<=2 && (Directory.Exists(args[0]) || File.Exists(args[0])))) {
                if (OnlyOurConsole()) HideMyConsole();
                InWindow=true;
                Console.SetOut(TextWriter.Null);
                OpenWindow(args);
                return 0;
            }
#endif
            if (Console.IsOutputRedirected) Console.OutputEncoding = new UTF8Encoding(false);
            if (args.Length == 0 || args[0] == "--help" || args[0] == "/?") { Help(); return 0; }
            if (args.Length == 1 && args[0] == "--license") {
                using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("LICENSE"), Utf8))
                    Console.Write(reader.ReadToEnd());
                return 0;
            }
            string action = args[0].ToLowerInvariant();
            if (action == "match" && args.Length>=3) {
                string output;
                MatchOptions options=MatchOptions.Command(args,out output);
                string path = Path.GetFullPath(output);
                Check(CI.Equals(Path.GetExtension(path), ".csv"), "Для таблицы укажи имя с расширением .csv.");
                Compare(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), path, options);
                return 0;
            }
            if ((action == "rename" || action == "undo") &&
                (args.Length == 3 || (args.Length == 4 && args[3] == "--apply"))) {
                string folder = args[2].Replace('/','\\');
                Check(folder.Length > 2, @"Для корня диска укажи полный путь, например D:\");
                Execute(Path.GetFullPath(args[1]), Folder(folder), action == "undo", args.Length == 4);
                return 0;
            }
            Help();
            return 2;
        } catch (Exception ex) {
#if WINDOWS_UI
            if (InWindow) System.Windows.MessageBox.Show(ex.GetBaseException().Message,"Сравнение файлов");
#endif
            Console.Error.WriteLine("Ошибка. " + ex.Message);
            return 1;
        }
    }

    sealed class Item {
        public string Dir, Name;
        public long Bytes;
        public string PathName { get { return Join(Dir, Name); } }
    }
    sealed class Listing {
        public string Root;
        public long Total;
        public readonly List<Item> Files = new List<Item>();
        public readonly HashSet<string> Dirs = new HashSet<string>(CI);
        public readonly HashSet<string> FilteredNames = new HashSet<string>(CI);
    }
    const RegexOptions Opt = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Compiled;
    static readonly Regex DirectoryLine = new Regex(@"^\s*(?:Содержимое папки|Directory of)\s+(.+)$", Opt);
    static readonly Regex SummaryLine = new Regex(@"^\s*(?:Всего файлов|Total Files Listed)\s*:\s*$", Opt);
    static readonly Regex TimeStamp = new Regex(@"^\s*[0-9]{1,4}[./\-][0-9]{1,2}[./\-][0-9]{1,4}\s+[0-9]{1,2}:[0-9]{2}(?::[0-9]{2})?(?:\s?[ap]m)?(?=\s)", Opt);
    const string Digits = @"[0-9](?:[0-9.,'\u00a0\u202f\u2009 ]*[0-9])?";
    static readonly Regex Totals = new Regex(@"^\s*(" + Digits + @")\s+(?:файл(?:ов|а)?|files?|file\(s\))\s+(" +
        Digits + @")\s+(?:байт(?:а|ов)?|bytes?)\s*$", Opt);
    static readonly Regex ByteField = new Regex(@"^(?:[0-9]+|[0-9]{1,3}(?:[.,'\u00a0\u202f\u2009 ][0-9]{3})+)$", Opt);
    static readonly Regex SplitSize = new Regex(@"^\s*([0-9]+(?:[.,'\u00a0\u202f\u2009][0-9]{3})*) (.+)$", Opt);
    static long Size(string raw) {
        long n = 0;
        Check(ByteField.IsMatch(raw), "Неверная запись числа «" + raw + "».");
        checked {
            foreach (char c in raw) if (c >= '0' && c <= '9') n = n * 10 + (c - '0');
        }
        return n;
    }
    static Item ParseFile(string line, int start, string dir) {
        string fields = line.Substring(start);
        string trimmed = fields.TrimStart();
        if (trimmed.StartsWith("<",StringComparison.Ordinal) && trimmed.IndexOf('>') > 0) {
            if (trimmed.StartsWith("<DIR>",StringComparison.OrdinalIgnoreCase) && trimmed.EndsWith(".",StringComparison.Ordinal)) {
                string trailing=trimmed.EndsWith("..",StringComparison.Ordinal) ? ".." : ".";
                Check(fields.Length==19+trailing.Length && fields.Substring(19)==trailing,
                    "Обнаружены дополнительные столбцы DIR. Очисти DIRCMD и повтори без /X и /Q.");
            }
            return null;
        }
        string size, name;
        // DIR /N reserves 17 places for the byte count, plus a space on each side.
        // This position disambiguates a space as a thousands separator vs a space in a name.
        if (fields.Length > 19 && fields[18] == ' ' && ByteField.IsMatch(fields.Substring(0,18).TrimStart())) {
            size = fields.Substring(0,18).TrimStart();
            name = fields.Substring(19);
        } else {
            Match m = SplitSize.Match(fields);
            Check(m.Success, "Не удалось отделить размер от имени файла.");
            size = m.Groups[1].Value;
            name = m.Groups[2].Value;
        }
        Leaf(name);
        return new Item { Dir=dir, Name=name, Bytes=Size(size) };
    }
    static Encoding Detect(FileStream file) {
        byte[] b = new byte[65536];
        int n = file.Read(b,0,b.Length);
        file.Position = 0;
        Check(n >= 4, "Пустая или слишком короткая опись.");
        if (b[0]==255 && b[1]==254) return new UnicodeEncoding(false,true,true);
        if (b[0]==254 && b[1]==255) return new UnicodeEncoding(true,true,true);
        if (b[0]==239 && b[1]==187 && b[2]==191) return new UTF8Encoding(true,true);
        // CMD /U emits UTF-16LE without a BOM. In a Russian heading the second character is Cyrillic.
        for (int i=0;i<n-1;i+=2) {
            if (b[i]==10 && b[i+1]==0) return new UnicodeEncoding(false,false,true);
            if (b[i]==0 && b[i+1]==10) return new UnicodeEncoding(true,false,true);
        }
        // A stream may start with thousands of ASCII bytes. Fall back only if UTF-8 is invalid.
        return Utf8;
    }
    static Encoding Legacy(FileStream file) {
        file.Position=0;
        byte[] b = new byte[65536];
        int n = file.Read(b,0,b.Length);
        file.Position=0;
        Encoding win = Encoding.GetEncoding(1251);
        string s = win.GetString(b,0,n);
        if (s.IndexOf("Содержимое папки",StringComparison.OrdinalIgnoreCase) >= 0 ||
            Regex.IsMatch(s,@"(?im)^\s*[0-9,.' \u00a0]+\s+(?:File\(s\)|Dir\(s\))\s+[0-9]+\u00a0[0-9]{3}")) return win;
        return Encoding.GetEncoding(866);
    }
    static Listing Load(string path, int side) {
        try {
            using (var file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                var enc = Detect(file);
                Listing data;
                try { data = ReadListing(file,enc); }
                catch (DecoderFallbackException) {
                    if (enc != Utf8) throw;
                    enc = Legacy(file);
                    data = ReadListing(file,enc);
                }
                Console.WriteLine("Опись {0}   {1}   {2} файлов, {3} байт   {4}",side,data.Root,data.Files.Count,data.Total,enc.WebName);
                return data;
            }
        } catch (Exception ex) {
            throw new InvalidDataException("Опись " + side + " («" + path + "»). " + ex.Message,ex);
        }
    }
    static Listing ReadListing(Stream file, Encoding enc) {
        var data = new Listing();
        string dir = null;
        int row = 0, count = 0;
        long bytes = 0;
        bool summary = false, done = false;
        var seen = new HashSet<string>(CI);
        try {
            using (var reader = new StreamReader(file,enc,false,65536,true)) {
                string line;
                while ((line = reader.ReadLine()) != null) {
                    row++;
                    if (String.IsNullOrWhiteSpace(line)) continue;
                    Match m = DirectoryLine.Match(line);
                    if (m.Success) {
                        Check(dir==null && !summary, "Нет итога предыдущей папки или объединены несколько описей.");
                        dir = Folder(m.Groups[1].Value);
                        if (data.Root==null) data.Root=dir;
                        Check(Under(dir,data.Root), "Папка выходит за пределы корня описи.");
                        Check(data.Dirs.Add(dir), "Папка указана дважды. " + dir);
                        bytes = 0;
                        count = 0;
                        continue;
                    }
                    if (SummaryLine.IsMatch(line)) {
                        Check(data.Root!=null && dir==null && !summary, "Неверный итог описи.");
                        summary=true;
                        continue;
                    }
                    m = TimeStamp.Match(line);
                    if (m.Success) {
                        Check(dir!=null && !summary, "Нет заголовка папки.");
                        Item f = ParseFile(line,m.Length,dir);
                        if (f==null) continue;
                        Check(seen.Add(f.PathName),"Путь встречается дважды. " + f.PathName);
                        data.Files.Add(f);
                        checked { bytes+=f.Bytes; count++; data.Total+=f.Bytes; }
                        continue;
                    }
                    m = Totals.Match(line);
                    if (m.Success) {
                        Check((dir!=null || summary) && !done, "Лишний итог файлов.");
                        long k=Size(m.Groups[1].Value), total=Size(m.Groups[2].Value);
                        Check(k==(summary ? data.Files.Count : count) && total==(summary ? data.Total : bytes),
                            "Число файлов или размер расходятся с итогом DIR. Проверь полноту описи.");
                        if (summary) done=true;
                        else dir=null;
                        continue;
                    }
                    if (dir != null || (summary && !done)) throw new InvalidDataException("Неизвестный формат строки DIR.");
                }
                Check(done && dir==null, "Нужна полная опись DIR /N /C /S с итогом. Поддерживаются русский и английский вывод cmd.");
            }
        } catch (DecoderFallbackException) { throw; }
          catch (Exception e) { throw new InvalidDataException("Строка " + row + ". " + e.Message,e); }
        return data;
    }
}
