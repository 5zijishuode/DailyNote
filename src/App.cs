using System;
using System.Linq;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Threading;
using System.Threading.Tasks;
using System.Globalization;
using System.Collections.Generic;
using Microsoft.Win32;

namespace DailyNote
{
    internal class VersionState
    {
        public string Notes, Source, PlanQuote, HelpQuote, Tip;
        public string[] Values;
        public bool Pending, Copied, Example;
        public List<ImportItem> Sources;
    }

    internal class App
    {
        internal Window MainWindow;
        internal LayoutBook Layouts = LayoutBook.Read(LayoutBook.Location);
        internal Window Small;
        readonly TextBox notes;
        readonly TextBox[] fields = new TextBox[3];
        readonly Button[] copies = new Button[3];
        readonly DispatcherTimer clock = new DispatcherTimer();
        readonly DispatcherTimer seconds = new DispatcherTimer();
        DateTime started, day = DateTime.Today;
        CancellationTokenSource running;
        bool loading, pending, closing, copied, example;
        string from, planQuote, helpQuote, detailTip;
        internal Action<string> ClipboardOutput = delegate (string value)
        {
            Clipboard.SetText(value, TextDataFormat.UnicodeText);
        };
        VersionState previous;
        internal List<ImportItem> sources = new List<ImportItem>();
        List<string> extraFolders = new List<string>();
        T Get<T>(string name)
            where T : class
        {
            return (T)MainWindow.FindName(name);
        }

        TextBlock Label(string name)
        {
            return Get<TextBlock>(name);
        }

        Button Btn(string name)
        {
            return Get<Button>(name);
        }

        bool Busy
        {
            get
            {
                return running != null;
            }
        }

        bool HasText
        {
            get
            {
                return fields.Any(f => !String.IsNullOrWhiteSpace(f.Text));
            }
        }

        bool HasNotes
        {
            get
            {
                return !String.IsNullOrWhiteSpace(notes.Text);
            }
        }

        bool Stale
        {
            get
            {
                return from != null && from != notes.Text.Trim();
            }
        }

        internal static Brush Color(string hex)
        {
            return (Brush)new BrushConverter().ConvertFromString(hex);
        }

