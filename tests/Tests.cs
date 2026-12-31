using System;
using System.Windows;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;

namespace DailyNote
{
    internal static partial class Tests
    {
        static int count = 0;
        static App ui;
        static void TitleCases()
        {
            var token = CancellationToken.None;
            var left = new Workspace
            {
                Root = Path.Combine(WorkspaceScanner.Roots()[0], @"2026-05-01\demo"),
                Label = "demo"
            };
            var right = new Workspace
            {
                Root = Path.Combine(WorkspaceScanner.Roots()[0], @"2026-05-02\demo"),
                Label = "demo"
            };
            var hidden = new Workspace
            {
                Root = Path.Combine(WorkspaceScanner.Roots()[0], @"2026-05-03\demo"),
                Label = "demo",
                Hidden = true
            };
            var generic = new Workspace
            {
                Root = Path.Combine(WorkspaceScanner.Roots()[0], @"2026-05-01\new-chat"),
                Label = "new-chat"
            };
            var all = new List<Workspace>
            {
                left,
                right,
                hidden,
                generic
            };
            var list = new List<SidebarEntry>
            {
                new SidebarEntry
                {
                    Root = @"\\?\" + left.Root.ToUpperInvariant() + @"\",
                    Title = "控制器版本检查",
                    Updated = 3
                },
                new SidebarEntry
                {
                    Root = left.Root,
                    Title = "总线分析-LOCAL-ONLY",
                    Updated = 2,
                    Pinned = true
                },
                new SidebarEntry
                {
                    Root = left.Root,
                    Title = "控制器版本检查",
                    Updated = 1
                },
                new SidebarEntry
                {
                    Root = hidden.Root,
                    Title = "excluded-local-only"
                },
                new SidebarEntry
                {
                    Root = @"D:\somewhere-else\2026-05-02\demo",
                    Title = "wrong-root"
                }
            };
            string docs = WorkspaceScanner.Roots().FirstOrDefault(x => !x.Equals(WorkspaceScanner.Roots()[0], StringComparison.OrdinalIgnoreCase));
            if (docs != null)
            {
                list.Add(new SidebarEntry { Root = Path.Combine(docs, @"2026-05-01\demo"), Title = "old-side" });
                list.Add(new SidebarEntry { Root = Path.Combine(docs, @"2026-05-01\new-chat"), Title = "wrong-generic" });
            }

            TitleIndex.Assign(all, list, token);
            Verify(left.Caption == "总线分析-LOCAL-ONLY" && left.Titles.Count == 2, "pinned first, names de-duplicated and exact drive wins");
            Verify(left.Matches("版本") && left.MatchingTitle("版本") == "控制器版本检查" && left.Matches("local-only"), "non-primary conversation searchable within one workspace");
            Verify(!right.HasTitle && !right.Matches("分析") && right.Caption == "demo" && !generic.HasTitle, "leaf names, unrelated roots and generic chats cannot cross-match");
            Verify(!hidden.HasTitle && hidden.Titles.Count == 0 && !hidden.Matches("excluded-local-only"), "hidden titles isolated from search");
            Verify(TitleIndex.Normalize("//?/D:/Projects/工作区/") == @"D:\Projects\工作区" && TitleIndex.Normalize("relative") == "", "Windows path normalization");
            if (docs != null)
            {
                list.Add(new SidebarEntry { Root = Path.Combine(docs, @"2026-05-02\demo"), Title = "迁移过的项目" });
                TitleIndex.Assign(all, list, token);
                Verify(right.Caption == "迁移过的项目" && right.Kind == "迁移目录", "drive migration requires matching date and non-generic slug");
                var original = new Workspace
                {
                    Root = Path.Combine(docs, @"2026-05-02\demo"),
                    Label = "demo"
                };
                all.Add(original);
                TitleIndex.Assign(all, list, token);
                Verify(!right.HasTitle && original.HasTitle, "two live copies never assumed to be the same workspace");
            }

            var source = new ImportItem
            {
                Root = left.Root,
                Name = left.Label,
                Text = "已复核工程参数。",
                Day = DateTime.Today
            };
            source.UpdateDisplay(left);
            var before = Writer.Prompt("", 2, true, new List<ImportItem> { source });
            Verify(!before.Contains("LOCAL-ONLY") && source.DisplayName.Contains("LOCAL-ONLY"), "local title stays outside model input");
            ui.ApplySources(new List<ImportItem> { source });
            Get<TextBox>("Field0").Text = "保留现有稿件";
            list[1].Title = "重命名后的工程";
            TitleIndex.Assign(all, list, token);
            source.UpdateDisplay(left);
            Verify(ui.RefreshDisplay(new List<ImportItem> { source }) && Get<TextBlock>("InputIntro").Text == "重命名后的工程" && Get<TextBox>("Field0").Text == "保留现有稿件", "renaming refreshes titles without discarding existing draft");
            Verify(Writer.Prompt("", 2, true, ui.sources) == before, "renaming cannot change model payload");
            Get<TextBox>("Field0").Text = "";
            Press("DropSources");
            var a = new Workspace
            {
                Root = @"D:\build\a",
                Label = "a"
            };
            var b = new Workspace
            {
                Root = @"D:\build\b",
                Label = "b"
            };
            var hw = new Workspace
            {
                Root = @"D:\build\loose",
                Label = "loose"
            };
            var arr = new List<Workspace>
            {
                a,
                b,
                hw
            };
            var names = new List<SidebarEntry>
            {
                new SidebarEntry
                {
                    Root = a.Root,
                    Title = "工程 A"
                },
                new SidebarEntry
                {
                    Root = b.Root,
                    Title = "工程 B"
                }
            };
            hw.Files.Add(new ChangedFile { Name = "board.bit", Ext = "bit" });
            foreach (var name in new[]
            {
                "pins.rpt",
                "usage.rpt",
                "drc.rpt",
                "timing.rpt"
            })
            {
                a.Files.Add(new ChangedFile { Name = name, Rel = "outputs/proof/" + name, Size = 20000, When = DateTime.Today });
                hw.Files.Add(new ChangedFile { Name = name, Rel = name, Size = 20000, When = DateTime.Today.AddSeconds(15) });
            }

            TitleIndex.Assign(arr, names, token);
            Verify(hw.HasTitle && hw.Caption == a.Caption && hw.Kind == "FPGA 构建", "strong build match without reading source files");
            hw.Files.Last().When = DateTime.Today.AddMinutes(5);
            TitleIndex.Assign(arr, names, token);
            Verify(!hw.HasTitle, "weak or stale build match falls back to folder");
            hw.Files.Last().When = DateTime.Today;
            b.Files.AddRange(a.Files);
            TitleIndex.Assign(arr, names, token);
            Verify(!hw.HasTitle && !a.HasBuild && !b.HasBuild, "ambiguous builds stay unlinked");
            names.Add(new SidebarEntry { Root = hw.Root, Title = "独立构建对话" });
            TitleIndex.Assign(arr, names, token);
            Verify(hw.Caption == "独立构建对话" && hw.Kind == "", "direct build title always wins");
            string missing = Path.Combine(Environment.CurrentDirectory, Guid.NewGuid().ToString("N") + ".sqlite");
            Verify(TitleIndex.ReadFile(missing, all, token).Count == 0 && !File.Exists(missing), "absent title index never created");
            TitleIndex.Assign(all, new SidebarEntry[0], token);
            Verify(!left.HasTitle && left.Caption == "demo", "no stale names when index disappears");
        }

