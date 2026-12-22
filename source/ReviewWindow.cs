using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

internal static partial class DirNames {
    sealed partial class CompareWindow {
        Grid pairPanel;
        CheckBox problems, outside;
        DataGrid pairTable;
        TextBox pairSearch;
        ViewRow anchor;
        List<Candidate> choices;

        static string NewReportPath() {
            string name="Пары "+DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,6)+".csv";
            return Path.Combine(ReportDirectory,name);
        }
        static bool CanEnter(TextBox box,string part) {
            if(String.IsNullOrEmpty(part)) return false;
            string text=box.Text.Remove(box.SelectionStart,box.SelectionLength).Insert(box.SelectionStart,part);
            return Regex.IsMatch(text,@"\A[0-9]*(?:[.,][0-9]*)?\z");
        }
        void Numeric(string name,string hint) {
            var box=Part<TextBox>(name);
            box.PreviewTextInput+=delegate(object sender,TextCompositionEventArgs e) { e.Handled=!CanEnter(box,e.Text); };
            box.PreviewKeyDown+=delegate(object sender,KeyEventArgs e) { if(e.Key==Key.Space) e.Handled=true; };
            DataObject.AddPastingHandler(box,delegate(object sender,DataObjectPastingEventArgs e) {
                var part=e.DataObject.GetData(DataFormats.UnicodeText) as string;
                if(!CanEnter(box,part)) e.CancelCommand();
            });
            box.TextChanged+=delegate { Text(hint).Visibility=Show(box.Text.Length==0); };
        }
        void SetupReview() {
            Numeric("MinMB","MinHint"); Numeric("DeltaPercent","DeltaHint");
            pairPanel=Part<Grid>("PairPanel"); problems=Part<CheckBox>("OnlyProblems");
            outside=Part<CheckBox>("Outside"); pairTable=Part<DataGrid>("PairTable");
            pairSearch=Part<TextBox>("PairSearch");
            only.Checked+=delegate { problems.IsChecked=false; Filter(); };
            problems.Checked+=delegate { only.IsChecked=false; Filter(); };
            only.Unchecked+=delegate { Filter(); }; problems.Unchecked+=delegate { Filter(); };
            table.SelectionChanged+=delegate { ReviewSelection(); };
            table.MouseDoubleClick+=delegate(object sender,MouseButtonEventArgs e) {
                if(ItemsControl.ContainerFromElement(table,e.OriginalSource as DependencyObject) is DataGridRow &&
                   Btn("Pick").IsEnabled) OpenPicker();
            };
            Btn("Pick").Click+=delegate { OpenPicker(); };
            Btn("PairCancel").Click+=delegate { ClosePicker(); };
            Btn("Split").Click+=delegate { Edit(Decision.Split); };
            Btn("Skip").Click+=delegate {
                var row=table.SelectedItem as ViewRow;
                if(row!=null) Edit(row.Skipped ? Decision.Restore : Decision.Skip);
            };
            Btn("PairApply").Click+=delegate { Edit(Decision.Pair); };
            pairTable.SelectionChanged+=delegate { PreviewChoice(); };
            pairSearch.TextChanged+=delegate { Text("PairHint").Visibility=Show(pairSearch.Text.Length==0); FilterChoices(); };
            outside.Checked+=delegate { FilterChoices(); };
            outside.Unchecked+=delegate { FilterChoices(); };
            Dialog.PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
                if(e.Key==Key.Escape && pairPanel.IsVisible && !busy) { ClosePicker(); e.Handled=true; }
            };
        }
        void ReviewSelection() {
            var row=table.SelectedItem as ViewRow;
            bool selected=row!=null && !changed && !recovery;
            bool pair=selected && row.B!=null && row.A!=null;
            Btn("Pick").IsEnabled=selected && !pair && !row.Skipped;
            Btn("Split").Visibility=Show(pair && !row.Skipped);
            Btn("Skip").IsEnabled=selected;
            Btn("Skip").Content=selected && row.Skipped ? "Вернуть в работу" : "Пропустить";
            Text("ReviewHint").Text=!selected ?
                (problems.IsChecked==true && table.Items.Count==0 ? "Нет проблемных строк по текущему фильтру." :
                 "Выбери строку без пары или дважды щёлкни по ней, чтобы найти вариант.") :
                row.Skipped ? "Строка пропущена. Верни её в работу, чтобы изменить решение." :
                pair ? "Для другого выбора разъедини пару. «Пропустить» исключит её из переименования." :
                row.B==null ? "Выбери файл, которому дать это имя, или пропусти строку." :
                "Выбери образец для этого файла или пропусти строку.";
        }
        async void OpenPicker() {
            if(busy || changed || recovery || !Btn("Pick").IsEnabled) return;
            var row=table.SelectedItem as ViewRow;
            if(row==null) return;
            try {
                Working("Ищем свободные варианты…");
                var available=await Task.Run(()=>Candidates(data,row));
                anchor=row;
                Text("PairTitle").Text=row.B==null ? "Какому файлу дать это имя?" : "Какой образец использовать?";
                Item item=row.B??row.A;
                Text("PairAnchor").Text=item.PathName+"   ·   "+item.Bytes.ToString("N0",Ru)+" байт";
                Text("PairAnchor").ToolTip=item.PathName;
                Text("PairInfo").Text="Свободные файлы "+(data.SizeOnly ? "любых расширений" : "с таким же расширением")+
                    ". Допуск — "+data.Rule.Tolerance.ToString(Ru)+"% от размера образца. Расширение файла сохранится.";
                pairTable.Columns[0].Header=row.B==null ? "Сейчас" : "В образце";
                pairSearch.Clear(); outside.IsChecked=false;
                choices=available;
                pairTable.ItemsSource=choices;
                results.Visibility=Visibility.Collapsed; pairPanel.Visibility=Visibility.Visible;
                FilterChoices();
            } catch(Exception ex) { Alert(ex.Message); }
            finally { Working(null); }
            pairSearch.Focus();
        }
        void ClosePicker() {
            pairPanel.Visibility=Visibility.Collapsed; results.Visibility=Visibility.Visible;
            pairTable.ItemsSource=null; choices=null; anchor=null;
            table.Focus();
        }
        void FilterChoices() {
            if(choices==null) return;
            string q=pairSearch.Text.Trim();
            bool all=outside.IsChecked==true;
            pairTable.SelectedItem=null;
            CollectionViewSource.GetDefaultView(choices).Filter=delegate(object value) {
                var c=(Candidate)value;
                return (all || c.Within) && (q.Length==0 || ContainsText(c.Name,q) || ContainsText(c.Folder,q));
            };
            int count=pairTable.Items.Count;
            Text("PairCount").Text="Вариантов   "+count;
            Text("NoChoices").Visibility=Show(count==0);
            Text("NoChoices").Text=choices.Count==0 ?
                "Свободных вариантов нет. Проверь настройки или разъедини занятую пару в таблице." :
                q.Length!=0 ? "По запросу ничего не найдено." :
                "В пределах допуска нет свободных вариантов. Можно показать и другие размеры.";
            PreviewChoice();
        }
        void PreviewChoice() {
            var c=pairTable.SelectedItem as Candidate;
            Btn("PairApply").IsEnabled=c!=null;
            Text("PairPreview").Text=c==null ? "Выбери вариант. На этом шаге файлы не изменятся." :
                c.B.Name+"  →  "+c.Proposed+(c.Within ? "" : "   ·   Выбор за пределами допуска");
        }
        async void Edit(Decision action) {
            if(busy || data==null || changed || recovery) return;
            bool pairing=action==Decision.Pair;
            var row=pairing ? anchor : table.SelectedItem as ViewRow;
            var selected=pairing ? pairTable.SelectedItem as Candidate : null;
            if(row==null || (pairing && selected==null)) return;
            if(pairing && !selected.Within) {
                if(outside.IsChecked!=true) return;
                string delta=selected.Delta.HasValue ? selected.Delta.Value.ToString(Ru)+"%" : "не определена (образец пустой)";
                if(MessageBox.Show(Dialog,"Разница "+delta+" выходит за пределы допуска "+data.Rule.Tolerance.ToString(Ru)+
                    "%.\n\n"+selected.B.Name+"  →  "+selected.Proposed+"\n\nСвязать файлы вручную?",
                    "Вне допуска",MessageBoxButton.OKCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel)!=MessageBoxResult.OK) return;
            }
            try {
                int position=table.SelectedIndex;
                var sorting=new List<System.ComponentModel.SortDescription>(table.Items.SortDescriptions);
                Working("Обновляем таблицу и проверяем имена…");
                Result next=await Task.Run(()=>Revise(data,action,row,selected));
                if(pairing) ClosePicker();
                data=next; table.ItemsSource=data.Rows;
                foreach(var sort in sorting) {
                    table.Items.SortDescriptions.Add(sort);
                    foreach(var column in table.Columns)
                        if(column.SortMemberPath==sort.PropertyName) column.SortDirection=sort.Direction;
                }
                RefreshResults();
                if(position>=0 && table.Items.Count>0) table.ScrollIntoView(table.Items[Math.Min(position,table.Items.Count-1)]);
                if(pairing) {
                    var linked=data.Rows.Find(x=>x.B==selected.B);
                    if(linked!=null) {
                        Text("ReviewHint").Text="Выбор сохранён. "+linked.OldName+"  →  "+
                            (linked.Desired.Length==0 ? linked.State : linked.Desired);
                        if(linked.Problem && table.Items.Contains(linked)) { table.SelectedItem=linked; table.ScrollIntoView(linked); }
                    }
                }
            } catch(Exception ex) { Alert(ex.Message); }
            finally { Working(null); }
        }
    }
}
