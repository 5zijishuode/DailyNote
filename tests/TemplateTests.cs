using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace DailyNote
{
    internal static partial class Tests
    {
        static void TemplateCases()
        {
            string file = Path.Combine(Environment.CurrentDirectory, "fixture-layouts.json");
            var date = DateTime.Today;
            var values = new[] { Get<TextBox>("Field0").Text, Get<TextBox>("Field1").Text, Get<TextBox>("Field2").Text };
            Verify(values.All(x => !String.IsNullOrEmpty(x)) && Get<Button>("Layouts").IsEnabled, "offline demo opens populated without calls");
            Render(ui.MainWindow, "demo", 1120, 740);
            Render(ui.MainWindow, "small-demo", 864, 571);
            var builtins = Layout.Builtins();
            var blank = new[] { "", "", "" };
            Verify(builtins[0].Render(new[] { "完成", "", "" }, date) == "今日总结\r\n完成", "default skips empty fields");
            Verify(builtins[2].Missing(values) == Draft.Names[2] && !builtins[2].HasBody(new[] { "", "", "帮助" }), "template omissions are explicit");
            Verify(builtins[3].Render(values, date).StartsWith("## 工作日报"), "markdown format");
            var editor = new TemplateEditor(new LayoutBook(), values, "", date, file);
            var win = editor.View;
            var list = (ComboBox)win.FindName("List");
            var title = (TextBox)win.FindName("TitleBox");
            var pattern = (TextBox)win.FindName("Pattern");
            var preview = (TextBox)win.FindName("Preview");
            var export = (Button)win.FindName("Export");
            list.SelectedIndex = 1;
            Verify(preview.Text == builtins[1].Render(values, date) && export.IsEnabled, "live preview mirrors rendered text");
            string copiedPreview = null;
            editor.CopyText = x => copiedPreview = x;
            ((Button)win.FindName("CopyPreview")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Verify(copiedPreview == preview.Text && !File.Exists(file), "copy formatted preview without persisting report");
            list.SelectedIndex = 2;
            list.SelectedIndex = 1;
            Render(win, "templates", 1010, 665);
            Render(win, "small-templates", 764, 480);
            pattern.Text = "周报 {{错误}}";
            Verify(!export.IsEnabled && !((Button)win.FindName("Apply")).IsEnabled && !editor.Commit(), "unknown marker stops export and save");
            pattern.Text = "没有栏目 {{日期}}";
            Verify(!editor.Commit(), "at least one report field required");
            pattern.Text = "记录 {{今日总结}} {{时间";
            Verify(!editor.Commit(), "unclosed token rejected");
            title.Text = "客户服务";
            pattern.Text = "  今日 {{日期}}  {{星期}}\r\n【进度】\r\n{{今日总结}}\r\n【支持】{{需要协调与帮助}}\r\n【计划】\r\n{{明日计划}}\r\n";
            ((ComboBox)win.FindName("Empty")).SelectedIndex = 1;
            Render(win, "custom", 1010, 665);
            Verify(editor.Commit() && editor.Book.Custom.Count == 1, "save custom template by name");
            var reload = LayoutBook.Read(file);
            Verify(!reload.Unreadable && reload.Selected == "客户服务" && reload.Active.Pattern == pattern.Text, "remember template after restart");
            Verify(!File.ReadAllText(file).Contains(values[0].Substring(0,6)) && !Writer.Prompt("手写", 2, true).Contains("【进度】"), "no report in settings or template in model request");
            string result = reload.Active.Render(new[] { "{{明日计划}}", "跟进", "" }, new DateTime(2024, 2, 29));
            Verify(result == "  今日 2024-02-29  星期四\r\n【进度】\r\n{{明日计划}}\r\n【支持】无\r\n【计划】\r\n跟进\r\n", "fixed spaces, blank policy, leap date and no recursion");
            ui.Layouts = reload;
            string capture = "";
            ui.ClipboardOutput = x => capture = x;
            Press("CopyAll");
            Verify(capture == preview.Text, "full copy is identical to preview");
            Press("Copy0");
            Verify(capture == values[0], "single-field copy remains plain");
            Verify(DraftFiles.Decode(ui.ExportDraft()).Values.SequenceEqual(values), "editable drafts independent of final layout");
            Get<TextBox>("Field0").Text = "新进度";
            Press("CopyAll");
            Verify(capture.Contains("新进度") && !capture.Contains(values[0]), "edits refresh copied template");
            Get<TextBox>("Field0").Text = values[0];
            var locked = new TemplateEditor(reload, values, "确认计划", date, file);
            Verify(!((Button)locked.View.FindName("Export")).IsEnabled && !((TextBox)locked.View.FindName("Preview")).IsEnabled, "no export of pending or stale preview");
            var empty = new TemplateEditor(reload, blank, "", date, file);
            Verify(!((Button)empty.View.FindName("Export")).IsEnabled, "sample-only preview not exportable");
            var copy = new TemplateEditor(reload, values, "", date, file);
            ((Button)copy.View.FindName("Clone")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Verify(copy.Commit() && LayoutBook.Read(file).Custom.Count == 2 && reload.Custom.Count == 1, "independent template copies");
            var modified = new TemplateEditor(reload, values, "", date, file);
            ((TextBox)modified.View.FindName("Pattern")).Text = "{{今日总结}}";
            Verify(modified.Commit() && modified.Book.Custom.Count == 1 && modified.Book.Active.Pattern == "{{今日总结}}", "update custom template in place");
            File.WriteAllText(file, "{bad");
            Verify(LayoutBook.Read(file).Unreadable && LayoutBook.Read(file).Active.Automatic && File.ReadAllText(file) == "{bad", "invalid template file preserved");
            var ordered = new Layout { Name = "检查编号", Pattern = "{{今日总结}}", Empty = "", ListStyle = 1 };
            string[] numbers = { "1、库存 62 件\r\n2、待复核\r\n0.5 mm\r\n-18 度", "", "" };
            Verify(ordered.Render(numbers, date) == "1. 库存 62 件\r\n2. 待复核\r\n3. 0.5 mm\r\n4. -18 度", "list conversion preserves quantities and negative numbers");
            ordered.ListStyle = 5;
            Verify(ordered.Render(numbers, date).StartsWith("库存 62 件\r\n待复核"), "remove only actual list markers");
            Verify(builtins[3].Render(numbers, date).Contains("- 待复核"), "markdown list formatting");
            Verify(!((Button)locked.View.FindName("CopyPreview")).IsEnabled && !((TextBox)locked.View.FindName("Preview")).Text.Contains(values[0]), "stale copy cannot use preview");
            var actual = new TemplateEditor(new LayoutBook(), values, "", date, file);
            actual.View.ShowActivated = false;
            actual.View.ShowInTaskbar = false;
            actual.View.Opacity = 0;
            actual.View.ContentRendered += delegate {
                var picker = (ComboBox)actual.View.FindName("List");
                picker.IsDropDownOpen = true;
                picker.SelectedIndex = 1;
                picker.IsDropDownOpen = false;
                var box = (TextBox)actual.View.FindName("Pattern");
                box.Select(0, box.Text.Length);
                var button = (Button)((WrapPanel)actual.View.FindName("Tokens")).Children[0];
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ((ComboBox)actual.View.FindName("Lists")).SelectedIndex = 3;
                ((Button)actual.View.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            Verify(actual.View.ShowDialog() == true && LayoutBook.Read(file).Active.ListStyle == 3 &&
                LayoutBook.Read(file).Active.Pattern == "{{今日总结}}", "WPF edit, token insertion, list selection and apply across restart");
            ui.Layouts = new LayoutBook();
        }
    }
}
