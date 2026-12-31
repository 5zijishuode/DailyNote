using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace DailyNote
{
    internal static partial class Tests
    {
        static void DateMenu(ComboBox original)
        {
            // Host a copy without a workspace scanner or a date-change confirmation dialog.
            var menu = new ComboBox { Tag = original.Tag, Width = original.Width,
                ItemsSource = original.ItemsSource, SelectedIndex = 3 };
            var host = new Window { Content = menu, Width = 220, Height = 100, ShowInTaskbar = false,
                Opacity = 0, ShowActivated = false, FontFamily = original.FontFamily, UseLayoutRounding = true };
            Assets.ApplyTheme(host);
            try
            {
                host.Show();
                host.UpdateLayout();
                host.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(delegate {}));
                menu.IsDropDownOpen = true;
                host.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(delegate {}));
                var popup = (System.Windows.Controls.Primitives.Popup)menu.Template.FindName("PART_Popup", menu);
                var surface = (FrameworkElement)popup.Child;
                surface.UpdateLayout();
                var current = (ComboBoxItem)menu.ItemContainerGenerator.ContainerFromIndex(3);
                Verify(popup.IsOpen && menu.Items.Count == 7 && surface.ActualWidth >= menu.ActualWidth - 1 &&
                    current != null && current.IsSelected &&
                    ((FrameworkElement)current.Template.FindName("Mark", current)).Visibility == Visibility.Visible,
                    "date popup opens with seven options and a check on the current date");
                var target = new RenderTargetBitmap((int)Math.Ceiling(surface.ActualWidth + surface.Margin.Left + surface.Margin.Right),
                    (int)Math.Ceiling(surface.ActualHeight + surface.Margin.Top + surface.Margin.Bottom), 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                target.Render(surface);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(target));
                using (var stream = File.Create("date-menu.png")) encoder.Save(stream);
                menu.SelectedIndex = 5;
                menu.IsDropDownOpen = false;
                Verify(!popup.IsOpen && !current.IsSelected && menu.SelectedIndex == 5, "new date selection persists after closing");
            }
            finally { host.Close(); }
        }

        static void WorkspaceLayout(Picker picker, string basis)
        {
            var start = (ComboBox)picker.View.FindName("StartDay");
            var end = (ComboBox)picker.View.FindName("EndDay");
            Verify(start.Template.FindName("PART_Popup", start) is System.Windows.Controls.Primitives.Popup &&
                end.Template.FindName("Calendar", end) is System.Windows.Shapes.Path &&
                ((FrameworkElement)end.Template.FindName("Calendar", end)).Visibility == Visibility.Visible,
                "both date controls use the shared picker template");
            DateMenu(start);
            var examples = new[] {
                "梳理客服回访流程与常见问题",
                "自助终端预约系统的跨门店排期、库存同步与高峰期异常处理方案评审",
                "自助终端预约系统的跨门店排期、库存同步与高峰期异常处理方案评审",
                "移动端组件库 · 交互验收",
                "数据看板导出与打印布局"
            };
            Workspace kiosk = null;
            for (int i = 0; i < examples.Length; i++)
            {
                string label = new[] { "访谈纪要", "kiosk", "kiosk-build", "mobile-kit", "dashboard" }[i];
                var row = new Workspace { Root = Path.Combine(basis, label), Label = label, Day = picker.Day,
                    HasBuild = i == 1, Kind = i == 2 ? "FPGA 构建" : "" };
                if (i == 1) kiosk = row;
                if (i == 2) row.BuildParent = kiosk;
                row.Titles.Add(examples[i]);
                var clock = picker.Day.AddDays(-i).AddHours(16 - i).AddMinutes(29);
                if (i != 2)
                    row.Chats.Add(new SidebarEntry { Id = "mock" + i, Title = row.Caption, Updated = new DateTimeOffset(clock).ToUnixTimeSeconds() });
                if (i > 0)
                    row.Files.AddRange(Enumerable.Repeat(new ChangedFile { When = clock }, i == 1 ? 3957 : i * 18));
                picker.Projects.Add(row);
            }
            picker.RenderList();
            Render(picker.View, "workspace-showcase", 1130, 755);
            var list = (StackPanel)picker.View.FindName("List");
            Verify((string)((Border)list.Children[0]).Tag == "Active" && ((Border)list.Children[1]).Tag == null,
                "highlight previewed project only");
            var search = (TextBox)picker.View.FindName("Search");
            search.Text = "kiosk";
            Verify(list.Children.Count == 1 && ((TextBlock)picker.View.FindName("VisibleCount")).Text == "1" &&
                picker.Selected.Count == 1, "workspace count follows grouped search without changing checked sources");
            search.Clear();
            Render(picker.View, "workspace-compact", 854, 506);
            var scroll = (ScrollViewer)picker.View.FindName("Scroll");
            var bar = (System.Windows.Controls.Primitives.ScrollBar)scroll.Template.FindName("PART_VerticalScrollBar", scroll);
            var track = (System.Windows.Controls.Primitives.Track)bar.Template.FindName("PART_Track", bar);
            var pill = (Border)track.Thumb.Template.FindName("Pill", track.Thumb);
            Verify(pill.ActualWidth <= 6 && pill.ActualWidth > 0 && bar.ActualWidth >= 12 && scroll.ScrollableHeight > 0,
                "slim thumb with a wide drag target on compact workspace list");
            scroll.ScrollToEnd();
            scroll.UpdateLayout();
            Verify(scroll.VerticalOffset > 0, "compact workspace can reach the final project");
        }

        static void WeekCases()
        {
            var today = DateTime.Today;
            var week = Period.Default(true);
            var first = today.AddDays(-6);
            Verify(week.First == first && week.Last == today && week.Current && !week.TodayOnly, "inclusive seven local dates");
            Verify(Failure(() => new Period(first.AddDays(-1), today, true)) is ArgumentOutOfRangeException &&
                Failure(() => new Period(today, first, false)) is ArgumentOutOfRangeException, "reject extended or reversed dates");
            Verify(!new Period(first.AddDays(-1), first, true).Current && !new Period(today, today.AddDays(1), false).Current, "past and future outside picker");
            var dailySaved = DraftFiles.Decode(DraftFiles.Encode(new[] { "小结", "", "" }, false, Period.Default(false)));
            Verify(dailySaved.Range.TodayOnly && !dailySaved.Range.Weekly, "round trip daily date and mode");
            var cross = new Period(new DateTime(2024, 12, 29), new DateTime(2025, 1, 4), true);
            Verify(cross.Range == "2024-12-29 至 2025-01-04", "range crosses year");
            var token = CancellationToken.None;
            string basis = Path.GetFullPath("week-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string work = Directory.CreateDirectory(Path.Combine(basis, "回访与预约")).FullName;
            string secret = Directory.CreateDirectory(Path.Combine(work, "excluded")).FullName;
            var prefs = new PrivateFolders(Path.Combine(basis, "exclude.txt"));
            prefs.Set(secret, true);
            File.WriteAllText(Path.Combine(secret, "report.md"), "excluded-proof");
            for (int i = 0; i <= 7; i++)
            {
                string file = Path.Combine(work, "report-" + i + ".md");
                File.WriteAllText(file, "预约流程检查记录，第 " + i + " 轮。");
                File.SetLastWriteTime(file, today.AddDays(-i));
            }
            var scanned = WorkspaceScanner.Inspect(work, today, prefs, token, first);
            Verify(scanned.Files.Count == 7 && scanned.Files.Min(f => f.When) == first, "file boundaries and excluded subfolder");
            var excerpt = Evidence.Make(scanned, prefs, token);
            Verify(week.Matches(excerpt.Copy()) && excerpt.Text.Contains(Period.Iso(first)) && !excerpt.Text.Contains("report-7") &&
                !excerpt.Text.Contains("excluded-proof"), "preserve range and label file dates");
            var before = WorkspaceScanner.Inspect(work, today.AddDays(-1), prefs, token, first);
            Verify(before.Files.Count == 6 && !WorkspaceScanner.ValidFile(before, scanned.Files.Single(f => f.When == today), prefs), "historical cutoff and revalidation");
            Verify(Failure(() => Evidence.ReadSources(before, prefs, token, true, false, excerpt)) is InvalidDataException,
                "cannot reuse preview from a different period");
            Verify(Failure(() => Dispatch(Writer.Run("", 2, false, token, new List<ImportItem>{ excerpt }))) is InvalidDataException,
                "weekly imports cannot bleed into daily default");
            string home = Path.Combine(basis.Length > 112 ? Path.GetTempPath() : basis, "qa-chat-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string dir = Directory.CreateDirectory(Path.Combine(home, "sessions", "2025", "01", "01")).FullName;
            try
            {
                TitleIndex.FixtureHome = home;
                var chat = Dummy(dir, work, "预约体验改进（示例）", new[] {
                    Msg(first.AddSeconds(-1), "user", "OUTSIDE"),
                    EventAt(first, "event_msg", new { type = "user_message", message = "首日回访反馈" }),
                    Msg(today.AddDays(-2), "user", "调整了预约说明"),
                    Msg(today.AddSeconds(-1), "user", "昨日反馈复核"),
                    Msg(today, "user", "当日补充问题") });
                MakeIndex(Path.Combine(home, "state_99.sqlite"), Row(chat));
                var picker = new Picker(null, new List<ImportItem>(), new List<string> { work }, prefs);
                Dispatch(picker.ChangeRange(first, today.AddDays(-1)));
                var w = picker.Projects.Single(x => x.Root == work);
                Dispatch(picker.Toggle(w, true));
                var item = picker.Selected.Single();
                Verify(item.Dialogue.Contains("首日回访反馈") && item.Dialogue.Contains("昨日反馈复核") &&
                    !item.Dialogue.Contains("OUTSIDE") && !item.Dialogue.Contains("当日补充问题"), "historical chat in a thread updated later, local midnight and mixed formats");
                Verify(((ComboBox)picker.View.FindName("StartDay")).SelectedIndex == 0 &&
                    ((ComboBox)picker.View.FindName("EndDay")).SelectedIndex == 5, "picker reflects custom dates");
                var next = new Picker(null, picker.Selected, new List<string> { work }, prefs, week);
                Verify(next.Selected.Count == 0, "different dates require fresh consent");
                Dispatch(next.Load(false));
                Dispatch(next.Toggle(next.Projects.Single(x => x.Root == work), true));
                Verify(next.Selected.Single().Dialogue.Contains("当日补充问题"), "seven day chat includes last day");
                Render(next.View, "week-picker", 1050, 705);
                WorkspaceLayout(next, basis);
                var prompt = Writer.Prompt("", 2, true, next.Selected, week);
                Verify(prompt.Contains("本周总结") && prompt.Contains("下周计划") && prompt.Contains(week.Range) &&
                    !prompt.Contains("预约体验改进") && !prompt.Contains("excluded-proof") && !prompt.Contains("OUTSIDE"), "weekly prompt privacy and time scope");
                var counts = WeekImage.Count(week, next.Selected);
                Verify(counts.Length == 7 && counts[0] >= 1 && counts[6] >= 1, "day counts based on dated excerpts");
                next.Selected[0].Dialogue = "";
                next.Selected[0].Text = "";
                Verify(WeekImage.Count(week, next.Selected).Sum() == 0, "edited-out data excluded from chart");
                picker.View.Close();
                next.View.Close();
            }
            finally { TitleIndex.FixtureHome = null; }

            Verify(Draft.Parse(Fixture, Writer.Example, true, "", true).Suggested, "tomorrow is not a confirmed weekly plan");
            Verify(!Draft.Parse(Fixture.Replace("明天", "下周"), Writer.Example.Replace("明天", "下周"), true, "", true).Suggested &&
                Draft.Parse(JSON, "下周暂无计划", true, "", true).Tomorrow == "", "weekly plans respect explicit commitments and exclusions");
            Get<RadioButton>("WeekMode").IsChecked = true;
            Verify(ui.Range.Weekly && Get<Button>("Feishu").Visibility == Visibility.Collapsed && !Get<Button>("DrawWeek").IsEnabled,
                "switching hides daily submission and prevents empty PNG");
            Press("Sample");
            Verify(Get<Button>("DrawWeek").IsEnabled && Get<TextBlock>("PlanLabel").Text == "下周计划", "weekly sample ready");
            Render(ui.MainWindow, "weekly", 1120, 740);
            Render(ui.MainWindow, "weekly-small", 864, 571);
            string copied = "";
            ui.ClipboardOutput = s => copied = s;
            Press("CopyAll");
            Verify(copied.Contains("工作周报") && copied.Contains("下周计划") && copied.Contains(week.Range), "weekly clipboard and period");
            var draft = DraftFiles.Decode(ui.ExportDraft());
            Verify(draft.Range.Weekly && draft.Range.Range == week.Range && draft.Values[1] != "", "weekly draft round trip");
            Verify(DraftFiles.Decode(DraftFiles.Encode(new[] { "本周进度\r\n下周计划", "建议", "" }, true, week)).Pending,
                "weekly draft preserves unconfirmed plan");
            var image = WeekImage.Draw(week, draft.Values, new[] { 3, 5, 2, 0, 8, 4, 3 }, true);
            WeekImage.Save(image, "week-card.png");
            Verify(image.PixelWidth == 1520 && new BitmapImage(new Uri(Path.GetFullPath("week-card.png"))).PixelHeight == image.PixelHeight
                && WeekImage.Draw(week, draft.Values, null, true).PixelHeight < image.PixelHeight, "PNG encoding and chart-free manual notes");
            var longImage = WeekImage.Draw(week, new[] { new string('测', 500), "", "" }, null, false);
            Verify(longImage.PixelHeight > WeekImage.Draw(week, new[] { "一行", "", "" }, null, false).PixelHeight + 300,
                "long report wraps in single-column image");
            Verify(Failure(() => WeekImage.Draw(week,
                new[] { new string('测', 12001), "", "" }, null, false)) is InvalidDataException,
                "oversize export is refused without truncation");
            var path = Path.Combine(basis, "test-layout.json");
            var editor = new TemplateEditor(ui.Layouts, draft.Values, "", week.Last, path, week.First);
            ((TextBox)editor.View.FindName("Pattern")).Text = "{{起始日期}} / {{截止日期}}\r\n{{本周总结}}\r\n{{下周计划}}";
            Verify(editor.Commit() && LayoutBook.Read(path, true).Active.Render(draft.Values, week.Last, week.First).StartsWith(Period.Iso(first)),
                "weekly custom template persists with both dates");
            editor.View.Close();
            Get<TextBox>("Notes").Text += "改动";
            Verify(!Get<Button>("DrawWeek").IsEnabled, "stale weekly draft cannot be drawn");
            Press("Clear");
            Press("Back");
            Verify(ui.Range.Weekly && !Get<Button>("DrawWeek").IsEnabled, "undo preserves weekly scope and stale status");
            Press("Clear");
            Get<RadioButton>("DailyMode").IsChecked = true;
            Verify(ui.Range.TodayOnly && Get<Button>("Feishu").IsEnabled && Get<TextBlock>("SummaryLabel").Text == "今日总结",
                "daily mode restored independently");
        }
    }
}
