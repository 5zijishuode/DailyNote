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
