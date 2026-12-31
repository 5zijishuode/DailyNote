using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace DailyNote
{
    internal static partial class Tests
    {
        static IEnumerable<T> VisibleElements<T>(DependencyObject root) where T : FrameworkElement
        {
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<FrameworkElement>())
            {
                if (child.Visibility != Visibility.Visible) continue;
                if (child is T) yield return (T)child;
                foreach (var element in VisibleElements<T>(child)) yield return element;
            }
        }

        static void LinkedWorkspaces()
        {
            var token = CancellationToken.None;
            var basis = Directory.CreateDirectory("mock-related").FullName;
            var privacy = new PrivateFolders(Path.Combine(basis, "local.txt"));
            var rows = new List<Workspace>();
            foreach (var dir in new[] { "prototype", "run-alpha", "run-beta" })
            {
                var root = Path.Combine(basis, dir);
                var reports = Directory.CreateDirectory(dir == "prototype" ? Path.Combine(root, "outputs", "proof") : root).FullName;
                foreach (var file in new[] { "pins.rpt", "usage.rpt", "drc.rpt", "timing.rpt" })
                {
                    var result = dir == "run-beta" && file == "drc.rpt" ? "FAIL" : "PASS";
                    File.WriteAllText(Path.Combine(reports, file), (result + " " + file + " board checks").PadRight(18000));
                }
                if (root == reports) File.WriteAllText(Path.Combine(root, "board.xpr"), "configuration");
                rows.Add(WorkspaceScanner.Inspect(root, DateTime.Today, privacy, token));
            }
            var main = rows[0];
            var alpha = rows[1];
            var beta = rows[2];
            TitleIndex.Assign(rows, new[] { new SidebarEntry { Root = main.Root, Title = "测试终端 · 时序与接口验证（示例）" } }, token);
            var picker = new Picker(null, new List<ImportItem>(), new List<string>(), privacy);
            picker.Projects = new List<Workspace> { beta, main, alpha };
            picker.RenderList();
            var list = (StackPanel)picker.View.FindName("List");
            Verify(list.Children.Count == 1 && VisibleElements<CheckBox>(list).Count() == 1 &&
                VisibleElements<TextBlock>(list).Count(t => t.Text == main.Caption) == 1 && picker.Selected.Count == 0,
                "two inferred builds collapse under a single unchecked project by default");
            Render(picker.View, "linked-closed", 1080, 696);
            var expand = VisibleElements<Button>(list).SingleOrDefault(button => AutomationProperties.GetName(button).Contains("展开关联工程"));
            Verify(expand != null, "project exposes an accessible disclosure for the two builds");
            expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Verify(VisibleElements<CheckBox>(list).Count() == 3 && VisibleElements<TextBlock>(list).Any(t => t.Text == alpha.Label) &&
                VisibleElements<TextBlock>(list).Any(t => t.Text == beta.Label) && picker.Selected.Count == 0,
                "expanding shows both folder names without importing either");
            Dispatch(picker.Toggle(main, true));
            Verify(picker.Selected.Single().Root == main.Root && VisibleElements<CheckBox>(list).Count() == 3,
                "main selection keeps the disclosure open without selecting its builds");
            Render(picker.View, "linked-open", 1080, 696);
            VisibleElements<Button>(list).Single(b => AutomationProperties.GetName(b).Contains("收起关联工程"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var search = (TextBox)picker.View.FindName("Search");
            search.Text = "run-alpha";
            Verify(VisibleElements<TextBlock>(list).Any(t => t.Text == "run-alpha") &&
                !VisibleElements<TextBlock>(list).Any(t => t.Text == "run-beta") && picker.Selected.Count == 1,
                "search reveals just the matching child with its parent, without selecting it");
            search.Clear();
            Verify(VisibleElements<CheckBox>(list).Count() == 1, "clearing a search restores the collapsed group");
            Dispatch(picker.Toggle(alpha, true));
            Dispatch(picker.Toggle(beta, true));
            string payload = Writer.Payload("", false, picker.Selected);
            Verify(payload.Split(new[] { "PASS timing.rpt board checks" }, StringSplitOptions.None).Length == 2 &&
                payload.Contains("FAIL drc.rpt board checks") && payload.Contains("PASS drc.rpt board checks") &&
                !picker.Selected.Single(x => x.Root == alpha.Root).Text.Contains("PASS timing.rpt board checks"),
                "identical file excerpts appear once in preview and import, different results survive despite identical metadata");
            Dispatch(picker.Toggle(main, false));
            Verify(picker.Selected.First(x => x.Root == alpha.Root).Text.Contains("PASS timing.rpt board checks") &&
                !picker.Selected.First(x => x.Root == beta.Root).Text.Contains("PASS timing.rpt board checks"),
                "deselecting the original restores its excerpt once in the remaining builds");
            Dispatch(picker.Toggle(main, true));
            var total = ((TextBlock)picker.View.FindName("Total")).Text;
            payload = Writer.Payload("", false, picker.Selected);
            Verify(!payload.Contains("项目 2") && !payload.Contains("run-beta") && !payload.Contains("prototype") &&
                payload.Contains("FAIL drc.rpt board checks") && total.Contains("1 个工作区") && total.Contains("3 个目录") && total.Contains("合并") &&
                ((Button)picker.View.FindName("Import")).IsEnabled,
                "picker and model agree on a single anonymous project, three directories and the merge status");
            expand = VisibleElements<Button>(list).Single(b => AutomationProperties.GetName(b).Contains("展开关联工程"));
            expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            picker.Edit(picker.Selected.Single(x => x.Root == beta.Root), false);
            picker.RenderList();
            Render(picker.View, "linked-preview", 1130, 755);
            Render(picker.View, "linked-small", 854, 506);
            var preview = (TextBox)picker.View.FindName("Excerpt");
            preview.AppendText("\r\n已复查该次失败原因。");
            Dispatch(picker.Toggle(main, false));
            Dispatch(picker.Toggle(alpha, false));
            string remaining = picker.Selected.Single().Text;
            Verify(remaining.Contains("已复查该次失败原因") && remaining.Contains("PASS timing.rpt board checks"),
                "an edited child keeps the local text and recovers shared entries when both owners are removed");
            Dispatch(picker.Toggle(beta, false));
            Dispatch(picker.Toggle(main, true));
            Dispatch(picker.Toggle(alpha, true));
            Dispatch(picker.Toggle(beta, true));
            var previewPayload = Writer.Payload("", false, picker.Selected);
            Verify(previewPayload.Split(new[] { "board.xpr" }, StringSplitOptions.None).Length == 2 &&
                previewPayload.Split(new[] { "pins.rpt" }, StringSplitOptions.None).Length == 2,
                "a shared name-only entry appears once even when the remaining filenames in each index differ");
            picker.Edit(picker.Selected.Single(x => x.Root == main.Root), false);
            preview.Text = preview.Text.Replace("PASS timing.rpt board checks", "用户已移除该项");
            Dispatch(picker.Toggle(main, false));
            Verify(!Writer.Payload("", false, picker.Selected).Contains("PASS timing.rpt board checks") &&
                Writer.Payload("", false, picker.Selected).Contains("PASS usage.rpt board checks"),
                "deselecting an edited directory never resurrects its deleted text through selected copies");
            string longNote = "交叉复测的结论编号 Q21。" + String.Concat(Enumerable.Repeat("信号正常，后续需要复测。", 170));
            File.WriteAllText(Path.Combine(main.Root, "复测报告.md"), longNote);
            File.WriteAllText(Path.Combine(alpha.Root, "复测报告.md"), longNote);
            for (int i = 0; i < 11; i++)
            {
                var extra = Directory.CreateDirectory(Path.Combine(alpha.Root, "outputs", "round" + i));
                File.WriteAllText(Path.Combine(extra.FullName, "汇总报告.md"), "完成测试轮次 " + i);
            }
            var week = Period.Default(true);
            var parents = new[] { main.Root, alpha.Root }.Select(path =>
                WorkspaceScanner.Inspect(path, week.Last, privacy, token, week.First)).ToList();
            TitleIndex.Assign(parents, new[] { new SidebarEntry { Root = main.Root, Title = "周计划" } }, token);
            var weekly = new Picker(null, new List<ImportItem>(), new List<string>(), privacy, week);
            weekly.Projects = parents;
            foreach (var project in parents) Dispatch(weekly.Toggle(project, true));
            Verify(Writer.Payload("", false, weekly.Selected, week).Split(new[] { "交叉复测的结论编号" }, StringSplitOptions.None).Length == 2,
                "identical long reports with different weekly display budgets count once");
            weekly.View.Close();
            var application = new App();
            application.ApplySources(picker.Selected);
            var regrouped = ImportItem.Clone(picker.Selected);
            regrouped[0].ParentRoot = null;
            Verify(!application.RefreshDisplay(regrouped), "regrouping identical visible text invalidates an old draft");
            Verify(((TextBlock)application.MainWindow.FindName("ProjectCaption")).Text == "已选 1 个工作区",
                "one project on the main screen even with only sibling builds selected");
            application.ApplySources(new List<ImportItem>());
            application.MainWindow.Close();
            picker.Added.AddRange(rows.Select(r => r.Root));
            Dispatch(picker.Exclude(beta, false));
            Verify(privacy.Blocked(beta.Root) && !privacy.Blocked(alpha.Root) &&
                picker.Selected.Single().Root == alpha.Root &&
                !Writer.Payload("", false, picker.Selected).Contains("FAIL drc.rpt board checks"),
                "excluding a selected build removes just that directory and its unique results");
            var sameTitle = new[] { main, alpha };
            TitleIndex.Assign(rows, sameTitle.Select(w => new SidebarEntry { Root = w.Root, Title = "同名独立工作区" }), token);
            picker.Projects = sameTitle.ToList();
            picker.RenderList();
            Verify(list.Children.Count == 2 && alpha.BuildParent == null,
                "an independent chat keeps a separate card even with an identical title");
            picker.View.Close();
        }
    }
}
