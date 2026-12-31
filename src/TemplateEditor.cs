using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Microsoft.Win32;

namespace DailyNote
{
    internal sealed class TemplateEditor
    {
        internal readonly Window View;
        internal readonly LayoutBook Book;
        internal Action<string> CopyText = text => Clipboard.SetText(text, TextDataFormat.UnicodeText);
        readonly ComboBox list, empty, lists;
        readonly TextBox title, pattern, preview;
        readonly string[] fields;
        readonly bool sample;
        readonly string blocked;
        readonly DateTime date, first;
        readonly string path;
        Layout chosen;
        bool changing, dirty, removed;

        T Part<T>(string name) where T : class { return (T)View.FindName(name); }
        Button Btn(string name) { return Part<Button>(name); }
        TextBlock Label(string name) { return Part<TextBlock>(name); }

        internal TemplateEditor(LayoutBook source, string[] values, string reason, DateTime reportDate, string location, DateTime? start = null)
        {
            Book = new LayoutBook { Weekly = source.Weekly, Selected = source.Selected, Custom = source.Custom.ToList(), Unreadable = source.Unreadable };
            date = reportDate;
            first = start ?? reportDate;
            path = location;
            blocked = reason;
            sample = values.All(String.IsNullOrWhiteSpace);
            fields = sample ? new[] { "整理客户回访记录，更新了常见问题清单。", "核对未回复的问题，跟进负责人反馈。", "请运营同事确认下周活动时间。" } : values;
            View = (Window)XamlReader.Parse(Assets.Read("Templates.xaml").Replace("日报模板", source.Weekly ? "周报模板" : "日报模板"));
            var area = SystemParameters.WorkArea;
            View.MinHeight = Math.Min(View.MinHeight, area.Height - 12);
            View.MinWidth = Math.Min(View.MinWidth, area.Width - 12);
            View.Width = Math.Min(View.Width, area.Width - 12);
            View.Height = Math.Min(View.Height, area.Height - 12);
            title = Part<TextBox>("TitleBox");
            pattern = Part<TextBox>("Pattern");
            preview = Part<TextBox>("Preview");
            list = Part<ComboBox>("List");
            empty = Part<ComboBox>("Empty");
            lists = Part<ComboBox>("Lists");
            lists.ItemsSource = Layout.Lists;
            Label("Kind").Text = sample ? "示例内容" : "当前草稿";
            foreach (string token in Book.Weekly ? Layout.WeekTokens : Layout.Tokens)
            {
                string tag = Layout.Tag(token);
                var button = new Button { Content = token, Margin = new Thickness(0, 0, 6, 7), Padding = new Thickness(9, 5, 9, 5), FontSize = 12, ToolTip = tag };
                button.Click += delegate {
                    if (pattern.Text.Length - pattern.SelectionLength + tag.Length > pattern.MaxLength) return;
                    int at = pattern.SelectionStart;
                    pattern.SelectedText = tag;
                    pattern.Focus();
                    pattern.Select(at + tag.Length, 0);
                };
                Part<WrapPanel>("Tokens").Children.Add(button);
            }
            empty.ItemsSource = new[] { "留空", "无", "—", "待补充" };
            list.SelectionChanged += delegate {
                if (changing || list.SelectedIndex < 0) return;
                if (dirty && !Discard()) {
                    changing = true;
                    list.SelectedItem = chosen.Name;
                    changing = false;
                    return;
                }
                Load(Book.Options.First(x => x.Name == (string)list.SelectedItem));
            };
            title.TextChanged += delegate { if (!changing) { dirty = true; Update(); } };
            pattern.TextChanged += delegate { Change(); };
            empty.SelectionChanged += delegate { Change(); };
            lists.SelectionChanged += delegate { Change(); };
            Btn("Clone").Click += delegate { Clone(); };
            Btn("Remove").Click += delegate {
                if (MessageBox.Show(View, "确定删除本机模板“" + chosen.Name + "”？保存并使用后生效。", "删除模板",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                Book.Custom.Remove(chosen);
                removed = true;
                Book.Selected = "通用三栏";
                Reload();
                Label("Hint").Text = "删除将在保存后生效，取消可保留原模板。";
            };
            Btn("Apply").Click += delegate {
                if (Book.Unreadable && MessageBox.Show(View, "原模板文件无法读取，继续将覆盖它。建议先备份 templates.json。是否继续？", "模板恢复",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                if (Commit()) View.DialogResult = true;
            };
            Btn("CopyPreview").Click += delegate {
                if (!Btn("CopyPreview").IsEnabled) return;
                try {
                    CopyText(preview.Text);
                    Label("Hint").Text = "已复制预览。保存模板后可在主界面重复使用。";
                } catch { Label("Hint").Text = "剪贴板正忙，请稍后重试。"; }
            };
            Btn("Export").Click += delegate {
                var dialog = new SaveFileDialog { FileName = (Book.Weekly ? "周报成稿-" : "日报成稿-") + date.ToString("yyyy-MM-dd") + ".txt", Filter = "文本文件 (*.txt)|*.txt", DefaultExt = ".txt" };
                if (dialog.ShowDialog(View) != true) return;
                try {
                    Preferences.AtomicText(dialog.FileName, Current().Render(fields, date, first), true);
                    Label("Hint").Text = "已导出成稿。点击「保存并使用」可保留模板。";
                } catch { Label("Hint").Text = "无法导出，请检查路径及写入权限。"; }
            };
            View.Closing += (o, e) => {
                if (View.DialogResult != true && (dirty || removed))
                    e.Cancel = MessageBox.Show(View, "放弃本次模板修改？", "未保存的修改", MessageBoxButton.YesNo,
                        MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes;
            };
            View.ContentRendered += delegate { pattern.Focus(); pattern.CaretIndex = pattern.Text.Length; pattern.ScrollToHome(); };
            var canvas = (Grid)View.Content;
            canvas.SizeChanged += delegate {
                bool small = canvas.ActualHeight < 575;
                var root = (Grid)View.Content;
                root.RowDefinitions[0].Height = new GridLength(small ? 50 : 74);
                root.RowDefinitions[1].Height = new GridLength(small ? 57 : 72);
                root.RowDefinitions[3].Height = new GridLength(small ? 56 : 74);
                Label("Summary").Visibility = small ? Visibility.Collapsed : Visibility.Visible;
                Part<Border>("Left").Padding = Part<Border>("Right").Padding = new Thickness(small ? 12 : 18);
            };
            Reload();
        }

        bool Discard()
        {
            return MessageBox.Show(View, "切换模板会丢弃本次未保存的编辑。继续吗？", "切换模板",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        }
        void Reload()
        {
            changing = true;
            list.ItemsSource = Book.Options.Select(x => x.Name).ToArray();
            list.SelectedItem = Book.Selected;
            changing = false;
            Load(Book.Active);
        }
        void Load(Layout item)
        {
            changing = true;
            chosen = item;
            title.Text = item.Name;
            pattern.Text = item.Pattern;
            empty.SelectedIndex = Array.IndexOf(Layout.Gaps, item.Empty);
            lists.SelectedIndex = item.ListStyle;
            dirty = false;
            changing = false;
            Update();
        }
        void Clone()
        {
            int n = 1;
            string name = "我的模板";
            while (Book.Options.Any(x => x.Name == name) || name == title.Text) name = "我的模板 " + (++n);
            changing = true;
            title.Text = name;
            changing = false;
            dirty = true;
            title.Focus();
            title.SelectAll();
            Update();
        }
        void Change()
        {
            if (changing) return;
            if (title.Text == chosen.Name && !Book.Custom.Contains(chosen)) {
                int position = pattern.SelectionStart;
                Clone();
                pattern.Focus();
                pattern.Select(position, 0);
            }
            dirty = true;
            Update();
        }
        Layout Current()
        {
            if (!dirty) return chosen;
            string name = title.Text.Trim();
            LayoutBook.CheckName(name, Book.Weekly);
            if (name != chosen.Name && Book.Custom.Any(x => String.Equals(name, x.Name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("名称已存在，请改名或直接选择该模板。");
            return new Layout { Weekly = Book.Weekly, Name = name, Pattern = pattern.Text, Empty = Layout.Gaps[empty.SelectedIndex], ListStyle = lists.SelectedIndex };
        }
        void Update()
        {
            Btn("Remove").IsEnabled = Book.Custom.Contains(chosen) && title.Text.Trim() == chosen.Name;
            Btn("CopyPreview").IsEnabled = Btn("Export").IsEnabled = Btn("Apply").IsEnabled = false;
            Label("Hint").Text = "模板保存在本机，复制全文时自动套用。";
            try {
                var layout = Current();
                string text = layout.Render(fields, date, first);
                preview.IsEnabled = String.IsNullOrEmpty(blocked);
                preview.Text = preview.IsEnabled ? text : blocked;
                string omitted = sample ? "" : layout.Missing(fields);
                bool useful = sample || layout.HasBody(fields);
                Label("Tip").Foreground = App.Color(omitted != "" || !String.IsNullOrEmpty(blocked) ? "#99500F" : "#657794");
                Label("Tip").Text = !String.IsNullOrEmpty(blocked) ? blocked :
                    omitted.Length > 0 ? "成稿未包含 " + omitted :
                    layout.Automatic ? "通用三栏自动略过空栏。编辑后会生成固定格式的副本。" :
                    "标题、顺序和换行将按左侧格式保留。";
                Label("Hint").Text = Book.Unreadable ? "原模板文件读取失败，已暂时使用默认格式。" :
                    dirty && layout.Name != chosen.Name ? "将另存为新模板，原模板保持不变。" :
                    sample ? "当前为示例预览。填写草稿后可以导出成稿。" : "复制全文将使用此格式。逐栏复制只取正文。";
                Btn("Apply").IsEnabled = true;
                Btn("CopyPreview").IsEnabled = Btn("Export").IsEnabled = useful && !sample && String.IsNullOrEmpty(blocked);
            } catch (InvalidDataException ex) {
                preview.Text = "";
                Label("Tip").Foreground = App.Color("#B83227");
                Label("Tip").Text = ex.Message;
            }
        }
        internal bool Commit()
        {
            try {
                var layout = Current();
                layout.Render(fields, date, first);
                var next = new LayoutBook { Weekly = Book.Weekly, Selected = layout.Name, Custom = Book.Custom.ToList() };
                if (dirty) {
                    if (layout.Name == chosen.Name) next.Custom[next.Custom.IndexOf(chosen)] = layout;
                    else next.Custom.Add(layout);
                }
                next.Write(path);
                Book.Selected = next.Selected;
                Book.Custom = next.Custom;
                Book.Unreadable = false;
                chosen = Book.Active;
                dirty = removed = false;
                return true;
            } catch (InvalidDataException ex) { Label("Tip").Text = ex.Message; }
              catch { Label("Tip").Text = "保存失败，请检查本机模板目录的写入权限。"; }
            return false;
        }
    }
}