        internal static TextBlock TitleTip(string value)
        {
            return new TextBlock
            {
                Text = value,
                MaxWidth = 520,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 21,
                FontSize = 13,
                MaxHeight = 510,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
        }

        static Visibility Show(bool value)
        {
            return value ? Visibility.Visible : Visibility.Collapsed;
        }

        static Window WindowFrom(string file)
        {
            return (Window)XamlReader.Parse(Assets.Read(file));
        }

        static string Limit(string s, int max)
        {
            return s.Length > max ? s.Substring(0, max) + "…" : s;
        }

        internal App()
        {
            MainWindow = WindowFrom("Window.xaml");
            var win = MainWindow;
            win.MinHeight = Math.Min(win.MinHeight, SystemParameters.WorkArea.Height - 12);
            win.Width = Math.Min(win.Width, SystemParameters.WorkArea.Width - 12);
            win.Height = Math.Min(win.Height, SystemParameters.WorkArea.Height - 12);
            var root = Get<Grid>("Root");
            root.SizeChanged += delegate
            {
                bool shortWin = root.ActualHeight < 660;
                Label("DateText").Visibility = Show(root.ActualWidth >= 850);
                root.RowDefinitions[0].Height = new GridLength(shortWin ? 58 : 76);
                root.RowDefinitions[2].Height = new GridLength(shortWin ? 36 : 48);
                Get<Grid>("Body").Margin = shortWin ? new Thickness(14, 12, 14, 0) : new Thickness(22, 21, 22, 0);
                Get<Border>("RightPanel").Padding = Get<Border>("LeftPanel").Padding = shortWin ? new Thickness(16, 11, 16, 12) : new Thickness(22, 18, 22, 20);
                Get<Grid>("ImportBar").Margin = shortWin ? new Thickness(0, 1, 0, 8) : new Thickness(0, 9, 0, 13);
            };
            notes = Get<TextBox>("Notes");
            Btn("Layouts").Click += delegate { EditLayout(); };
            Btn("LayoutQuick").Click += delegate { EditLayout(); };
            for (int i = 0; i < 3; i++)
            {
                int n = i;
                fields[i] = Get<TextBox>("Field" + i);
                copies[i] = Btn("Copy" + i);
                Btn("Expand" + i).Click += delegate
                {
                    Expand(n);
                };
                copies[i].Click += delegate
                {
                    CopyPart(n);
                };
                fields[i].TextChanged += delegate
                {
                    if (loading)
                        return;
                    if (n == 1)
                    {
                        planQuote = "";
                        if (String.IsNullOrWhiteSpace(fields[1].Text))
                            pending = false;
                    }

                    if (n == 2)
                        helpQuote = "";
                    copied = false;
                    Sync();
                };
            }

            notes.TextChanged += delegate
            {
                if (loading)
                    return;
                copied = false;
                if (example && notes.Text.Trim() != DemoNotes)
                    example = false;
                Sync();
                if (Stale)
                    Message("要点已改，右侧仍为上一稿。请重新生成，或点击“沿用原稿”继续复制。", true);
                else if (notes.Text.Length >= 8000)
                    Message("要点已达 8000 字上限，请检查末尾是否完整。", true);
                else if (HasNotes)
                    Message("按 Ctrl + Enter 生成日报。请先去除不宜发送到云端的内容。", false);
                else
                    Message("写几句工作要点，或先试用示例。", false);
            };
            Btn("Generate").Click += async delegate
            {
                if (Busy)
                    running.Cancel();
                else
                    await Generate();
            };
            Btn("Projects").Click += delegate
            {
                Choose();
            };
            Btn("Settings").Click += delegate
            {
                Configure();
            };
            Btn("OpenFile").Click += delegate
            {
                var dlg = new OpenFileDialog
                {
                    Filter = "日报草稿 (*.txt)|*.txt",
                    CheckFileExists = true,
                    Multiselect = false
                };
                if (dlg.ShowDialog(win) == true)
                    OpenDraft(dlg.FileName);
            };
            Btn("DropSources").Click += delegate
            {
                if (sources.Count == 0)
                    return;
                if (HasText && MessageBox.Show(win, "移除所有对话和文件摘录也会清空当前草稿，保留手写要点。继续吗？", "移除素材", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return;
                ApplySources(new List<ImportItem>());
            };
            Btn("Sample").Click += delegate
            {
                StartOver(true);
            };
            Btn("Clear").Click += delegate
            {
                StartOver(false);
            };
            Btn("Back").Click += delegate
            {
                Undo();
            };
            Btn("UseDraft").Click += delegate
            {
                from = notes.Text.Trim();
                planQuote = helpQuote = detailTip = "";
                Sync();
                Message("已保留右侧原稿，新增的要点不会自动合并。", false);
            };
            Btn("Pin").Click += delegate
            {
                Float();
            };
            Btn("CopyAll").Click += delegate
            {
                CopyWhole();
            };
            Btn("Confirm").Click += delegate
            {
                pending = false;
                Sync();
                Message("计划已确认，可以复制使用了。", false);
            };
            Btn("Info").Click += delegate
            {
                MessageBox.Show(win, "选择工作区\r\n按 Codex 对话标题或目录搜索。鼠标悬停可看完整标题和路径。同一目录有多条当天对话时，先选对话标题。工程文件按目录提取。“推测关联”需单独核对、勾选。无法匹配时显示目录名。点击“排除”可长期跳过私人目录，“已排除”可恢复。\r\n\r\n" + "素材范围\r\n勾选工作区会读取该目录内今天的 Codex 问答和工程文件。也可点标签单独选择来源。未勾选的项目只查本机索引和文件信息。按本机时间筛选消息与文件，修改时间不代表完成时间。方案讨论可单独成稿，不等于实测。导入前请分别检查两类摘录。\r\n\r\n" + "生成与复制\r\nCtrl + Enter 生成，Esc 取消。可直接编辑，按 Alt + 1、2、3 分别复制，也可以打开悬浮复制小窗。\r\n\r\n" + "内容核对\r\n橙色标记的明日计划是 AI 建议，请修改或确认后再复制。将鼠标放在明日计划或协助栏的标题上，可查看相应的原文依据。核对数量、型号、状态和日期后，再由你提交。\r\n\r\n" + "数据和账号\r\n点击生成时，将手写要点、日期和所选摘录交给当前选择的 Codex 或官方 OpenAI API 处理。API 独立计费。不会额外上传目录名和对话标题。请先删除敏感信息。无需授权办公平台，不截屏或自动提交。\r\n\r\n" + "日报模板仅保存在本机，复制全文与导出成稿将按所选模板排版。草稿不会自动保存。保存草稿会在你选择的位置写入明文。复制的内容受 Windows 剪贴板历史及同步设置影响。云端处理与日志遵循所选服务的政策和账户设置。", "使用与隐私", MessageBoxButton.OK, MessageBoxImage.Information);
            };
            Btn("Save").Click += delegate
            {
                Save();
            };
            win.PreviewKeyDown += HandleKeys;
            win.Closing += (o, e) =>
            {
                if (closing)
                    return;
                if ((Busy || ((HasText || HasNotes || sources.Any(x => x.ChangedChat || x.ChangedFiles)) && !copied)) && MessageBox.Show(win, Busy ? "关闭将取消生成，未保存的内容会丢失。确认关闭？" : "草稿不会自动保存，确认关闭日报助手？", "确认关闭", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }

                closing = true;
                if (Busy)
                    running.Cancel();
                clock.Stop();
                seconds.Stop();
                if (Small != null)
                    Small.Close();
            };
            win.ContentRendered += delegate
            {
                notes.Focus();
            };
            clock.Interval = TimeSpan.FromSeconds(15);
            clock.Tick += delegate
            {
                DateUpdate();
            };
            clock.Start();
            DateUpdate();
            seconds.Interval = TimeSpan.FromSeconds(1);
            seconds.Tick += delegate
            {
                if (Busy)
                    Label("RunKey").Text = ((int)(DateTime.Now - started).TotalSeconds).ToString() + " 秒";
            };
            Sync();
            if (Layouts.Unreadable)
                Message("模板文件无法读取，暂用通用三栏。请先备份本机 templates.json。", true);
            else if (Preferences.Current.InvalidConfig)
                Message("设置无法读取，请在“模型设置”里重新确认后再生成。", true);
            else if (!Preferences.Current.UseApi && Writer.FindCli() == null)
                Message("还没有安装 Codex？点击右上角“模型设置”可选用官方 OpenAI API。", false);
            else if (Preferences.Current.UseApi && Preferences.Current.KeyMode == KeySource.Session && String.IsNullOrEmpty(Preferences.Current.SessionKey))
                Message("上次使用了临时密钥。请打开“模型设置”重新输入 API Key。", true);
        }

        void Configure()
        {
            if (Busy)
                return;
            var settings = new Settings(MainWindow, Preferences.Current);
            if (settings.View.ShowDialog() == true)
            {
                Sync();
                Message("已保存设置。下一次生成将使用 " + Preferences.Current.Label + "。", false);
            }
        }

        internal bool OpenDraft(string path)
        {
            if (Busy)
                return false;
            try
            {
                var draft = DraftFiles.Read(path);
                if ((HasText || HasNotes || sources.Count != 0) && MessageBox.Show(MainWindow, "打开文本会替换当前要点、所选摘录和草稿。继续吗？", "打开草稿", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return false;
                previous = null;
                Restore(draft);
                Message("已打开 " + Path.GetFileName(path) + (pending ? "。请核对明日计划，确认后再复制。" : "。请核对日期和正文。"), pending);
                return true;
            }
            catch (Exception)
            {
                Message("无法打开此草稿。请选 UTF-8 文本，至少有一个独立栏目标题和正文，标题不能重复。", true);
                return false;
            }
        }

        void Expand(int n)
        {
            if (Busy)
                return;
            var view = CreateEditor(n);
            if (view.ShowDialog() == true)
            {
                var area = (TextBox)((Grid)view.Content).Children[1];
                fields[n].Text = area.Text;
                fields[n].ScrollToHome();
                Message(n == 1 && pending ? "计划编辑完成，请确认后再复制。" : "已更新" + Draft.Names[n] + "，改动保留在当前草稿。", false);
            }
        }

        internal Window CreateEditor(int n)
        {
            var w = new Window
            {
                Title = Draft.Names[n] + "  ·  展开编辑",
                Width = Math.Min(955, SystemParameters.WorkArea.Width - 36),
                Height = Math.Min(855, SystemParameters.WorkArea.Height - 36),
                MinWidth = 595,
                MinHeight = 380,
                FontFamily = MainWindow.FontFamily,
                FontSize = 15,
                Background = App.Color("#F3F6FB"),
                Foreground = App.Color("#192740"),
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            if (MainWindow.IsVisible)
                w.Owner = MainWindow;
            var g = new Grid
            {
                Margin = new Thickness(22)
            };
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(47) });
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(60) });
            var title = new TextBlock
            {
                Text = Draft.Names[n] + (pending && n == 1 ? "   ·   AI 建议，待确认" : ""),
                FontSize = 20,
                FontWeight = FontWeights.Bold
            };
            g.Children.Add(title);
            var area = new TextBox
            {
                Text = fields[n].Text,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontSize = 16,
                Padding = new Thickness(20, 16, 20, 16),
                Style = (Style)MainWindow.FindResource(typeof(TextBox))
            };
            TextBlock.SetLineHeight(area, 29);
            Grid.SetRow(area, 1);
            g.Children.Add(area);
            var foot = new Grid();
            Grid.SetRow(foot, 2);
            g.Children.Add(foot);
            var length = new TextBlock
            {
                Text = area.Text.Trim().Length + " 字",
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = App.Color("#526686")
            };
            foot.Children.Add(length);
            area.TextChanged += delegate
            {
                length.Text = area.Text.Trim().Length + " 字";
            };
            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            var no = new Button
            {
                Content = "取消",
                IsCancel = true,
                Padding = new Thickness(20, 8, 20, 8),
                Margin = new Thickness(0, 0, 14, 0),
                Style = (Style)MainWindow.FindResource(typeof(Button))
            };
            var yes = new Button
            {
                Content = "完成编辑",
                Background = App.Color("#275BE5"),
                Foreground = Brushes.White,
                Padding = new Thickness(24, 8, 24, 8),
                Style = (Style)MainWindow.FindResource(typeof(Button))
            };
            yes.Click += delegate
            {
                w.DialogResult = true;
            };
            actions.Children.Add(no);
            actions.Children.Add(yes);
            foot.Children.Add(actions);
            w.Content = g;
            w.ContentRendered += delegate
            {
                area.Focus();
                area.ScrollToHome();
            };
            return w;
        }

        internal void ApplySources(List<ImportItem> items)
        {
            previous = null;
            bool keepNotes = !example;
            Restore(new VersionState { Notes = keepNotes ? notes.Text : "", Sources = ImportItem.Clone(items), Values = new[] { "", "", "" } });
            Message(sources.Count == 0 ? "已移除工作区摘录和相关草稿。" : "已导入 " + sources.Count + " 个工作区。可直接生成，或补充你的安排、重点和需要的协助。", false);
        }

        internal bool RefreshDisplay(List<ImportItem> items)
        {
            if (sources.Count != items.Count || !sources.All(s => items.Any(x => String.Equals(x.Root, s.Root, StringComparison.OrdinalIgnoreCase) && x.Text == s.Text && x.Dialogue == s.Dialogue && x.Day == s.Day)))
                return false;
            sources = ImportItem.Clone(items);
            Sync();
            return true;
        }

        internal void Choose()
        {
            if (Busy)
                return;
            var picker = new Picker(MainWindow, sources, extraFolders);
            bool ok = picker.View.ShowDialog() == true;
            extraFolders = picker.Added;
            if (picker.PrivacyChanged)
            {
                previous = null;
                var privateList = new PrivateFolders();
                if (sources.Any(s => privateList.Blocked(s.Root) || picker.NewlyExcluded.Any(path => Picker.Overlap(path, s.Root))))
                {
                    ApplySources(new List<ImportItem>());
                    Message("排除清单已更新，原有对话、文件摘录和草稿已清空。", false);
                }
            }

            if (!ok)
                return;
            if (RefreshDisplay(picker.Selected))
                return;
            if (HasText && !example && MessageBox.Show(MainWindow, "工作区或摘录已变更。导入后将清空上一份草稿，保留手写要点。继续吗？", "切换素材", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
                return;
            ApplySources(picker.Selected);
        }

        void DateUpdate()
        {
            var now = DateTime.Now;
            Label("DateText").Text = now.ToString("M 月 d 日   dddd", CultureInfo.GetCultureInfo("zh-CN"));
            if (day != now.Date && (HasText || HasNotes || sources.Count > 0))
                Message("已跨日，请核对草稿对应的汇报日期。", true);
            day = now.Date;
        }

        void Message(string s, bool warning)
        {
            Label("Status").Text = s;
            Label("Status").ToolTip = s;
            Label("Status").Foreground = Color(warning ? "#9C5100" : "#495F83");
            Get<System.Windows.Shapes.Ellipse>("Lamp").Fill = Color(warning ? "#DB8118" : "#4978DA");
        }

        void Sync()
        {
            if (loading)
                return;
            Label("NotesHint").Visibility = Show(notes.Text.Length == 0);
            var profile = Preferences.Current;
            Btn("Settings").IsEnabled = !Busy;
            Label("ProviderBadge").Text = profile.InvalidConfig ? "待配置" : profile.Label;
            Label("ProviderBadge").ToolTip = profile.UseApi ? "官方 API · " + profile.Model : "已安装的 Codex CLI";
            Label("SendTip").Text = profile.InvalidConfig ? "请先核对模型设置" : profile.UseApi ? "生成时发送至官方 OpenAI API · 单独计费" : "生成时发送要点及所选摘录至 Codex";
            bool hasProjects = sources.Count != 0;
            bool talks = sources.Any(x => x.HasChat), files = sources.Any(x => x.HasFiles);
            string types = talks ? (files ? "今日对话和工程文件" : "今日对话") : "工程文件";
            Label("NotesHint").Text = hasProjects ? "已导入" + types + "，可以直接生成。\r\n\r\n也可以补充最终决定、实际验证情况、明天的安排或需要协调的事项。" : "写几句今天的工作、结果和明天的安排。也可以从工作区补充素材。\r\n\r\n例如\r\n已回访 6 位客户，整理了 2 条建议。\r\n明天跟进尚未回复的问题。";
            var intro = Label("InputIntro");
            intro.Visibility = Show(hasProjects);
            intro.Text = String.Join("\n", sources.GroupBy(s => s.DisplayName).Select(g => g.Count() > 1 ? g.Key + "（" + g.Count() + " 个目录）" : g.First().DisplayDetail));
            string selection = String.Join("\n\n", sources.Select(s => s.DisplayDetail + "\n" + s.Root + "  ·  " + (s.HasChat ? "对话 " : "") + (s.HasFiles ? "文件 " : "") + s.Length + " 字符"));
            intro.ToolTip = hasProjects ? TitleTip(selection) : null;
            Label("InputGuide").Text = hasProjects ? (talks ? (files ? "对话 + 文件" : "仅今日对话") : "仅工程文件") : "可选 · 从本机补充素材";
            Label("ProjectCaption").Text = hasProjects ? "已选 " + sources.Count + " 个工作区" : "选择工作区";
            Btn("Projects").IsEnabled = Btn("DropSources").IsEnabled = !Busy;
            Btn("DropSources").Visibility = Show(hasProjects);
            bool tip = !Stale && !String.IsNullOrWhiteSpace(detailTip);
            Label("NotesInfo").Text = example ? "示例素材，请勿直接提交" : tip ? detailTip : hasProjects ? "所选摘录 " + sources.Sum(s => s.Length).ToString("N0") + " 字符" : "口语、短句都可以";
            Label("NotesInfo").ToolTip = Label("NotesInfo").Text;
            Label("NotesInfo").Foreground = Color(example ? "#A35C10" : tip ? "#2856D7" : "#63718A");
            Label("Counter").Text = notes.Text.Length + " / 8000";
            Btn("Sample").IsEnabled = !Busy;
            Btn("OpenFile").IsEnabled = !Busy;
            Btn("Clear").IsEnabled = !Busy && (HasNotes || HasText || hasProjects);
            Btn("Back").Visibility = Show(previous != null && !Busy);
            notes.IsReadOnly = Busy;
            foreach (string name in new[]
            {
                "Brief",
                "Normal",
                "Detail",
                "Suggest"
            })
                Get<Control>(name).IsEnabled = !Busy;
            Label("RunLabel").Text = Busy ? "取消生成" : HasText && !HasNotes && !hasProjects ? "选择工作区" : HasText ? "重新生成" : "生成日报";
            Label("RunKey").Text = Busy ? "0 秒" : "Ctrl + Enter";
            Get<FrameworkElement>("Star").Visibility = Show(!Busy);
            Btn("UseDraft").Visibility = Show(Stale && !Busy);
            Label("DocState").Text = Busy ? "正在扩写…" : Stale ? "要点已改" : example ? "示例" : "可直接编辑";
            Label("DocState").Foreground = Color(Stale || example ? "#B56200" : "#63718A");
            Btn("Layouts").IsEnabled = Btn("LayoutQuick").IsEnabled = !Busy;
            for (int i = 0; i < 3; i++)
            {
                bool filled = !String.IsNullOrWhiteSpace(fields[i].Text);
                fields[i].IsReadOnly = Busy;
                Label("Count" + i).Text = filled ? fields[i].Text.Trim().Length + " 字" : "";
                Label("Hint" + i).Visibility = Show(fields[i].Text.Length == 0);
                copies[i].IsEnabled = filled && !Busy && !Stale && !(i == 1 && pending);
                Btn("Expand" + i).IsEnabled = !Busy;
            }

            Btn("Confirm").Visibility = Show(pending);
            Btn("Confirm").IsEnabled = !Busy;
            Label("PlanLabel").ToolTip = String.IsNullOrWhiteSpace(planQuote) ? null : "原文  " + Limit(planQuote, 125);
            Label("HelpLabel").ToolTip = String.IsNullOrWhiteSpace(helpQuote) ? null : "原文  " + Limit(helpQuote, 125);
            var active = Layouts.Active;
            var values = Values();
            string omitted = active.Missing(values);
            bool hasOutput = active.HasBody(values);
            Label("Check").Text = pending ? "请先确认明日计划" : HasText && !hasOutput ? "模板中没有已填正文" : "模板  ·  " + active.Name;
            Label("Check").ToolTip = omitted == "" ? active.Name : "模板未包含 " + omitted;
            Label("Check").Foreground = Color(pending || omitted != "" ? "#A55700" : "#315EB0");
            Btn("Pin").IsEnabled = HasText && !Busy && !pending && !Stale;
            Btn("CopyAll").IsEnabled = hasOutput && !Busy && !pending && !Stale;
            Btn("CopyAll").ToolTip = "使用「" + active.Name + "」复制全文" + (omitted == "" ? "" : "，未包含 " + omitted);
            Btn("Save").IsEnabled = HasText && !Busy && !Stale;
            Btn("Save").ToolTip = pending ? "保留待确认标记，重新打开后需先核对计划。" : "保存可重新打开的三栏草稿。导出排版后的文本请打开「日报模板」。";
        }

        VersionState Snapshot()
        {
            return new VersionState
            {
                Notes = notes.Text,
                Source = from,
                Values = fields.Select(f => f.Text).ToArray(),
                Pending = pending,
                PlanQuote = planQuote,
                HelpQuote = helpQuote,
                Copied = copied,
                Example = example,
                Tip = detailTip,
                Sources = ImportItem.Clone(sources)
            };
        }

        void Restore(VersionState s)
        {
            loading = true;
            sources = ImportItem.Clone(s.Sources);
            notes.Text = s.Notes;
            for (int i = 0; i < 3; i++)
            {
                fields[i].Text = s.Values[i];
                fields[i].ScrollToHome();
            }

            pending = s.Pending;
            from = s.Source;
            planQuote = s.PlanQuote;
            helpQuote = s.HelpQuote;
            copied = s.Copied;
            example = s.Example;
            detailTip = s.Tip;
            loading = false;
            Sync();
        }

        internal const string DemoNotes = "今天回访了 6 位客户，收集到 2 条关于预约流程的建议。\r\n更新了常见问题清单，还有 1 个退款问题没确认。\r\n明天跟进退款进度，整理预约流程建议。\r\n需要运营同事确认下周的可预约时段。";
        void StartOver(bool sample)
        {
            if (Busy)
                return;
            if (HasNotes || HasText || sources.Count > 0)
                previous = Snapshot();
            Restore(sample ? new VersionState {
                Notes = DemoNotes, Source = DemoNotes, Example = true,
                Values = new[] {
                    "1、完成 6 位客户的回访，收集到 2 条关于预约流程的建议。\r\n2、更新常见问题清单，另有 1 个退款问题待确认。",
                    "1、跟进退款问题，确认处理进度。\r\n2、整理回访中收集的预约流程建议。",
                    "请运营同事确认下周的可预约时段。"
                }
            } : new VersionState { Notes = "", Values = new[] { "", "", "" } });
            notes.Focus();
            notes.CaretIndex = notes.Text.Length;
            Message(sample ? "已载入离线示例。点击「日报模板」预览成稿，或编辑后复制。" : "已清空。可用“撤回”恢复上一稿。", false);
        }

        void Undo()
        {
            if (Busy || previous == null)
                return;
            var next = previous;
            previous = Snapshot();
            Restore(next);
            Message("已切换草稿。再次点击“撤回”可以切回。", false);
        }

        internal async Task Generate()
        {
            if (Busy)
                return;
            if (!HasNotes && sources.Count == 0)
            {
                if (HasText)
                    Choose();
                else
                {
                    Message("请先选择工作区或写下要点，也可以点“试用示例”。", true);
                    notes.Focus();
                }

                return;
            }

            var profile = Preferences.Current;
            if (profile.InvalidConfig || (profile.UseApi && profile.KeyMode == KeySource.Session && String.IsNullOrEmpty(profile.SessionKey)) || (!profile.UseApi && Writer.FindCli() == null))
            {
                Configure();
                return;
            }

            string input = notes.Text.Trim();
            int style = Get<RadioButton>("Brief").IsChecked == true ? 0 : Get<RadioButton>("Detail").IsChecked == true ? 2 : 1;
            bool suggest = Get<CheckBox>("Suggest").IsChecked == true;
            var source = new CancellationTokenSource();
            running = source;
            started = DateTime.Now;
            Sync();
            seconds.Start();
            Message(profile.Label + " 正在整理工作要点。可按 Esc 取消，原稿会保留。", false);
            try
            {
                Draft draft = await Writer.Run(input, style, suggest, source.Token, sources);
                source.Token.ThrowIfCancellationRequested();
                if (closing)
                    return;
                if (HasText)
                    previous = Snapshot();
                Restore(new VersionState { Notes = notes.Text, Source = input, Values = new[] { draft.Today, draft.Tomorrow, draft.Support }, Pending = draft.Suggested, PlanQuote = draft.PlanQuote, HelpQuote = draft.HelpQuote, Example = example, Tip = draft.Tip, Sources = sources });
                if (draft.Warning != "")
                    Message(draft.Warning + "。", true);
                else if (pending)
                    Message("没有找到明确的明日安排。请核对建议，点橙色按钮确认后再复制。", true);
                else
                    Message(example ? "示例已生成。点“清空”后，换成你自己的工作要点。" : "已生成。核对后可点击各栏的复制按钮，或使用悬浮复制。", false);
            }
            catch (OperationCanceledException)
            {
                if (!closing)
                    Message("已取消，原稿未改动。", false);
            }
            catch (Exception e)
            {
                if (!closing)
                    Message(e is InvalidDataException || e is TimeoutException ? e.Message : (profile.UseApi ? "API 请求未完成，请检查模型设置和网络。原稿已保留。" : "无法运行 Codex，请检查安装、登录或临时目录权限。原稿已保留。"), true);
            }
            finally
            {
                seconds.Stop();
                running = null;
                source.Dispose();
                if (!closing)
                    Sync();
            }
        }

        async void HandleKeys(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && Busy)
            {
                e.Handled = true;
                running.Cancel();
                return;
            }

            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control && !e.IsRepeat && sender == MainWindow)
            {
                e.Handled = true;
                await Generate();
                return;
            }

            Key k = e.Key == Key.System ? e.SystemKey : e.Key;
            if (Keyboard.Modifiers == ModifierKeys.Alt && k >= Key.D1 && k <= Key.D3)
            {
                e.Handled = true;
                int i = (int)k - (int)Key.D1;
                if (copies[i].IsEnabled)
                    CopyPart(i);
            }
        }

        bool Copy(string text, string desc, bool preserve = false)
        {
            if (String.IsNullOrWhiteSpace(text) || Busy || Stale)
                return false;
            bool ok = false;
            try
            {
                ClipboardOutput(preserve ? text : text.Trim());
                ok = true;
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
            }
            catch (System.Threading.ThreadStateException)
            {
            }

            string msg = ok ? "已复制" + desc + "，在目标位置按 Ctrl + V 即可。" : "剪贴板正忙，请稍后重试。";
            Message(msg, !ok);
            if (Small != null)
                ((TextBlock)Small.FindName("FloatTip")).Text = msg;
            return ok;
        }

        void CopyPart(int i)
        {
            if (i == 1 && pending || Busy)
                return;
            if (Copy(fields[i].Text, Draft.Names[i]) && Small != null)
            {
                for (int k = 0; k < 3; k++)
                {
                    var b = (Button)Small.FindName("Float" + k);
                    if (b.IsEnabled)
                        b.Content = (i == k ? "已复制  ·  " : "复制") + Draft.Names[k];
                }
            }
        }

        string[] Values()
        {
            return fields.Select(x => x.Text).ToArray();
        }

        void EditLayout()
        {
            if (Busy) return;
            var editor = new TemplateEditor(Layouts, Values(), pending ? "请先确认明日计划，再导出成稿。" :
                Stale ? "工作要点已修改，请先重新生成或沿用原稿。" : "", DateTime.Today, LayoutBook.Location);
            editor.CopyText = ClipboardOutput;
            editor.View.Owner = MainWindow;
            if (editor.View.ShowDialog() != true) return;
            Layouts = editor.Book;
            Sync();
            Message("已应用「" + Layouts.Selected + "」。复制全文会使用此格式，逐栏复制仍只取正文。", false);
        }

        void CopyWhole()
        {
            var layout = Layouts.Active;
            var values = Values();
            if (pending || Busy || Stale || !layout.HasBody(values)) return;
            try
            {
                if (!Copy(layout.Render(values, DateTime.Today), "全文", true)) return;
                string omitted = layout.Missing(values);
                copied = omitted == "";
                Message("已按「" + layout.Name + "」复制。" + (copied ? "可粘贴到表单、文档或聊天窗口。" : "该模板未包含 " + omitted + "。"), !copied);
            }
            catch (InvalidDataException ex) { Message(ex.Message, true); }
        }

        internal string ExportDraft()
        {
            return DraftFiles.Encode(fields.Select(x => x.Text).ToArray(), pending);
        }

        void Save()
        {
            if (!HasText || Stale || Busy)
                return;
            var dialog = new SaveFileDialog
            {
                FileName = "工作日报-" + DateTime.Now.ToString("yyyy-MM-dd") + ".txt",
                DefaultExt = ".txt",
                Filter = "文本文件 (*.txt)|*.txt"
            };
            if (dialog.ShowDialog(MainWindow) == true)
            {
                try
                {
                    Preferences.AtomicText(dialog.FileName, ExportDraft(), true);
                    copied = true;
                    Message(pending ? "已保存草稿。明日计划在文件中标为待确认。" : "已保存日报正文。原始工作要点没有写入文件。", false);
                }
                catch (Exception)
                {
                    Message("保存失败，请检查文件是否被占用，或换一个位置。", true);
                }
            }
        }

        internal void Float()
        {
            if (Small != null || pending || Busy || !HasText || Stale)
                return;
            var wnd = WindowFrom("Float.xaml");
            Small = wnd;
            if (MainWindow.Opacity == 0)
            {
                wnd.ShowInTaskbar = false;
                wnd.ShowActivated = false;
                wnd.Opacity = 0;
            }

            var area = SystemParameters.WorkArea;
            wnd.Left = area.Right - wnd.Width - 26;
            wnd.Top = area.Top + Math.Max(8, (area.Height - 340) / 2);
            wnd.PreviewKeyDown += HandleKeys;
            for (int i = 0; i < 3; i++)
            {
                int n = i;
                var b = (Button)wnd.FindName("Float" + i);
                b.IsEnabled = copies[i].IsEnabled;
                if (!b.IsEnabled)
                    b.Content = Draft.Names[i] + "  ·  空白";
                b.ToolTip = b.IsEnabled ? Limit(fields[i].Text, 210) : "本栏为空";
                b.Click += delegate
                {
                    CopyPart(n);
                };
            }

            ((TextBlock)wnd.FindName("FloatTip")).Text = example ? "当前为示例，请勿提交。" : "逐栏复制正文，不会自动提交。";
            ((Button)wnd.FindName("Return")).Click += delegate
            {
                wnd.Close();
            };
            wnd.Closed += delegate
            {
                Small = null;
                if (!closing)
                {
                    MainWindow.Show();
                    if (MainWindow.ShowActivated)
                        MainWindow.Activate();
                }
            };
            wnd.Show();
            MainWindow.Hide();
            if (wnd.ShowActivated)
                wnd.Activate();
        }
    }

    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            try
            {
                Preferences.Current = Preferences.Read(Preferences.Location);
                var app = new Application
                {
                    ShutdownMode = ShutdownMode.OnMainWindowClose
                };
                var ui = new App();
                if (args.Length == 2 && args[0] == "--draft")
                    ui.OpenDraft(args[1]);
                if (args.Length == 1 && args[0] == "--workspaces")
                {
                    EventHandler once = null;
                    once = delegate
                    {
                        ui.MainWindow.ContentRendered -= once;
                        ui.MainWindow.Dispatcher.BeginInvoke(new Action(ui.Choose));
                    };
                    ui.MainWindow.ContentRendered += once;
                }

                app.Run(ui.MainWindow);
            }
            catch (Exception)
            {
                MessageBox.Show("日报助手遇到异常，已停止运行。请确认系统支持 .NET Framework 4.8，并检查本地目录权限。", "日报助手", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