        static void CheckImports(bool useAI)
        {
            string basis = Path.Combine(Environment.CurrentDirectory, "fixture-" + Guid.NewGuid().ToString("N"));
            var day = DateTime.Today;
            var token = CancellationToken.None;
            var p = new PrivateFolders(Path.Combine(basis, "privacy-test.txt"));
            var project1 = Path.Combine(basis, "控制器联调");
            var project2 = Path.Combine(basis, "信号采集");
            var project3 = Path.Combine(basis, "非工作目录");
            foreach (string d in new[]
            {
                project1,
                project2,
                project3
            })
                Directory.CreateDirectory(d);
            string outputs = Path.Combine(project1, "outputs", "时序测试");
            Directory.CreateDirectory(outputs);
            File.WriteAllText(Path.Combine(outputs, "测试报告.md"), "控制器升级核对。版本 R3 的发送间隔从 15 ms 缩短到 12 ms。共测试 30 轮，有 2 轮时序检查失败，原因正在排查。仅做模拟器回放，未上板。\nBearer dummy-secret-token\npassword=forbidden\n联系 supplier@test.invalid\nC:\\machine\\privatefile.txt");
            string old = Path.Combine(project1, "昨日.md");
            File.WriteAllText(old, "yesterday-body");
            File.SetLastWriteTime(old, day.AddHours(-1));
            string ignored = Path.Combine(project1, "node_modules");
            Directory.CreateDirectory(ignored);
            File.WriteAllText(Path.Combine(ignored, "README.md"), "library-noise");
            File.WriteAllText(Path.Combine(project1, "token.json"), "forbidden");
            File.WriteAllText(Path.Combine(project1, "abs.c"), "int calculateSpeed(){return 4;} // raw-body-not-allowed");
            File.WriteAllText(Path.Combine(project2, "report.html"), "<script>do-not-run</script><style>body{}</style><h1>采集验证</h1><p>实测采集 80 帧，识别出 78 个有效目标。光照对识别结果的影响尚未确认。</p>");
            File.WriteAllText(Path.Combine(project3, "README.md"), "should-not-export");
            p.Set(project3, true);
            var persisted = new PrivateFolders(Path.Combine(basis, "privacy-test.txt"));
            var a = WorkspaceScanner.Inspect(project1, day, p, token);
            var b = WorkspaceScanner.Inspect(project2, day, p, token);
            var c = WorkspaceScanner.Inspect(project3, day, persisted, token);
            Verify(c.Hidden && c.Files.Count == 0 && persisted.Blocked(Path.Combine(project3, "sub")), "excluded workspace and child skipped after restart");
            Verify(!File.ReadAllText(Path.Combine(basis, "privacy-test.txt")).Contains(project3), "exclusion settings store no readable paths");
            Verify(a.Files.Count == 2, "today only, dependencies and credentials omitted");
            Verify(Picker.Overlap(project1, outputs) && !Picker.Overlap(project1, project2), "nested workspace guard");
            var picker = new Picker(null, new List<ImportItem>(), new List<string>(), p);
            picker.Projects = new List<Workspace>
            {
                a,
                b,
                c
            };
            picker.RenderList();
            Verify(picker.Selected.Count == 0, "no pre-selection");
            a.Titles.Add("控制器升级与时序复核");
            a.Titles.Add("共用目录的另一条对话");
            b.Titles.Add("采集信号的准确率验证");
            var query = (TextBox)picker.View.FindName("Search");
            query.Text = "另一条";
            Verify(((StackPanel)picker.View.FindName("List")).Children.Count == 1, "search alias shows only matching workspace");
            ((Button)picker.View.FindName("ClearSearch")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Verify(query.Text == "" && ((StackPanel)picker.View.FindName("List")).Children.Count == 2, "clear search restores normal list only");
            Dispatch(picker.ToggleExcluded());
            Verify(((StackPanel)picker.View.FindName("List")).Children.Count == 1 && picker.Selected.Count == 0 && c.Files.Count == 0, "exclusion manager separate from selection");
            Dispatch(picker.Toggle(c, true));
            Verify(picker.Selected.Count == 0, "no import from exclusion manager");
            Dispatch(picker.ToggleExcluded());
            Render(picker.View, "picker-empty", 1064, 707);
            query.Text = "另一条";
            Dispatch(picker.Toggle(a, true));
            Verify(picker.Selected[0].DisplayName == "共用目录的另一条对话" && !Writer.Prompt("", 2, true, picker.Selected).Contains("共用目录的另一条对话"), "matching alias visible only in the UI");
            query.Clear();
            Verify(picker.Selected.Count == 1, "selected exactly one");
            string text = picker.Selected.First().Text;
            Verify(text.Contains("发送间隔") && text.Contains("calculateSpeed") && !text.Contains("raw-body") && !text.Contains("forbidden") && !text.Contains("library-noise") && !text.Contains("privatefile") && !text.Contains("supplier@") && !text.Contains("dummy-secret") && !text.Contains("yesterday-body"), "engineering excerpt, method identifiers and filtering");
            Dispatch(picker.Toggle(b, true));
            Verify(picker.Selected.Count == 2 && picker.Selected.Last().Text.Contains("78") && !picker.Selected.Last().Text.Contains("do-not-run"), "combined static extracts");
            ((TextBox)picker.View.FindName("Excerpt")).AppendText("\r\n补充观察，样本来自同一台相机。");
            Verify(picker.Selected.Last().Text.Contains("补充观察") && !File.ReadAllText(Path.Combine(project2, "report.html")).Contains("补充观察"), "editable preview never writes source");
            Render(picker.View, "picker-ready", 1064, 707);
            Render(picker.View, "picker-small", 854, 507);
            ui.ApplySources(picker.Selected);
            Verify(Get<TextBlock>("ProjectCaption").Text.Contains("2"), "main UI import count");
            Render(ui.MainWindow, "imported", 1164, 781);
            if (useAI)
            {
                Dispatch(ui.Generate());
                string output = Get<TextBox>("Field0").Text;
                Console.WriteLine(output + "\n" + Get<TextBox>("Field1").Text + "\n" + Get<TextBlock>("Status").Text);
                Verify(output.Contains("30") && output.Contains("78") && output.Contains("未") && Get<TextBox>("Field2").Text == "", "AI from synthetic projects without notes");
                Verify(Get<TextBox>("Field1").Text == "" || Get<Button>("Confirm").Visibility == Visibility.Visible, "no notes cannot silently create plans");
                Render(ui.MainWindow, "generated", 1164, 781);
            }

            Dispatch(picker.Toggle(a, false));
            ui.ApplySources(picker.Selected);
            string prompt = Writer.Prompt("", 2, true, picker.Selected);
            Verify(!prompt.Contains("发送间隔") && !prompt.Contains("calculateSpeed") && !prompt.Contains(project1) && !prompt.Contains(project2) && !prompt.Contains("should-not-export") && prompt.Contains("补充观察"), "unselected data and machine paths absent from prompt");
            Verify(Get<TextBox>("Field0").Text == "" && Get<Button>("Back").Visibility == Visibility.Collapsed, "changing scope resets old draft and undo");
            Press("DropSources");
            Verify(ui.sources.Count == 0, "remove everything");
            var reopened = new Picker(null, new List<ImportItem>(), new List<string>(), persisted);
            Dispatch(reopened.AddFolder(project3));
            var blocked = reopened.Projects.Single(x => x.Root == project3);
            Verify(blocked.Hidden && blocked.Files.Count == 0 && reopened.Selected.Count == 0, "re-adding an excluded external folder exposes only its recovery entry");
            Dispatch(reopened.Exclude(blocked, false));
            Verify(!new PrivateFolders(Path.Combine(basis, "privacy-test.txt")).Blocked(project3) && reopened.Selected.Count == 0, "manual folder recovered without importing any data");
            p.Set(project3, false);
            Verify(!p.Blocked(project3), "explicit restoration");
            Verify(PrivateFolders.Key(Path.Combine(WorkspaceScanner.Roots()[0], @"2026-05-01\demo")) == PrivateFolders.Key(Path.Combine(WorkspaceScanner.Roots()[1], @"2026-05-01\demo")), "same workspace identity after drive migration");
        }

        static T Get<T>(string id)
            where T : class
        {
            return (T)ui.MainWindow.FindName(id);
        }

        static void Verify(bool ok, string label)
        {
            if (!ok)
                throw new Exception("Failed: " + label);
            Console.WriteLine("PASS " + label);
            count++;
        }

        static void Press(string id)
        {
            var b = Get<Button>(id);
            if (!b.IsEnabled)
                throw new InvalidOperationException("disabled " + id);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        static void Render(Window w, string name, int width, int height)
        {
            FrameworkElement el = (FrameworkElement)w.Content;
            var size = new Size(width, height);
            el.Measure(size);
            el.Arrange(new Rect(size));
            el.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() =>
            {
            }));
            el.Measure(size);
            el.Arrange(new Rect(size));
            el.UpdateLayout();
            var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            target.Render(el);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using (var stream = File.Create(name + ".png"))
                encoder.Save(stream);
        }

