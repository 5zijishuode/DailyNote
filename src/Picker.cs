using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Text.RegularExpressions;
using Forms = System.Windows.Forms;

namespace DailyNote
{
    internal sealed class Picker
    {
        internal readonly Window View;
        readonly DateTime opened = DateTime.Today;
        readonly Period initial;
        internal Period Range;
        internal DateTime Day { get { return Range.Last; } }
        bool updatingRange;
        readonly HashSet<string> expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> foldedMatches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal List<Workspace> Projects = new List<Workspace>();
        internal List<ImportItem> Selected;
        internal readonly List<string> Added;
        internal bool PrivacyChanged;
        internal readonly List<string> NewlyExcluded = new List<string>();
        readonly PrivateFolders privacy;
        readonly CancellationTokenSource cancel = new CancellationTokenSource();
        readonly bool hadItems;
        // Filled on demand only while explicitly viewing the exclusion list.
        readonly Dictionary<string, Workspace> excludedLabels = new Dictionary<string, Workspace>(StringComparer.OrdinalIgnoreCase);
        bool changing, busy, closed, hidden, showChat, onlyDiscussion;
        internal bool HasEdits
        {
            get
            {
                return Selected.Any(x => x.ChangedChat || x.ChangedFiles);
            }
        }

        ImportItem active;
        T Get<T>(string id)
            where T : class
        {
            return (T)View.FindName(id);
        }

        Button Btn(string id)
        {
            return Get<Button>(id);
        }

        TextBlock Label(string id)
        {
            return Get<TextBlock>(id);
        }

        TextBox Text
        {
            get
            {
                return Get<TextBox>("Excerpt");
            }
        }

