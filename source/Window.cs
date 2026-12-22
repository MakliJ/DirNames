using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

internal static partial class DirNames {
    static void OpenWindow(string[] args) {
        new CompareWindow(args).Dialog.ShowDialog();
    }

    sealed partial class CompareWindow : Forms.IWin32Window {
        public readonly Window Dialog;
        public IntPtr Handle { get { return new WindowInteropHelper(Dialog).Handle; } }
        readonly TextBox sample, actual, query;
        readonly CheckBox only;
        readonly DataGrid table;
        readonly Grid choose, results;
        readonly DispatcherTimer timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(150) };
        Result data;
        bool busy, changed, recovery;
        string previousCsv, previousRoot;
        int previousCount, revision;
        T Part<T>(string name) where T:class { return (T)Dialog.FindName(name); }
        Button Btn(string name) { return Part<Button>(name); }
        TextBlock Text(string name) { return Part<TextBlock>(name); }
        static Visibility Show(bool on) { return on ? Visibility.Visible : Visibility.Collapsed; }

        public CompareWindow(string[] args) {
            using (var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("App.xaml")) {
                if (stream==null) throw new InvalidDataException("В программе нет ресурса App.xaml.");
                Dialog=(Window)XamlReader.Load(stream);
            }
            sample=Part<TextBox>("Sample"); actual=Part<TextBox>("Actual"); query=Part<TextBox>("Query");
            only=Part<CheckBox>("OnlyActions"); table=Part<DataGrid>("Table");
            choose=Part<Grid>("Choose"); results=Part<Grid>("Results");
            SetupInput(sample,"SampleHint","Source");
            SetupInput(actual,"ActualHint","Target");
            if (args!=null && args.Length>0) sample.Text=args[0];
            if (args!=null && args.Length>1) actual.Text=args[1];
            Btn("Swap").Click+=delegate { string t=sample.Text; sample.Text=actual.Text; actual.Text=t; };
            Btn("CompareButton").Click+=delegate { StartComparison(); };
            Btn("Change").Click+=delegate {
                if (data!=null) RunBatch(data.Csv,data.Root,data.Count,changed || recovery,false);
            };
            Btn("LastUndo").Click+=delegate { RunBatch(previousCsv,previousRoot,previousCount,true,true); };
            Btn("Back").Click+=delegate { GoBack(); };
            Btn("ShowCsv").Click+=delegate { OpenReport(false); };
            Btn("Reveal").Click+=delegate { OpenReport(true); };
            query.TextChanged+=delegate {
                Text("QueryHint").Visibility=Show(query.Text.Length==0);
                timer.Stop(); timer.Start();
            };
            timer.Tick+=delegate { timer.Stop(); Filter(); };
            SetupReview();
            Dialog.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e) { e.Cancel=busy; };
            Dialog.Loaded+=delegate { sample.Focus(); FindUndo(); };
        }
        void Alert(string text) {
            MessageBox.Show(Dialog,text,"Сравнение файлов",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
        static string Clean(string path) { return path.Trim().Trim('"'); }
        void SetInput(TextBox box,string[] paths) {
            if (paths==null || paths.Length==0) return;
            if (paths.Length>2) { Alert("Выбери один или два пути."); return; }
            if (paths.Length==2) { sample.Text=paths[0]; actual.Text=paths[1]; }
            else box.Text=paths[0];
            box.Focus(); box.CaretIndex=box.Text.Length;
        }
        void SetupInput(TextBox box,string hint,string prefix) {
            box.TextChanged+=delegate {
                Text(hint).Visibility=Show(box.Text.Length==0); box.ToolTip=box.Text;
            };
            box.PreviewDragOver+=delegate(object sender,DragEventArgs e) {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                e.Effects=DragDropEffects.Copy; e.Handled=true;
            };
            box.PreviewDrop+=delegate(object sender,DragEventArgs e) {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                e.Handled=true;
                try { SetInput(box,(string[])e.Data.GetData(DataFormats.FileDrop)); }
                catch (Exception ex) { Alert(ex.Message); }
            };
            box.PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
                if (e.Key!=Key.V || Keyboard.Modifiers!=ModifierKeys.Control) return;
                try {
                    if (!Clipboard.ContainsFileDropList()) return;
                    var source=Clipboard.GetFileDropList();
                    var paths=new string[source.Count]; source.CopyTo(paths,0);
                    e.Handled=true; SetInput(box,paths);
                } catch (Exception ex) { Alert(ex.Message); }
            };
            Btn(prefix+"Folder").Click+=delegate {
                try {
                    using (var picker=new Forms.FolderBrowserDialog()) {
                        picker.Description=box==sample ? "Папка с правильными именами" : "Папка, в которой нужно изменить имена";
                        picker.ShowNewFolderButton=false;
                        if (Directory.Exists(Clean(box.Text))) picker.SelectedPath=Clean(box.Text);
                        if (picker.ShowDialog(this)==Forms.DialogResult.OK) box.Text=picker.SelectedPath;
                    }
                } catch(Exception ex) { Alert(ex.Message); }
            };
            Btn(prefix+"File").Click+=delegate {
                try {
                    var picker=new Microsoft.Win32.OpenFileDialog {
                        Title=box==sample ? "Опись с правильными именами" : "Опись файлов второй папки",
                        Filter="Опись DIR (*.txt)|*.txt|Все файлы (*.*)|*.*",CheckFileExists=true
                    };
                    if (picker.ShowDialog(Dialog)==true) box.Text=picker.FileName;
                } catch(Exception ex) { Alert(ex.Message); }
            };
        }
        async void FindUndo() {
            int current=++revision;
            Btn("LastUndo").Visibility=Visibility.Collapsed;
            Text("Safe").Visibility=Visibility.Visible;
            try {
                string root=null; int count=0;
                string csv=await Task.Run(()=>LatestUndo(out root,out count));
                if (current!=revision || String.IsNullOrEmpty(csv) || count<=0) return;
                previousCsv=csv; previousRoot=root; previousCount=count;
                Btn("LastUndo").ToolTip=root;
                Btn("LastUndo").Visibility=Visibility.Visible;
                Text("Safe").Visibility=Visibility.Collapsed;
            } catch(Exception ex) {
                if (current==revision) { Text("Safe").Text="Не удалось прочитать журнал отмены."; Text("Safe").ToolTip=ex.Message; }
            }
        }
        void Working(string caption) {
            busy=caption!=null;
            choose.IsEnabled=results.IsEnabled=pairPanel.IsEnabled=!busy;
            Part<Border>("Busy").Visibility=Show(busy);
            Text("Activity").Text=caption;
        }
        async void StartComparison() {
            if (busy) return;
            try {
                string first=Clean(sample.Text), second=Clean(actual.Text);
                if (first.Length==0 || second.Length==0) {
                    Alert("Укажи оба пути. Вверху нужен образец, внизу — файлы для переименования.");
                    (first.Length==0 ? sample : actual).Focus(); return;
                }
                first=Path.GetFullPath(first); second=Path.GetFullPath(second);
                if (String.Equals(first.TrimEnd('\\'),second.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)) {
                    Alert("Указан один и тот же путь. Выбери второй каталог или другую опись."); return;
                }
                var rule=MatchOptions.Parse(Part<CheckBox>("IgnoreExtension").IsChecked==true,
                    Part<TextBox>("MinMB").Text,Part<TextBox>("DeltaPercent").Text);
                Working("Сравниваем файлы…");
                data=await Task.Run(delegate {
                    Directory.CreateDirectory(ReportDirectory);
                    return Compare(first,second,NewReportPath(),rule);
                });
                changed=false; recovery=false;
                choose.Visibility=Visibility.Collapsed; results.Visibility=Visibility.Visible;
                Resize(1380,792);
                table.ItemsSource=data.Rows;
                RefreshResults();
            } catch(Exception ex) { Alert(ex.Message); }
            finally { Working(null); }
        }
        void Resize(double width,double height) {
            if (Dialog.WindowState!=WindowState.Normal) return;
            Rect area=SystemParameters.WorkArea;
            double cx=Dialog.Left+Dialog.ActualWidth/2, cy=Dialog.Top+Dialog.ActualHeight/2;
            Dialog.Width=Math.Min(width,area.Width); Dialog.Height=Math.Min(height,area.Height);
            if (area.Contains(new Point(cx,cy))) {
                Dialog.Left=Math.Max(area.Left,Math.Min(cx-Dialog.Width/2,area.Right-Dialog.Width));
                Dialog.Top=Math.Max(area.Top,Math.Min(cy-Dialog.Height/2,area.Bottom-Dialog.Height));
            } else {
                Dialog.Left=cx-Dialog.Width/2; Dialog.Top=cy-Dialog.Height/2;
            }
        }
        void GoBack() {
            if (busy) return;
            timer.Stop(); query.Clear(); only.IsChecked=false; problems.IsChecked=false;
            table.ItemsSource=null; data=null;
            choose.Visibility=Visibility.Visible; results.Visibility=Visibility.Collapsed;
            Resize(844,568); FindUndo();
        }
        void RefreshResults() {
            Btn("ShowCsv").ToolTip=Btn("Reveal").ToolTip=data.Csv;
            Part<DockPanel>("ReviewBar").Visibility=Show(!changed && !recovery);
            Text("Summary").Text=(data.SizeOnly ? "Без учёта расширения. " : "С учётом расширения. ")+
                (data.Rule.MinimumMB.HasValue ? "Больше "+data.Rule.MinimumMB.Value.ToString(Ru)+" МБ. Исключено по размеру — "+data.Filtered+". " : "")+
                "Допуск — "+data.Rule.Tolerance.ToString(Ru)+"%. По допуску — "+data.Approximate+". Вручную — "+data.ManualCount+". "+
                "Размер не гарантирует совпадения содержимого."+
                (data.SkippedEntries>0 ? " Исключено при чтении — "+data.SkippedEntries+"." : "");
            Text("Count").Text=(recovery ? "Проверь журнал — " : changed ? "Переименовано — " : "К переименованию — ")+data.Count+" из "+data.Total;
            Text("Count").ToolTip=Text("Count").Text;
            Text("Where").Text=(changed ? "Папка с изменёнными именами   " : "Имена изменятся только в папке   ")+data.Root;
            Text("Where").ToolTip="Образец   "+data.First+"\nВторая папка   "+data.Root;
            table.Columns[0].Header=changed ? "Было" : "Сейчас";
            table.Columns[1].Header=changed ? "Стало" : "Новое имя";
            ((DataGridTextColumn)table.Columns[1]).Binding=new Binding(changed ? "After" : "Desired");
            Btn("Change").Content=changed || recovery ? "Вернуть прежние имена…" : "Переименовать…";
            Btn("Change").IsEnabled=data.Count>0;
            Text("Message").Text=recovery ? "Операция прервана. Можно восстановить имена по журналу." :
                changed ? "Показаны файлы выбранной папки. Пропущенные файлы сохранили свои имена." :
                data.Count==0 ? "Нет файлов, которым можно однозначно назначить новое имя." :
                "Фильтры влияют только на просмотр. Изменятся все строки с решением «Переименовать».";
            Filter();
        }
        static bool ContainsText(string value,string text) {
            return value!=null && value.IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0;
        }
        void Filter() {
            if (data==null) return;
            string term=query.Text.Trim();
            bool actions=only.IsChecked==true, issues=problems.IsChecked==true;
            var view=CollectionViewSource.GetDefaultView(data.Rows);
            view.Filter=delegate(object item) {
                var row=(ViewRow)item;
                if (changed && String.IsNullOrEmpty(row.OldName)) return false;
                if (issues && !row.Problem) return false;
                if (actions && row.State!="Переименовать" && row.State!="Переименован") return false;
                return term.Length==0 || ContainsText(row.OldName,term) || ContainsText(changed ? row.After : row.Desired,term) ||
                    ContainsText(row.ReferencePath,term) || ContainsText(row.Location,term) || ContainsText(row.State,term) ||
                    ContainsText(row.Method,term);
            };
            Text("Shown").Text="Строк   "+table.Items.Count+" из "+(changed ? data.Total : data.Rows.Count);
            ReviewSelection();
        }
        void OpenReport(bool reveal) {
            if (data==null || busy) return;
            try {
                if (!File.Exists(data.Csv)) throw new FileNotFoundException("Таблица не найдена. "+data.Csv);
                if (reveal) Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"/select,\""+data.Csv+"\"");
                else Process.Start(new ProcessStartInfo(data.Csv) { UseShellExecute=true });
            } catch (Exception ex) { Alert(ex.Message); }
        }
        async void RunBatch(string csv,string root,int count,bool undo,bool fromStart) {
            if (busy || String.IsNullOrEmpty(csv) || count<=0) return;
            string title=undo ? "Вернуть прежние имена?" : "Переименовать файлы?";
            string prompt=(undo ? "Файлов в журнале — " : "Файлов для переименования — ")+count+
                "\n\nПапка, в которой изменятся имена\n"+root+"\n\n"+
                (undo ? "Вернутся имена до переименования." : "Будет применён весь план, включая скрытые фильтром строки. Папки останутся на месте.");
            if (!undo) {
                if(data.Approximate+data.ManualCount>0)
                    prompt+="\n\nПо допуску — "+data.Approximate+". Вручную — "+data.ManualCount+".";
                prompt+="\n\nСодержимое может различаться. Каждый файл сохранит своё расширение.";
            }
            if (MessageBox.Show(Dialog,prompt,title,MessageBoxButton.OKCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel)!=MessageBoxResult.OK) return;
            try {
                Working(undo ? "Возвращаем прежние имена…" : "Проверяем и переименовываем файлы…");
                string previewHash=undo ? null : data.PlanHash;
                await Task.Run(()=>Execute(csv,root,undo,true,previewHash));
                if (fromStart) {
                    MessageBox.Show(Dialog,"Прежние имена восстановлены.\n"+root,"Отмена переименования",MessageBoxButton.OK,MessageBoxImage.Information);
                    FindUndo();
                } else {
                    changed=!undo; recovery=false;
                    foreach(var row in data.Rows) {
                        if (row.State=="Переименовать" || row.State=="Переименован") row.State=changed ? "Переименован" : "Переименовать";
                    }
                    RefreshResults();
                    if (undo) Text("Message").Text="Прежние имена восстановлены.";
                }
            } catch(Exception ex) {
                if (!fromStart && File.Exists(csv+".undo")) { recovery=true; RefreshResults(); }
                Alert(ex.Message);
            } finally { Working(null); }
        }
    }
}