        static void Dispatch(Task task)
        {
            var d = Dispatcher.CurrentDispatcher;
            DispatcherFrame frame = new DispatcherFrame();
            task.ContinueWith(_ => d.BeginInvoke(new Action(() => frame.Continue = false)));
            Dispatcher.PushFrame(frame);
            task.GetAwaiter().GetResult();
        }

        const string JSON = "{\"today\":[\"调试样机。\",\"尚未定位原因。\"],\"tomorrow\":[\"复测样机。\"],\"support\":[],\"planKind\":\"suggested\",\"planQuote\":\"\",\"helpQuote\":\"\"}";
        const string Fixture = "{\"today\":[\"调试了电机驱动板，低速抖动较之前减轻，原因尚未确定。\",\"与结构同事核对了安装孔位置，孔间距仍相差 0.5 mm。\"],\"tomorrow\":[\"更换两组参数，复测电机低速抖动情况。\"],\"support\":[\"需要测试同事协助借一台示波器。\"],\"planKind\":\"given\",\"planQuote\":\"明天换两组参数再测。\",\"helpQuote\":\"需要测试同事帮忙借台示波器。\"}";
        static void Test()
        {
            var d = Draft.Parse(JSON, "调试样机，原因还在查", true);
            Verify(d.Suggested && d.Tomorrow != "" && d.Support == "", "suggestion and missing support");
            Verify(!Draft.Parse(JSON, "调试样机", false).Suggested && Draft.Parse(JSON, "调试样机", false).Tomorrow == "", "suggestions opt-out");
            Verify(Draft.Parse(JSON.Replace("suggested", "given"), "原因还在查", true).Suggested, "uncited plan is a suggestion");
            Verify(Draft.Parse(Fixture, "调了样机", false).Support == "", "uncited assistance omitted");
            Verify(Draft.Parse(Fixture, Writer.Example, true).Support != "" && !Draft.Parse(Fixture, Writer.Example, true).Suggested, "quotes from actual notes");
            Verify(Draft.Parse(Fixture, Writer.Example.Replace("0.5", "0.3"), true).Warning.Contains("0.5"), "extra number guard");
            Verify(!Draft.All("工作", "计划", "").Contains("帮助"), "empty help not copied");
            Verify(Draft.Display(new[] { "0.5 mm", "0.5 mm" }) == "0.5 mm", "number formatting");
            bool invalid = false;
            try
            {
                Draft.Parse("no json", "a", true);
            }
            catch (InvalidDataException)
            {
                invalid = true;
            }

            Verify(invalid, "malformed output handled");
            ui = new App();
            var w = ui.MainWindow;
            Render(w, "blank", 1040, 701);
            Verify(Get<Button>("Copy0").IsEnabled == false, "empty copy disabled");
            Press("Sample");
            var notes = Get<TextBox>("Notes");
            Verify(notes.Text == App.DemoNotes, "example input");
            TemplateCases();
            var example = Draft.Parse(Fixture, Writer.Example, true);
            Get<TextBox>("Field0").Text = example.Today;
            Get<TextBox>("Field1").Text = example.Tomorrow;
            Get<TextBox>("Field2").Text = example.Support;
            string copied = "";
            ui.ClipboardOutput = x => copied = x;
            Press("Copy0");
            Verify(copied == example.Today && !copied.Contains("今日总结"), "field copied without heading");
            Press("Copy1");
            Verify(copied == example.Tomorrow, "second field copy");
            Press("Copy2");
            Verify(copied == example.Support, "third field copy");
            Press("CopyAll");
            Verify(copied.Contains("今日总结") && copied.Contains("明日计划") && copied.Contains("需要协调与帮助"), "copy all headings");
            Render(w, "ready", 1040, 701);
            Render(w, "compact", 864, 571);
            Press("Clear");
            Verify(notes.Text == "" && Get<TextBox>("Field0").Text == "", "clear");
            Press("Back");
            Verify(notes.Text == App.DemoNotes && Get<TextBox>("Field0").Text == example.Today, "undo");
            Press("Back");
            Verify(notes.Text == "", "toggle last draft");
            var f = Assets.CreateWindow(Assets.Read("Float.xaml"));
            Render(f, "float", 280, 315);
            Console.WriteLine("Codex location detected: " + (Writer.FindCli() != null));
        }

