using System;
using System.IO;
using System.Threading;
using System.Linq;
using System.Windows.Automation;
using System.Windows.Controls;

namespace DailyNote
{
    internal static partial class Tests
    {
        static void DiscoveryCases(bool requireLinks)
        {
            var token = CancellationToken.None;
            var today = DateTime.Today;
            var root = Directory.CreateDirectory("qa-chat-auto").FullName;
            var home = Directory.CreateDirectory(Path.Combine(root, "local")).FullName;
            var log = Directory.CreateDirectory(Path.Combine(home, @"sessions\2025\01\01")).FullName;
            var privacy = new PrivateFolders(Path.Combine(root, "excluded.txt"));
            var original = Preferences.Current;
            var earlier = TitleIndex.FixtureHome;
            try
            {
                Preferences.Current = new Provider();
                TitleIndex.FixtureHome = home;
                var moved = Directory.CreateDirectory(Path.Combine(root, @"other-disk\2025-01-01\plotter")).FullName;
                var entry = Dummy(log, moved, "虚构绘图仪方案讨论", new[] { Msg(today.AddMinutes(1), "user", "讨论方形平台的尺寸") });
                var lost = Path.Combine(root, @"other-disk\2025-01-01\former");
                var recorded = Dummy(log, lost, "无工程目录的讨论", new[] { Msg(today, "user", "对比轨迹生成方法") });
                var past = Directory.CreateDirectory(Path.Combine(root, @"other-disk\2025-01-02\stage")).FullName;
                var inactive = Dummy(log, past, "早期方案", new[] { Msg(today.AddDays(-15), "user", "已讨论") });
                inactive.Updated = 1;
                File.SetLastWriteTime(inactive.Rollout, today.AddDays(-15));
                File.WriteAllText(Path.Combine(past, "summary.md"), "仅有本周的文件进展");
                MakeIndex(Path.Combine(home, "state_99.sqlite"), Row(entry) + Row(recorded) + Row(inactive));
                var found = WorkspaceScanner.Scan(today, new string[0], privacy, token, today.AddDays(-6));
                var item = found.SingleOrDefault(w => w.Root == moved);
                Verify(item != null && item.Chats.Count == 1 && item.Files.Count == 0 && item.Caption == entry.Title,
                    "weekly scan finds a chat-only project on an unconfigured local root");
                Verify(Evidence.ReadSources(item, privacy, token, false, true).Dialogue.Contains("方形平台"),
                    "explicit selection imports the discovered conversation");
                var flat = Path.Combine(WorkspaceScanner.Roots()[0], "motor");
                var old = Path.Combine(WorkspaceScanner.Roots()[0], @"2025-01-01\plotter");
                bool links = Directory.Exists(flat) && Directory.Exists(old);
                if (requireLinks) Verify(links, "both migration fixtures were created");
                if (!links) Console.WriteLine("SKIP junction tests (run Test.ps1 to include them)");
                if (links)
                {
                    string actual = Path.Combine(root, @"other-disk\motor");
                    File.WriteAllText(Path.Combine(actual, "summary.md"), "模拟工程");
                    privacy.Set(flat, true);
                    Verify(privacy.Blocked(actual), "undated verified migrations preserve previous exclusions");
                    privacy.Set(actual, false);
                    Verify(WorkspaceScanner.Scan(today, new string[0], privacy, token).Any(w => w.Root == actual && !w.Hidden && w.CanRead),
                        "verified project junctions with file changes are discovered independently of active threads");
                }
                var orphan = found.SingleOrDefault(w => w.Root == lost);
                Verify(orphan != null && orphan.Files.Count == 0 && !Directory.Exists(lost) &&
                    Evidence.ReadSources(orphan, privacy, token, false, true).Dialogue.Contains("轨迹生成"),
                    "a missing former project folder allows exact chat-only import without creating it");
                var refreshed = Evidence.ReadSources(orphan, privacy, token, true, true);
                Verify(!refreshed.HasFiles && refreshed.HasChat && !String.IsNullOrEmpty(refreshed.ReadWarning),
                    "refresh drops stale files and keeps selected chat when the project folder is gone");
                Verify(found.Any(w => w.Root == past && w.Files.Count == 1 && w.Chats.Count == 0),
                    "migrated dated projects with older threads still include recent file changes");
                if (links)
                {
                    var migrated = Dummy(log, old, "迁移前的讨论", new[] { Msg(today, "user", "保留矩形工作台") });
                    migrated.Root = moved;
                    var stale = Dummy(log, old, "旧索引", new[] { Msg(today, "user", "继续调整滑台") });
                    MakeIndex(Path.Combine(home, "state_100.sqlite"), Row(migrated) + Row(stale));
                    var after = WorkspaceScanner.Scan(today, new string[0], privacy, token);
                    var current = after.Single(w => w.Root == moved);
                    Verify(!after.Any(w => w.Root == old) && current.Chats.Count == 2 &&
                        Conversation.Read(current, privacy, token).Text.Contains("矩形工作台"),
                        "current index and old header are joined only through a verified local junction");
                    privacy.Set(old, true);
                    var filtered = WorkspaceScanner.Scan(today, new string[0], privacy, token);
                    Verify(!filtered.Any(w => w.Root == moved && !w.Hidden), "migration keeps previous exclusions in force");
                    privacy.Set(moved, false);
                    Verify(!privacy.Blocked(old) && !privacy.Blocked(moved), "restore also clears verified old path");

                    var matched = WorkspaceScanner.Scan(today, new string[0], privacy, token).Single(w => w.Root == moved);
                    Verify(matched.Chats.Count == 2 && Conversation.Read(matched, privacy, token).Text.Contains("调整滑台"),
                        "a stale index also resolves to the same physical project");
                }
                string first = Directory.CreateDirectory(Path.Combine(root, "alpha")).FullName;
                string second = Directory.CreateDirectory(Path.Combine(root, "beta")).FullName;
                var a = Directory.CreateDirectory(Path.Combine(first, "red")).FullName;
                var b = Directory.CreateDirectory(Path.Combine(second, @"2025-01-01\blue")).FullName;
                foreach (var dir in new[] { a, b })
                    File.WriteAllText(Path.Combine(dir, "progress.md"), "已验证");
                var config = Path.Combine(root, "options.json");
                File.WriteAllText(config, serializer.Serialize(new { Version = 1, Mode = "codex", Model = Provider.DefaultModel,
                    KeySource = "Session", WorkspaceRoot = first, WorkspaceRoots = new[] { first + "\\", second } }));
                Preferences.Save(Preferences.Read(config), config);
                Preferences.Current = Preferences.Read(config);
                var projects = WorkspaceScanner.Scan(today, new string[0], privacy, token);
                Verify(projects.Count(w => w.Root == a || w.Root == b) == 2 &&
                    WorkspaceScanner.Roots().Count(r => r == first) == 1, "legacy and multiple local roots survive save, reload and deduplication");
                var offline = Path.Combine(root, "disconnected-volume");
                var other = Preferences.Current.Copy();
                other.WorkspaceRoots = new[] { first, offline };
                Preferences.Save(other, config);
                var restored = Preferences.Read(config);
                Verify(!restored.InvalidConfig && restored.WorkspaceRoots.Contains(offline) && !Preferences.ValidRoot(offline),
                    "temporarily unavailable roots do not reset account settings");
                var settings = new Settings(null, Preferences.Current);
                Render(settings.View, "multiple-roots", 690, 685);
                var panel = (StackPanel)settings.View.FindName("RootsList");
                Verify(panel.Children.Count == 2 && settings.Candidate().WorkspaceRoots.Length == 2,
                    "settings lists both configured roots");
                var remove = VisibleElements<Button>(panel).Single(button => AutomationProperties.GetName(button) == "移除 " + first);
                remove.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                Verify(settings.Candidate().WorkspaceRoots.Single() == second && Preferences.Current.WorkspaceRoots.Length == 2,
                    "removing a directory only edits the pending preferences");
                settings.View.Close();

                var big = Directory.CreateDirectory(Path.Combine(root, "big")).FullName;
                var late = Directory.CreateDirectory(Path.Combine(big, "outputs")).FullName;
                for (int i = 0; i < 8300; i++)
                    File.WriteAllText(Path.Combine(big, "lib" + i + ".cs"), "code");
                File.WriteAllText(Path.Combine(late, "验收报告.md"), "联调验收通过，完成曲线跟踪验证。");
                File.WriteAllText(Path.Combine(big, "device.bit"), "data");
                var large = WorkspaceScanner.Inspect(big, today, privacy, token);
                Verify(large.FileCount == 8302 && large.Sampled && large.Files.Count == 4096,
                    "scan counts every candidate but bounds retained metadata per day");
                Verify(large.Files.Any(f => f.Ext == "bit"), "large projects preserve evidence of a linked build");
                Verify(!large.Partial && large.Files.Any(f => f.Name == "验收报告.md") &&
                    Evidence.Make(large, privacy, token).Text.Contains("曲线跟踪验证"),
                    "large scans still select a late high-value deliverable after 8300 source files");
            }
            finally
            {
                TitleIndex.FixtureHome = earlier;
                Preferences.Current = original;
            }
        }
    }
}