        internal Picker(Window owner, List<ImportItem> existing, List<string> added, PrivateFolders preferences = null, Period period = null)
        {
            View = Assets.CreateWindow(Assets.Read("Picker.xaml"));
            if (owner != null)
                View.Owner = owner;
            privacy = preferences ?? new PrivateFolders();
            Added = added.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            initial = period ?? Period.Default(false);
            Range = initial.Current ? initial : Period.Default(initial.Weekly);
            Selected = ImportItem.Clone(existing);
            FileMaterial.PreserveRemovals(Selected);
            Selected.RemoveAll(x => !Range.Matches(x) || !privacy.CanSend(x));
            FileMaterial.Reconcile(Selected);
            hadItems = existing.Count != 0;
            View.Width = Math.Min(View.Width, SystemParameters.WorkArea.Width - 22);
            View.Height = Math.Min(View.Height, SystemParameters.WorkArea.Height - 20);
            Get<Grid>("PickerRoot").SizeChanged += FitWindow;
            var first = Get<ComboBox>("StartDay");
            var last = Get<ComboBox>("EndDay");
            var dates = Enumerable.Range(-6, 7).Select(i => opened.AddDays(i).ToString("MM/dd ddd",
                System.Globalization.CultureInfo.GetCultureInfo("zh-CN"))).ToArray();
            first.ItemsSource = dates;
            last.ItemsSource = dates;
            ShowRange();
            first.SelectionChanged += async delegate {
                if (updatingRange || first.SelectedIndex < 0) return;
                var start = opened.AddDays(first.SelectedIndex - 6);
                await ChangeRange(start, start > Day ? start : Day);
            };
            last.SelectionChanged += async delegate {
                if (updatingRange || last.SelectedIndex < 0) return;
                var end = opened.AddDays(last.SelectedIndex - 6);
                await ChangeRange(end < Range.First ? end : Range.First, end);
            };
            Btn("DayOnly").Click += async delegate { await ChangeRange(opened, opened, "DayOnly"); };
            Btn("ThisWeek").Click += async delegate { await ChangeRange(opened.AddDays(-(((int)opened.DayOfWeek + 6) % 7)), opened, "ThisWeek"); };
            Btn("LastSeven").Click += async delegate { await ChangeRange(opened.AddDays(-6), opened, "LastSeven"); };
            View.Loaded += async delegate
            {
                await Load(false);
                if (!closed)
                    Get<TextBox>("Search").Focus();
            };
            View.Closing += delegate
            {
                closed = true;
                cancel.Cancel();
            };
            Get<TextBox>("Search").TextChanged += delegate
            {
                foldedMatches.Clear();
                RenderList();
                Get<ScrollViewer>("Scroll").ScrollToTop();
            };
            Btn("ClearSearch").Click += delegate
            {
                Get<TextBox>("Search").Clear();
                Get<TextBox>("Search").Focus();
            };
            Btn("ChatOnly").Click += delegate
            {
                onlyDiscussion = !onlyDiscussion;
                RenderList();
                Get<ScrollViewer>("Scroll").ScrollToTop();
                Notice(onlyDiscussion ? "仅显示有对话候选、未发现文件改动的工作区。筛选不会改变已有勾选。" : "已显示全部来源。点击生成报告时才发送所选摘录。");
            };
            Text.TextChanged += delegate
            {
                if (!changing && active != null)
                {
                    if (showChat)
                    {
                        active.Dialogue = Text.Text;
                        active.ChangedChat = true;
                        Label("SourceInfo").Text = "对话摘录 · 已编辑";
                    }
                    else
                    {
                        active.EditFiles(Text.Text);
                        Label("SourceInfo").Text = "工程文件 · 已编辑";
                    }

                    Summary();
                    if (CanImport())
                        Notice("已保留你的编辑。请在点击生成前核对内容和敏感信息。");
                }
            };
            Btn("ChatTab").Click += delegate
            {
                if (active != null && active.HasChat)
                    Edit(active, true);
            };
            Btn("FileTab").Click += delegate
            {
                if (active != null && active.HasFiles)
                    Edit(active, false);
            };
            Btn("Hidden").Click += async delegate
            {
                await ToggleExcluded();
            };
            Btn("None").Click += delegate
            {
                Selected.Clear();
                Edit(null);
                RenderList();
            };
            Btn("Rescan").Click += async delegate
            {
                if (HasEdits && MessageBox.Show(View, "刷新会覆盖你在预览里的编辑，已删去的段落可能重新出现。请在导入前重新核对。继续刷新？", "刷新列表", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return;
                await Load(true);
            };
            Btn("Folder").Click += async delegate
            {
                using (var f = new Forms.FolderBrowserDialog
                {
                    ShowNewFolderButton = false,
                    Description = "只选择具体工程文件夹，程序不会改动里面的文件。"
                })
                {
                    if (f.ShowDialog() != Forms.DialogResult.OK)
                        return;
                    await AddFolder(f.SelectedPath);
                }
            };
            Btn("Import").Click += delegate
            {
                if (busy || !CanImport())
                    return;
                if (DateTime.Today != opened || !Range.Current)
                {
                    Notice("已跨日，请关闭窗口重新选择。", true);
                    return;
                }

                View.DialogResult = true;
            };
            Btn("Cancel").Click += delegate
            {
                View.DialogResult = false;
            };
            Summary();
            Edit(null);
        }

        void FitWindow(object sender, SizeChangedEventArgs args)
        {
            bool compact = args.NewSize.Height < 635;
            var root = Get<Grid>("PickerRoot");
            root.RowDefinitions[0].Height = new GridLength(compact ? 94 : 114);
            root.RowDefinitions[2].Height = new GridLength(compact ? 62 : 76);
            Get<Grid>("Header").RowDefinitions[0].Height = new GridLength(compact ? 47 : 61);
            Get<Grid>("PaneGrid").Margin = compact ? new Thickness(12, 10, 12, 0) : new Thickness(18, 16, 18, 0);
            Get<Border>("PreviewCard").Padding = Get<Border>("ListCard").Padding =
                compact ? new Thickness(12, 5, 12, 4) : new Thickness(17, 12, 17, 8);
            var grid = Get<Grid>("ListGrid");
            grid.RowDefinitions[0].Height = new GridLength(compact ? 29 : 35);
            grid.RowDefinitions[3].Height = new GridLength(compact ? 31 : 38);
        }

        string selectedPreset;

        void ShowRange(string preferred = null)
        {
            updatingRange = true;
            Get<ComboBox>("StartDay").SelectedIndex = 6 + (Range.First - opened).Days;
            Get<ComboBox>("EndDay").SelectedIndex = 6 + (Range.Last - opened).Days;
            updatingRange = false;
            Label("Today").Text = Range.Kind;
            Label("Today").ToolTip = Range.Range;
            Label("ScopeTip").Text = Range.Weekly ? "共 " + ((Day - Range.First).Days + 1) + " 天" : "日报日期 " + Day.ToString("MM/dd");
            // Monday and Sunday can each match two presets. Highlight only one.
            var matching = new List<string>();
            if (Day == opened)
            {
                if (Range.First == opened) matching.Add("DayOnly");
                if (Range.First == opened.AddDays(-6)) matching.Add("LastSeven");
                if (Range.First == opened.AddDays(-(((int)opened.DayOfWeek + 6) % 7))) matching.Add("ThisWeek");
            }
            selectedPreset = matching.Contains(preferred) ? preferred :
                matching.Contains(selectedPreset) ? selectedPreset : matching.FirstOrDefault();
            foreach (string key in new[] { "DayOnly", "ThisWeek", "LastSeven" })
            {
                bool selected = key == selectedPreset;
                var button = Btn(key);
                button.Background = selected ? Brushes.White : Brushes.Transparent;
                button.BorderBrush = selected ? App.Color("#D5E1F6") : Brushes.Transparent;
                button.Foreground = App.Color(selected ? "#235CDE" : "#516687");
                button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }

        internal async Task ChangeRange(DateTime first, DateTime last, string preferred = null)
        {
            if (busy || closed) return;
            if (first == Range.First && last == Day)
            {
                ShowRange(preferred);
                return;
            }
            if (first > last || first < opened.AddDays(-6) || last > opened ||
                (Selected.Count != 0 && MessageBox.Show(View, "切换日期后需要重新勾选，预览编辑将清空。取消导入可返回原稿。继续吗？",
                "切换日期", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes))
            {
                ShowRange();
                return;
            }
            Range = new Period(first, last, Range.Weekly);
            ShowRange(preferred);
            Selected.Clear();
            Projects.Clear();
            expanded.Clear();
            Edit(null);
            RenderList();
            await Load(false);
        }

        internal async Task AddFolder(string selectedPath)
        {
            if (busy || closed)
                return;
            if (privacy.Broken)
            {
                Notice("无法读取排除设置，请先检查本机设置文件。", true);
                return;
            }
            try
            {
                string path = Path.GetFullPath(selectedPath).TrimEnd('\\');
                if (!WorkspaceScanner.AllowedRoot(path))
                {
                    Notice("请选择一个具体工程文件夹，不能使用整盘、系统目录或链接目录。", true);
                    return;
                }
                // A manually added folder is normally forgotten on exit. If it is
                // blocked, reveal its exclusion entry without enabling or reading it.
                hidden = privacy.Blocked(path);
                if (hidden)
                {
                    var node = new DirectoryInfo(path);
                    while (node != null && !privacy.Direct(node.FullName))
                        node = node.Parent;
                    if (node == null || !WorkspaceScanner.AllowedRoot(node.FullName))
                    {
                        Notice("上级目录已排除。请先在原工作区根目录下恢复。", true);
                        return;
                    }
                    path = node.FullName;
                }
                Added.RemoveAll(x => Same(path, x));
                Added.Insert(0, path);
                onlyDiscussion = false;
                excludedLabels.Clear();
                Get<TextBox>("Search").Clear();
                await Load(false);
                if (hidden && !closed)
                    Notice("此目录或其上级已排除。未读取素材，可在这里选择是否恢复。", true);
            }
            catch (Exception)
            {
                if (!closed)
                    Notice("无法打开此目录，请检查读取权限和本地路径。", true);
            }
        }

        static bool Same(string a, string b)
        {
            return String.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool Overlap(string a, string b)
        {
            return Same(a, b) || a.StartsWith(b + "\\", StringComparison.OrdinalIgnoreCase) || b.StartsWith(a + "\\", StringComparison.OrdinalIgnoreCase);
        }

        void Notice(string s, bool warn = false)
        {
            Label("Notice").Text = s;
            Label("Notice").Foreground = App.Color(warn ? "#AA5000" : "#596D8C");
        }

        void SetBusy(bool value)
        {
            busy = value;
            Get<StackPanel>("PeriodBar").IsEnabled = !busy;
            Get<StackPanel>("List").IsEnabled = !busy;
            Get<TextBox>("Search").IsEnabled = !busy;
            foreach (var x in new[]
            {
                "Folder",
                "Hidden",
                "Rescan",
                "None",
                "ClearSearch",
                "ChatOnly"
            })
                Btn(x).IsEnabled = !busy;
            Get<Grid>("Tabs").IsEnabled = !busy;
            Text.IsReadOnly = busy || active == null || (!showChat && active.MergedOnly);
            Summary();
        }

        Workspace DisplayRow(Workspace w)
        {
            Workspace data;
            return hidden && w.Hidden && excludedLabels.TryGetValue(w.Root, out data) ? data : w;
        }

        async Task LoadExcludedTitles()
        {
            excludedLabels.Clear();
            if (!hidden)
                return;
            var names = Projects.Where(w => w.Hidden && privacy.Direct(w.Root)).Select(w => new Workspace { Root = w.Root, Label = w.Label }).ToList();
            await Task.Run(() => TitleIndex.Attach(names, cancel.Token));
            if (!closed)
                foreach (var n in names)
                    excludedLabels[n.Root] = n;
        }

        internal async Task ToggleExcluded()
        {
            if (busy)
                return;
            SetBusy(true);
            try
            {
                hidden = !hidden;
                onlyDiscussion = false;
                await LoadExcludedTitles();
                if (closed)
                    return;
                Get<TextBox>("Search").Clear();
                RenderList();
                Get<ScrollViewer>("Scroll").ScrollToTop();
                Notice(hidden ? "仅在此处显示排除项的名称和路径，不读取其工程文件。" : "按目录勾选。对话标题仅在本机显示，不作为报告素材。");
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                if (!closed)
                    SetBusy(false);
            }
        }

        internal async Task Load(bool refresh)
        {
            if (busy)
                return;
            SetBusy(true);
            Notice(refresh ? "正在刷新已选择的对话和文件…" : "正在匹配本机对话索引和文件信息…");
            try
            {
                var found = await Task.Run(() => WorkspaceScanner.Scan(Day, Added, privacy, cancel.Token, Range.First));
                if (closed)
                    return;
                Projects = found;
                await LoadExcludedTitles();
                if (closed)
                    return;
                FileMaterial.PreserveRemovals(Selected);
                int dropped = Selected.RemoveAll(x => !found.Any(w => Same(w.Root, x.Root) && w.CanRead));
                foreach (var old in Selected)
                    old.UpdateDisplay(Projects.First(w => Same(w.Root, old.Root)), old.LocalTitle);
                if (refresh)
                {
                    var updated = new List<ImportItem>();
                    foreach (var old in Selected.ToArray())
                    {
                        Workspace w = Projects.First(x => Same(x.Root, old.Root));
                        var item = await Task.Run(() => Evidence.ReadSources(w, privacy, cancel.Token, old.HasFiles, old.HasChat, null, old.ChatIds));
                        item.UpdateDisplay(w, old.LocalTitle);
                        if (item.HasFiles || item.HasChat)
                            updated.Add(item);
                        else
                            dropped++;
                        if (closed)
                            return;
                    }

                    Selected = updated;
                }

                ReviewSelection();
                RenderList();
                Get<ScrollViewer>("Scroll").ScrollToTop();
                if (dropped > 0)
                    Notice("有 " + dropped + " 个工作区已无可用素材，已从选择中移除，请核对。", true);
                else if (Selected.Any(x => !String.IsNullOrEmpty(x.ReadWarning)))
                    Notice("部分来源未能读取，请分别核对已选项目的预览和提示。", true);
                else
                    Notice(Projects.Any(w => w.HasTitle) ? "勾选后才读取内容。点击生成报告时，所选摘录才会发送给所选服务。" : "未匹配到本机 Codex 对话标题，暂时显示目录名。可稍后刷新。");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
                if (!closed)
                {
                    ReviewSelection();
                    RenderList();
                    Notice(privacy.Broken ? "无法读取排除设置，未扫描工作区。" : "部分目录不可用，已保留可用的摘录。请检查路径后刷新。", true);
                }
            }
            finally
            {
                if (!closed)
                    SetBusy(false);
            }
        }

        bool CanImport()
        {
            return !privacy.Broken && (Selected.Count > 0 || hadItems || Range.First != initial.First || Day != initial.Last) && Selected.All(s => s.Ready && Range.Matches(s)) && Selected.Sum(s => s.Length) <= 48000;
        }

        void Summary()
        {
            int len = Selected.Sum(s => s.Length);
            int count = ImportItem.Projects(Selected).Count();
            int merged = Selected.Sum(x => x.Merged);
            string directories = Selected.Count > count ? " / " + Selected.Count + " 个目录" : "";
            Label("Total").Text = "已选 " + count + " 个工作区" + directories + "   ·   " + len.ToString("N0") + " 字符" +
                (merged == 0 ? "" : "   ·   已合并 " + merged + " 处重复");
            Label("Chars").Text = active == null || (!showChat && active.MergedOnly) ? "" : "可编辑   ·   " + Text.Text.Length.ToString("N0") + " 字符";
            Btn("Import").Content = Selected.Count > 0 ? "导入 " + count + " 个工作区" : hadItems ? "移除所有素材" : "应用日期";
            Btn("Import").IsEnabled = !busy && CanImport();
            Btn("None").IsEnabled = !busy && Selected.Count > 0;
            if (!busy && len > 48000)
                Notice("摘录合计超过 48,000 字符，请删减或取消部分勾选。", true);
            else if (!busy && Selected.Any(x => !x.Ready))
                Notice("有空白摘录，请取消相应来源或补充内容。", true);
        }

        void ReviewSelection(ImportItem item = null, bool chat = true)
        {
            FileMaterial.Reconcile(Selected);
            Edit(item ?? Selected.FirstOrDefault(), chat);
        }

        internal void Edit(ImportItem which, bool chat = true)
        {
            changing = true;
            active = which;
            showChat = which != null && which.HasChat && (chat || !which.HasFiles);
            Get<Grid>("Tabs").Visibility = which == null ? Visibility.Collapsed : Visibility.Visible;
            var chatTab = Btn("ChatTab");
            var fileTab = Btn("FileTab");
            chatTab.Visibility = which != null && which.HasChat ? Visibility.Visible : Visibility.Collapsed;
            fileTab.Visibility = which != null && which.HasFiles ? Visibility.Visible : Visibility.Collapsed;
            fileTab.Margin = new Thickness(which != null && which.HasChat ? 7 : 0, 0, 0, 0);
            foreach (Button button in new[]
            {
                chatTab,
                fileTab
            })
            {
                bool selected = (button == chatTab) == showChat;
                button.Background = App.Color(selected ? (showChat ? "#E7EFFF" : "#DFF5EF") : "#F4F6FA");
                button.BorderBrush = Brushes.Transparent;
                button.Foreground = App.Color(selected ? (showChat ? "#1C54C9" : "#116F62") : "#566989");
            }

            Label("SourceInfo").Text = which == null ? "" : showChat ? (which.ChangedChat ? "对话摘录 · 已编辑" : which.ChatInfo) : (which.ChangedFiles ? "工程文件 · 已编辑" : "按所选日期筛选");
            bool mergedOnly = !showChat && which != null && which.MergedOnly;
            if (!showChat && which != null && which.Merged > 0 && !which.ChangedFiles)
                Label("SourceInfo").Text = "合并 " + which.Merged + " 处重复";
            Label("SourceInfo").ToolTip = showChat ? which.ChatInfo : null;
            bool warning = which != null && !String.IsNullOrEmpty(which.ReadWarning);
            Label("PreviewTip").Foreground = App.Color(warning ? "#995100" : "#596D8C");
            Label("PreviewTip").Text = warning ? which.ReadWarning : showChat ? "仅含你的发言和正式答复。请删去敏感内容，并核对方案是否已实施。" : "编辑仅影响本次报告，原始对话和文件会保留。";
            Text.Text = which == null ? "" : showChat ? which.Dialogue : which.Text;
            Text.IsReadOnly = which == null || busy || mergedOnly;
            Text.IsUndoEnabled = false;
            Text.IsUndoEnabled = true;
            Text.ScrollToHome();
            Get<StackPanel>("Empty").Visibility = which == null || mergedOnly ? Visibility.Visible : Visibility.Collapsed;
            Label("EmptyTitle").Text = mergedOnly ? "重复摘录已合并" : "尚未选择工作区";
            Label("EmptyText").Text = mergedOnly ? "已在同组的其他目录中保留，本目录不会重复导入。" : "可单独选择对话或文件，只有讨论也能写进报告。";
            Label("Active").Text = which == null ? "勾选工作区后，可在这里编辑摘录" : which.DisplayDetail;
            Label("Active").ToolTip = which == null ? null : App.TitleTip(which.DisplayDetail + "\n" + which.Root);
            changing = false;
            Summary();
        }

        internal async Task Toggle(Workspace w, bool value)
        {
            await SetSources(w, value && w.Files.Count > 0, value && w.Chats.Count > 0, true);
        }

        internal async Task SetSources(Workspace w, bool files, bool chat, bool openChat, string[] requested = null)
        {
            if (busy || w.Hidden || privacy.Blocked(w.Root))
                return;
            var current = Selected.FirstOrDefault(x => Same(x.Root, w.Root));
            if (!files && !chat)
            {
                FileMaterial.PreserveRemovals(Selected);
                Selected.RemoveAll(x => Same(x.Root, w.Root));
                ReviewSelection();
                RenderList();
                Notice("已取消勾选，该工作区的对话和文件都不会参与生成。");
                return;
            }

            if (Selected.Any(x => x != current && Overlap(x.Root, w.Root)))
            {
                Notice("已选择此目录或它的上、下级目录。请保留其中一个，避免重复。", true);
                RenderList();
                return;
            }

            if (chat && requested == null && w.Chats.Count > 1 && (current == null || !current.HasChat))
            {
                var choose = new ChatChoice(View, w, null);
                if (choose.View.ShowDialog() != true)
                {
                    RenderList();
                    return;
                }
                requested = choose.SelectedIds();
            }
            string title = w.MatchingTitle(Get<TextBox>("Search").Text.Trim());
            SetBusy(true);
            Notice("正在本机读取所选工作区的" + (files && chat ? "对话摘录和工程文件" : chat ? "对话摘录" : "工程文件") + "…");
            try
            {
                var item = await Task.Run(() => Evidence.ReadSources(w, privacy, cancel.Token, files, chat, current, requested));
                if (closed)
                    return;
                if (!item.HasFiles && !item.HasChat)
                {
                    Notice(String.IsNullOrWhiteSpace(item.ReadWarning) ? "没有可用的区间素材。" : item.ReadWarning, true);
                    return;
                }

                item.UpdateDisplay(w, title);
                if (current != null && current.HasFiles && !files) FileMaterial.PreserveRemovals(Selected);
                if (current == null)
                    Selected.Add(item);
                else
                    Selected[Selected.IndexOf(current)] = item;
                ReviewSelection(item, openChat);
                Notice(String.IsNullOrEmpty(item.ReadWarning) ? "仅导入已勾选的来源。生成报告时才发送摘录。" : item.ReadWarning, !String.IsNullOrEmpty(item.ReadWarning));
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
                if (!closed)
                    Notice("无法提取所选素材，请刷新后重试。", true);
            }
            finally
            {
                if (!closed)
                {
                    SetBusy(false);
                    RenderList();
                }
            }
        }

        internal async Task Exclude(Workspace w, bool ask)
        {
            if (busy)
                return;
            if (ask && !w.Hidden && MessageBox.Show(View, "排除以下工作区及其子目录？\n\n" + w.MatchingTitle(Get<TextBox>("Search").Text.Trim()) + "\n" + w.Root + "\n\n将移除对应目录的摘录，保留工程文件。同一目录下的其他对话也会被排除。", "排除工作区", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            try
            {
                bool externalChange = privacy.Set(w.Root, !w.Hidden);
                PrivacyChanged = true;
                if (externalChange)
                    Selected.Clear();
                if (!w.Hidden)
                {
                    FileMaterial.PreserveRemovals(Selected);
                    NewlyExcluded.Add(w.Root);
                    Selected.RemoveAll(x => Overlap(w.Root, x.Root));
                }

                foreach (var item in Selected)
                    item.PrivacyStamp = privacy.Stamp;
                ReviewSelection();
                await Load(false);
                Notice(w.Hidden ? "已恢复，回到工作区列表后可自行勾选。" : "已排除该工程。后续扫描会跳过其中的文件。");
            }
            catch (Exception)
            {
                Notice("无法保存排除设置，请检查本机目录权限。", true);
            }
        }

        Button SourceButton(Workspace w, ImportItem selected, bool chat)
        {
            bool on = selected != null && (chat ? selected.HasChat : selected.HasFiles);
            string caption = chat ? "对话摘录" : "工程文件";
            int number = chat ? w.Chats.Count : w.FileCount;
            string shown = chat && on && selected.ChatIds != null && number > 1
                ? selected.ChatIds.Length + "/" + number : number.ToString("N0");
            string ink = on ? (chat ? "#2158C7" : "#096D62") : "#526581";
            var label = new StackPanel { Orientation = Orientation.Horizontal };
            var glyph = chat ? "M2,1 H12 Q14,1 14,3 V9 Q14,11 12,11 H6 L2,14 V11 Q0,11 0,9 V3 Q0,1 2,1 M3,5 H11 M3,8 H8"
                : "M1,1 H8 L12,5 V14 H1 Z M8,1 V5 H12 M4,8 H9 M4,11 H8";
            label.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(on ? "M1,6 L5,10 L13,2" : glyph),
                Stroke = App.Color(ink), StrokeThickness = on ? 1.8 : 1.25,
                StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center
            });
            label.Children.Add(new TextBlock { Text = caption, Margin = new Thickness(5, 0, 6, 0) });
            label.Children.Add(new TextBlock { Text = shown, FontWeight = FontWeights.SemiBold });
            var btn = new Button
            {
                Content = label,
                FontSize = 12,
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 3, 7, 0),
                Foreground = App.Color(ink),
                Background = App.Color(on ? (chat ? "#E1ECFF" : "#DDF5EE") : "#F3F6FA"),
                BorderBrush = Brushes.Transparent,
                ToolTip = (on ? "点击移除" : "点击选取") + caption + "。\n" + (chat ? "按消息时间筛选，包括截止日后仍更新的候选对话，请核对实际日期。" : "按本机最后修改时间筛选，数字为候选文件数。" + (w.Sampled ? "\n大工程按天择优保留 " + w.Files.Count.ToString("N0") + " 条文件信息供摘录。" : ""))
            };
            System.Windows.Automation.AutomationProperties.SetName(btn, (on ? "移除" : "读取") + caption + " " + w.Label);
            btn.Click += async delegate
            {
                bool files = selected != null && selected.HasFiles, talk = selected != null && selected.HasChat;
                await SetSources(w, chat ? files : !files, chat ? !talk : talk, chat ? !talk : files);
            };
            return btn;
        }

        static DockPanel ProjectMetadata(Workspace row, string[] roots)
        {
            string extra = row.Kind == "FPGA 构建" ? "FPGA · 推测关联" : row.Kind;
            if (row.HasBuild && extra == "")
                extra = "主工程";
            if (row.Titles.Count > 1 && extra == "")
                extra = "同目录 " + row.Titles.Count + " 条对话";
            if (!row.HasTitle && !row.Hidden)
                extra = "按目录名显示";
            if (row.MissingDirectory && !row.Hidden)
                extra = "仅对话 · 目录缺失";
            var meta = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            if (extra != "")
            {
                bool inferred = row.Kind == "FPGA 构建";
                var tag = new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 7, 0),
                    CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 2, 6, 2),
                    Background = App.Color(inferred ? "#FFF4E3" : row.HasBuild ? "#E7F5F1" : "#F0F3F8"),
                    Child = new TextBlock { Text = extra, Foreground = App.Color(inferred ? "#965409" : row.HasBuild ? "#187062" : "#596E89"),
                        FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis }
                };
                meta.Children.Add(tag);
            }
            string relative = row.Root;
            foreach (string r in roots)
                if (relative.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    relative = r.Substring(0, 2) + @"\…" + relative.Substring(r.Length);
                    break;
                }

            if (relative.Length > 32)
                relative = relative.Substring(0, 2) + @"\…\" + row.Label;
            if (row.CanRead)
            {
                var time = new TextBlock { Text = row.Hint, VerticalAlignment = VerticalAlignment.Center, Foreground = App.Color("#6C7F9B"), FontSize = 12, Margin = new Thickness(8, 0, 0, 0) };
                DockPanel.SetDock(time, Dock.Right);
                meta.Children.Add(time);
            }
            if (extra == "")
                meta.Children.Add(new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M1,2 Q1,1 2,1 H5 L7,3 H12 Q13,3 13,4 V10 Q13,11 12,11 H2 Q1,11 1,10 Z M1,5 H13"),
                    Stroke = App.Color("#8194B3"), StrokeThickness = 1.15, StrokeLineJoin = PenLineJoin.Round,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0)
                });
            meta.Children.Add(new TextBlock { Text = relative, VerticalAlignment = VerticalAlignment.Center, Foreground = App.Color("#627594"), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
            return meta;
        }

        internal void RenderList()
        {
            var list = Get<StackPanel>("List");
            list.Children.Clear();
            string q = Get<TextBox>("Search").Text.Trim();
            Label("SearchHint").Visibility = q == "" ? Visibility.Visible : Visibility.Collapsed;
            Btn("ClearSearch").Visibility = Get<TextBox>("Search").Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            Btn("ChatOnly").Visibility = hidden ? Visibility.Collapsed : Visibility.Visible;
            Btn("ChatOnly").Content = onlyDiscussion ? "返回全部" : "只看纯对话";
            Btn("ChatOnly").Background = App.Color(onlyDiscussion ? "#E8F0FF" : "#F8FAFE");
            Btn("ChatOnly").BorderBrush = App.Color(onlyDiscussion ? "#99BBFF" : "#DCE3F0");
            var candidates = Projects.Where(w => w.Hidden == hidden && (!hidden || privacy.Direct(w.Root)) &&
                (!onlyDiscussion || w.Chats.Count > 0 && w.Files.Count == 0)).ToList();
            // Only an unambiguous scan match can group two directories. Titles are not identities.
            var available = new HashSet<Workspace>(candidates);
            var groups = candidates.GroupBy(w => !hidden && available.Contains(w.BuildParent) ? w.BuildParent : w)
                .Where(group => group.Any(w => DisplayRow(w).Matches(q))).ToList();
            Label("Count").Text = hidden ? "已排除" : "工作区";
            Label("VisibleCount").Text = groups.Count.ToString();
            Btn("Hidden").Content = hidden ? "返回列表" : "已排除  " + Projects.Count(w => w.Hidden && privacy.Direct(w.Root));
            if (groups.Count == 0)
                list.Children.Add(new TextBlock { Text = hidden ? "没有匹配的排除项。" : onlyDiscussion ? "未找到匹配的纯对话工作区。点击“返回全部”可查看其他项目。" : q == "" ? "没找到所选日期有对话或文件改动的工程。可以添加其他目录。" : "没有匹配的工作区。", TextWrapping = TextWrapping.Wrap, Foreground = App.Color("#63718A"), Margin = new Thickness(6, 15, 6, 0) });
            var roots = WorkspaceScanner.Roots();
            foreach (var group in groups)
            {
                var row = group.Key;
                var card = ProjectRow(row, q, roots, false);
                var children = group.Where(w => w != row).ToList();
                if (children.Count != 0)
                {
                    var content = new StackPanel();
                    var primary = card.Child;
                    card.Child = content;
                    content.Children.Add(primary);
                    content.Children.Add(BuildList(row, children, q, roots));
                }
                list.Children.Add(card);
            }

            Summary();
        }

        StackPanel BuildList(Workspace main, List<Workspace> children, string q, string[] roots)
        {
            var panel = new StackPanel { Margin = new Thickness(27, 9, 0, 0) };
            bool reveal = q != "" && !main.Matches(q);
            if (reveal) children = children.Where(w => w.Matches(q)).ToList();
            bool open = reveal ? !foldedMatches.Contains(main.Root) : expanded.Contains(main.Root);
            int count = children.Count(w => Selected.Any(item => Same(item.Root, w.Root)));
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(open ? "M0,0 L4,4 L8,0" : "M2,0 L6,4 L2,8"),
                Stroke = App.Color("#5776A1"), StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round,
                Width = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0)
            });
            line.Children.Add(new TextBlock { Text = "关联工程  " + children.Count, FontWeight = FontWeights.SemiBold });
            line.Children.Add(new TextBlock
            {
                Text = count > 0 ? "已选 " + count : "按需勾选", Margin = new Thickness(10, 0, 0, 0),
                Foreground = App.Color(count > 0 ? "#235BD7" : "#637796")
            });
            var disclosure = new Button
            {
                Content = line, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 5, 9, 5),
                Background = App.Color("#EDF3FB"), Foreground = App.Color("#3B5782"), FontSize = 12,
                BorderBrush = Brushes.Transparent, ToolTip = "由 FPGA 报告推测关联。展开仅查看目录，勾选后才读取文件。"
            };
            System.Windows.Automation.AutomationProperties.SetName(disclosure,
                (open ? "收起" : "展开") + "关联工程 " + children.Count + "，已选 " + count);
            disclosure.Click += delegate
            {
                var state = reveal ? foldedMatches : expanded;
                if (!state.Add(main.Root)) state.Remove(main.Root);
                RenderList();
            };
            panel.Children.Add(disclosure);
            if (open)
                foreach (var child in children)
                    panel.Children.Add(ProjectRow(child, q, roots, true));
            return panel;
        }

        Border ProjectRow(Workspace row, string q, string[] roots, bool nested)
        {
            var name = DisplayRow(row);
            var current = Selected.FirstOrDefault(s => Same(s.Root, row.Root));
            string title = current != null && current.HasChat && q == "" ? current.DisplayName : name.MatchingTitle(q);
            bool chosen = current != null, focus = chosen && active == current;
            var item = new Border
            {
                Style = (Style)View.FindResource("Project"),
                Tag = focus ? "Active" : chosen ? "Chosen" : null
            };
            if (nested)
            {
                title = row.Label;
                item.Padding = new Thickness(8, 7, 5, 7);
                item.Margin = new Thickness(0, 6, 0, 0);
                item.CornerRadius = new CornerRadius(8);
            }
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var box = new CheckBox
            {
                IsChecked = chosen,
                IsEnabled = !hidden && row.CanRead,
                Visibility = hidden ? Visibility.Collapsed : Visibility.Visible,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 0, 9, 0),
                Cursor = Cursors.Hand,
                ToolTip = chosen ? "取消勾选此目录" : "选取此目录的可用来源，不影响其他目录"
            };
            System.Windows.Automation.AutomationProperties.SetName(box, "选择 " + title + " " + row.Kind + " (" + row.Label + ")");
            box.Click += async delegate
            {
                await Toggle(row, box.IsChecked == true);
            };
            grid.Children.Add(box);
            var body = new StackPanel
            {
                Background = Brushes.Transparent,
                Cursor = hidden ? Cursors.Arrow : Cursors.Hand,
                Margin = new Thickness(0, 0, 3, 0),
                ToolTip = App.TitleTip(hidden ? title + "\n" + row.Root : row.Tip)
            };
            ToolTipService.SetShowDuration(body, 30000);
            body.Children.Add(new TextBlock
            {
                Text = title, Margin = new Thickness(0, 0, 43, 0),
                FontWeight = chosen ? FontWeights.SemiBold : FontWeights.Normal,
                FontSize = 14, Foreground = App.Color("#1D304E"), TextWrapping = TextWrapping.Wrap,
                LineHeight = 21, MaxHeight = 42, TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (nested)
            {
                body.Children.Add(new TextBlock
                {
                    Text = "FPGA · 推测关联    " + row.Hint, Foreground = App.Color("#677C9B"), FontSize = 12,
                    Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis
                });
            }
            else body.Children.Add(ProjectMetadata(row, roots));
            if (!row.CanRead)
                body.Children.Add(new TextBlock { Text = row.Hint, FontSize = 12, Foreground = App.Color("#536784"), Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            if (!hidden)
                body.MouseLeftButtonUp += async delegate
                {
                    if (current != null)
                    {
                        current.UpdateDisplay(row, title);
                        Edit(current);
                        RenderList();
                    }
                    else if (row.CanRead)
                        await Toggle(row, true);
                };
            var wrap = new StackPanel();
            wrap.Children.Add(body);
            if (row.CanRead && !hidden)
            {
                var buttons = new WrapPanel
                {
                    Margin = new Thickness(0, 6, 0, 0)
                };
                if (row.Chats.Count > 0 || (current != null && current.HasChat))
                    buttons.Children.Add(SourceButton(row, current, true));
                if (row.Files.Count > 0 || (current != null && current.HasFiles))
                    buttons.Children.Add(SourceButton(row, current, false));
                if (row.Chats.Count > 1 && current != null && current.HasChat)
                {
                    var change = new Button
                    {
                        Content = "选对话", FontSize = 12, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 3, 0, 0), Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
                        ToolTip = "重新选择要纳入报告的对话"
                    };
                    change.Click += async delegate
                    {
                        var choose = new ChatChoice(View, row, current.ChatIds);
                        if (choose.View.ShowDialog() != true)
                            return;
                        var ids = choose.SelectedIds();
                        if (current.ChatIds != null && new HashSet<string>(ids).SetEquals(current.ChatIds))
                            return;
                        if (current.ChangedChat && MessageBox.Show(View, "重选会替换已编辑的对话摘录，请在导入前重新核对。继续吗？",
                            "重选对话", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                            return;
                        await SetSources(row, current.HasFiles, true, true, ids);
                    };
                    buttons.Children.Add(change);
                }
                wrap.Children.Add(buttons);
            }

            Grid.SetColumn(wrap, 1);
            Grid.SetColumnSpan(wrap, 2);
            grid.Children.Add(wrap);
            var exclude = new Button
            {
                Content = hidden ? "恢复" : "排除",
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(2, -2, 0, 0),
                FontSize = 12,
                Padding = new Thickness(5, 3, 5, 3),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                Foreground = App.Color(hidden ? "#215BDA" : "#6D7890"),
                ToolTip = hidden ? "恢复到候选列表" : "记住为私人目录，以后不扫描"
            };
            exclude.Click += async delegate
            {
                await Exclude(row, true);
            };
            Grid.SetColumn(exclude, 2);
            grid.Children.Add(exclude);
            item.Child = grid;
            return item;
        }
    }
}