        static void Live()
        {
            string msg = "测了 3 块样板，其中 1 块上电偶发重启，原因还在排查。暂时不需要同事帮忙。";
            Get<TextBox>("Notes").Text = msg;
            var sw = Stopwatch.StartNew();
            Task t = ui.Generate();
            Verify(Get<TextBox>("Notes").IsReadOnly, "during run notes are locked");
            Dispatch(t);
            Console.WriteLine("Time " + sw.Elapsed.TotalSeconds.ToString("0.0") + " seconds");
            for (int n = 0; n < 3; n++)
                Console.WriteLine(Draft.Names[n] + " " + Get<TextBox>("Field" + n).Text);
            Console.WriteLine(Get<TextBlock>("Status").Text);
            Verify(Get<TextBox>("Field0").Text.Contains("3"), "actual generation from notes");
            Verify(Get<TextBox>("Field2").Text == "", "explicit no help");
            Render(ui.MainWindow, "live", 1040, 701);
            if (Get<TextBox>("Field1").Text != "")
            {
                Verify(Get<Button>("Confirm").Visibility == Visibility.Visible && !Get<Button>("Copy1").IsEnabled, "confirm gate");
                Press("Confirm");
                Verify(Get<Button>("Pin").IsEnabled && Get<Button>("Copy1").IsEnabled, "plan confirmed");
            }

            var old = Get<TextBox>("Field0").Text;
            Get<TextBox>("Notes").Text += "\r\n明天复测重启问题。";
            Verify(Get<TextBlock>("DocState").Text == "要点已改", "stale notice");
            Verify(!Get<Button>("CopyAll").IsEnabled && !Get<Button>("Pin").IsEnabled && !Get<Button>("Copy0").IsEnabled, "stale content blocked");
            Render(ui.MainWindow, "stale", 864, 571);
            t = ui.Generate();
            Press("Generate");
            Dispatch(t);
            Verify(Get<TextBox>("Field0").Text == old && !Get<TextBox>("Notes").IsReadOnly, "cancel preserves draft");
            Press("UseDraft");
            Verify(Get<Button>("Copy0").IsEnabled, "explicitly keep previous draft");
        }

        static void Full()
        {
            Press("Sample");
            Get<TextBox>("Notes").Text = Writer.Example;
            Get<RadioButton>("Detail").IsChecked = true;
            Dispatch(ui.Generate());
            for (int n = 0; n < 3; n++)
                Console.WriteLine(Draft.Names[n] + " " + Get<TextBox>("Field" + n).Text);
            Console.WriteLine(Get<TextBlock>("Status").Text);
            Verify(Get<TextBox>("Field0").Text.Contains("0.5"), "actual detail, numbers retained");
            Verify(Get<TextBox>("Field1").Text != "" && Get<Button>("Copy1").IsEnabled, "explicit plan available");
            Verify(Get<TextBox>("Field2").Text.Contains("示波器"), "explicit request available");
            Render(ui.MainWindow, "full", 1040, 701);
            Render(ui.MainWindow, "short", 864, 548);
        }

        static void FloatingWindow()
        {
            var win = ui.MainWindow;
            win.ShowActivated = false;
            win.Opacity = 0;
            win.ShowInTaskbar = false;
            win.Show();
            Press("Sample");
            Get<TextBox>("Field2").Text = "";
            Get<TextBox>("Field0").Text = "今日正文";
            Get<TextBox>("Field1").Text = "明日正文";
            string captured = "";
            ui.ClipboardOutput = x => captured = x;
            Press("Pin");
            var mini = ui.Small;
            Verify(mini != null && mini.IsVisible && mini.Topmost && !win.IsVisible, "pinned window shown");
            Verify(!((Button)mini.FindName("Float2")).IsEnabled, "empty floating copy disabled");
            ((Button)mini.FindName("Float1")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Verify(captured == "明日正文", "floating copy uses selected field");
            ((Button)mini.FindName("Float0")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Verify(captured == "今日正文" && !((Button)mini.FindName("Float1")).Content.ToString().Contains("已复制"), "latest copy indicated");
            ((Button)mini.FindName("Return")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Verify(ui.Small == null && win.IsVisible && Get<TextBox>("Field1").Text == "明日正文", "restored editor");
            Press("Clear");
            win.Close();
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                Console.OutputEncoding = new UTF8Encoding(false);
                new Application
                {
                    ShutdownMode = ShutdownMode.OnExplicitShutdown
                };
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                Preferences.Current = new Provider();
                if (args.Contains("--discovery-only"))
                {
                    DiscoveryCases(args.Contains("--junctions"));
                    return 0;
                }
                if (args.Contains("--linked-only"))
                {
                    LinkedWorkspaces();
                    return 0;
                }
                Test();
                WeekCases();
                LinkedWorkspaces();
                DiscoveryCases(args.Contains("--junctions"));
                TitleCases();
                ReleaseCases();
                if (args.Contains("--dialogue") || args.Contains("--dialogue-live"))
                    DialogueCases(args.Contains("--dialogue-live"));
                if (args.Contains("--imports") || args.Contains("--import-live"))
                    CheckImports(args.Contains("--import-live"));
                if (args.Contains("--live"))
                    Live();
                if (args.Contains("--example"))
                    Full();
                if (args.Contains("--window"))
                    FloatingWindow();
                Console.WriteLine(count + " passed");
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.ToString());
                return 1;
            }
        }
    }
}
