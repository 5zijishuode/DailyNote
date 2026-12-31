using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;

namespace DailyNote
{
    internal sealed class ImportItem
    {
        public string Root, Name, Text;
        // Null means disabled. Editing down to an empty field must not re-enable it.
        internal string Dialogue, ChatInfo, ReadWarning;
        internal bool ChangedChat, ChangedFiles;
        internal bool HasFiles
        {
            get
            {
                return Text != null;
            }
        }

        internal bool HasChat
        {
            get
            {
                return Dialogue != null;
            }
        }

        internal int Length
        {
            get
            {
                return (Text ?? "").Length + (Dialogue ?? "").Length;
            }
        }

        internal bool Ready
        {
            get
            {
                return (HasFiles || HasChat) && (!HasFiles || !String.IsNullOrWhiteSpace(Text)) && (!HasChat || !String.IsNullOrWhiteSpace(Dialogue));
            }
        }

        // Local names are intentionally kept apart from the excerpt and Writer.Prompt.
        internal string LocalTitle, LocalKind, PrivacyStamp;
        internal string[] ChatIds;
        internal string DisplayName
        {
            get
            {
                return String.IsNullOrEmpty(LocalTitle) ? Name : LocalTitle;
            }
        }

        internal string DisplayDetail
        {
            get
            {
                return String.IsNullOrEmpty(LocalKind) ? DisplayName : LocalKind + "  ·  " + DisplayName;
            }
        }

        internal void UpdateDisplay(Workspace w, string match = null)
        {
            LocalTitle = w.Titles.Contains(match) ? match : w.Caption;
            LocalKind = w.Kind;
            if (HasChat && ChatIds != null && ChatIds.Length > 0)
            {
                var chosen = w.Chats.Where(e => ChatIds.Contains(e.Id, StringComparer.OrdinalIgnoreCase)).ToArray();
                if (chosen.Length > 0 && !String.IsNullOrWhiteSpace(chosen[0].Title))
                    LocalTitle = chosen[0].Title;
                if (ChatIds.Length > 1)
                    LocalKind = "已选 " + ChatIds.Length + " 条对话";
            }
        }

        public DateTime Day;
        internal DateTime? Since;
        internal DateTime Start { get { return Since ?? Day; } }
        public ImportItem Copy()
        {
            var copy = (ImportItem)MemberwiseClone();
            copy.ChatIds = ChatIds == null ? null : (string[])ChatIds.Clone();
            return copy;
        }

        internal static List<ImportItem> Clone(IEnumerable<ImportItem> a)
        {
            return (a ?? new ImportItem[0]).Select(x => x.Copy()).ToList();
        }
    }

    // Keep both absolute and portable folder identities. No preset exclusions are shipped.
    internal sealed class PrivateFolders
    {
        readonly string settings;
        readonly HashSet<string> ids;
        readonly bool usePolicyStamp;
        internal bool Broken;
        internal PrivateFolders(string file = null)
        {
            usePolicyStamp = file == null;
            settings = file ?? Path.Combine(Preferences.Folder, "private-folders-v2.txt");
            ids = new HashSet<string>();
            try
            {
                if (Preferences.HasDataFile(settings))
                {
                    if (new FileInfo(settings).Length > 1024 * 1024 || (File.GetAttributes(settings) & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException();
                    string[] rows = File.ReadAllLines(settings);
                    if (rows.Length == 0 || rows[0] != "DailyNote-2" || rows.Skip(1).Any(x => !Regex.IsMatch(x, "^[0-9a-f]{64}$")))
                        throw new InvalidDataException();
                    ids.Clear();
                    ids.UnionWith(rows.Skip(1));
                }
            }
            catch
            {
                Broken = true;
            }
        }

        static string Hash(string value)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "").ToLowerInvariant();
        }

        internal string Stamp
        {
            get
            {
                return usePolicyStamp ? Hash(String.Join("|", ids.OrderBy(x => x, StringComparer.Ordinal))) : null;
            }
        }

        internal bool CanSend(ImportItem item)
        {
            return !Broken && !Blocked(item.Root) && (item.PrivacyStamp == null || item.PrivacyStamp == Stamp);
        }

        static string ExactKey(string folder)
        {
            return Hash("ABSOLUTE:" + Path.GetFullPath(folder).TrimEnd('\\').ToUpperInvariant());
        }

        internal static string Key(string folder)
        {
            string key = Path.GetFullPath(folder).TrimEnd('\\').ToUpperInvariant();
            foreach (string r in WorkspaceScanner.Roots())
            {
                if (key.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    key = "CODEX" + key.Substring(r.Length);
                    break;
                }
            }

            return Hash(key);
        }

        readonly Dictionary<string, bool> memo = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        internal bool Direct(string path)
        {
            return ids.Count > 0 && (ids.Contains(ExactKey(path)) || ids.Contains(Key(path)));
        }

        internal bool Blocked(string path)
        {
            if (Broken)
                return true;
            if (ids.Count == 0)
                return false;
            bool result;
            if (memo.TryGetValue(path, out result))
                return result;
            var parent = Directory.GetParent(path);
            result = Direct(path) || (parent != null && Blocked(parent.FullName));
            memo[path] = result;
            return result;
        }

        // Report concurrent edits while holding the same lock used to merge them.
        internal bool Set(string path, bool exclude)
        {
            if (Broken)
                throw new IOException("无法读取排除设置。");
            Directory.CreateDirectory(Path.GetDirectoryName(settings));
            // Serialize competing windows and re-read the latest exclusions before writing.
            using (var guard = new FileStream(settings + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                var fresh = new PrivateFolders(settings);
                if (fresh.Broken)
                    throw new IOException("排除清单不可读。");
                bool externalChange = !ids.SetEquals(fresh.ids);
                var copy = new HashSet<string>(fresh.ids);
                foreach (string id in new[]
                {
                    Key(path),
                    ExactKey(path)
                })
                {
                    if (exclude)
                        copy.Add(id);
                    else
                        copy.Remove(id);
                }

                Preferences.AtomicText(settings, String.Join("\n", new[] { "DailyNote-2" }.Concat(copy.OrderBy(x => x, StringComparer.Ordinal))) + "\n");
                ids.Clear();
                ids.UnionWith(copy);
                memo.Clear();
                return externalChange;
            }
        }
    }

    internal sealed class ChangedFile
    {
        public string PathName, Rel, Name, Ext, Group;
        public DateTime When;
        public long Size;
        public int Score;
    }

    internal sealed class Workspace
    {
        internal string Root, Label;
        internal readonly List<string> Titles = new List<string>();
        internal readonly List<SidebarEntry> Chats = new List<SidebarEntry>();
        internal bool CanRead
        {
            get
            {
                return !Hidden && (Files.Count != 0 || Chats.Count != 0);
            }
        }

        internal string Kind = "";
        internal bool HasBuild;
        internal bool HasTitle
        {
            get
            {
                return !Hidden && Titles.Count != 0;
            }
        }

        internal string Caption
        {
            get
            {
                return HasTitle ? Titles[0] : FolderCaption;
            }
        }

        internal string FolderCaption
        {
            get
            {
                if (Hidden)
                    return Label;
                string suffix = "";
                if (Files.Any(f => f.Ext == "bit" || f.Ext == "xpr" || f.Ext == "vhdl" || f.Ext == "sv"))
                    suffix = "FPGA";
                else if (Files.Any(f => f.Ext == "kicad_pcb" || f.Ext == "kicad_sch"))
                    suffix = "KiCad";
                else if (Files.Any(f => f.Ext == "step" || f.Ext == "stp" || f.Ext == "sldprt"))
                    suffix = "三维设计";
                else if (Files.Any(f => f.Ext == "ino"))
                    suffix = "Arduino";
                return suffix == "" || Label.IndexOf(suffix, StringComparison.OrdinalIgnoreCase) >= 0 ? Label : Label + "  ·  " + suffix;
            }
        }

        internal string MatchingTitle(string q)
        {
            if (!HasTitle || String.IsNullOrEmpty(q))
                return Caption;
            return Titles.FirstOrDefault(t => t.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ?? Caption;
        }

        internal bool Matches(string q)
        {
            return String.IsNullOrEmpty(q) || Root.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || FolderCaption.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || (!Hidden && (Kind.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || Titles.Any(t => t.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)));
        }

        internal string Tip
        {
            get
            {
                if (Hidden)
                    return Root;
                string title = HasTitle ? String.Join("\n", Titles) : "未匹配到 Codex 对话，显示目录名称";
                if (Titles.Count > 1)
                    title = "有多条候选对话时可按标题选择，只读取已选内容。\n" + title;
                if (Chats.Count > 0)
                    title += "\n候选对话 " + Chats.Count + " 个，勾选后按消息时间核对。";
                if (Kind == "FPGA 构建")
                    title += "\n根据多份同名、同大小且修改时间接近的实现报告推断关联。请核对后单独勾选。";
                if (Kind == "迁移目录")
                    title += "\n根据两个 Codex 根目录中相同的日期与子路径匹配。";
                return title + "\n" + Root;
            }
        }

        internal bool Hidden, Partial, Manual;
        internal DateTime Day;
        internal DateTime? Since;
        internal DateTime Start { get { return Since ?? Day; } }
        internal List<ChangedFile> Files = new List<ChangedFile>();
        internal DateTime Latest
        {
            get
            {
                DateTime file = Files.Count == 0 ? DateTime.MinValue : Files.Max(x => x.When);
                DateTime chat = Chats.Count == 0 ? DateTime.MinValue : Chats.Max(x => x.LocalActivity);
                return file > chat ? file : chat;
            }
        }

        internal string Hint
        {
            get
            {
                if (Hidden)
                    return "已排除，不读取文件";
                if (!CanRead)
                    return Partial ? "无法读取部分目录" : "所选日期没有可用改动或对话";
                return Latest.ToString("MM/dd HH:mm") + " 更新" + (Partial ? " · 部分跳过" : "");
            }
        }
    }

    internal static class WorkspaceScanner
    {
        static readonly HashSet<string> skip = new HashSet<string>(("node_modules|packages|__pycache__|venv|venv3|site-packages|vendor|bower_components|third_party|thirdparty|cache|caches|dist|obj|target|logs|lib64|python_libs|generated|ip_user_files|runtime|sdk|windows|program files|program files (x86)|appdata|programdata|recycle.bin|backups|build|.git|testdata").Split('|'), StringComparer.OrdinalIgnoreCase);
        internal static readonly HashSet<string> Code = new HashSet<string>("cs|cpp|c|h|hpp|ino|py|rs|go|v|sv|vhd|vhdl|tcl|xdc|m|js|cjs|ts|tsx|jsx|java|xaml|vue|sql|s|kt|dart|lua|sh|ps1|css|scad|swift|rb".Split('|'), StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> types = new HashSet<string>("md|rst|txt|html|htm|csv|tsv|json|rpt|xml|xlsx|docx|pdf|zip|7z|pptx|stp|step|glb|dxf|kicad_sch|kicad_pcb|kicad_pro|schdoc|pcbdoc|brd|bit|bin|hex|stl|3mf|gbr|dwg|sldasm|sldprt|f3d|fcstd|mp4|avi|svg|sln|xpr|ipynb|patch|diff|png|jpg|jpeg".Split('|'), StringComparer.OrdinalIgnoreCase);
        static readonly Regex denied = new Regex(@"(?i)(?:^\.|credential|secret|passwd|password|api[-_]?key|access[_-]?token|cookie|\.env\b|id_rsa|keyring|private[_-]?key|\.pem|\.pfx|\.kdbx|(?:^|[._-])(?:auth|login|session|history|config|prompt|settings|token|tokens|profile|key|account)(?:$|[._-])|^templates\.json$|^agents\.md|^skill\.md|机密|密码|私钥|密钥|凭据|通讯录|账单|隐私|个人资料|敏感|电话簿|私密|保密)", RegexOptions.Compiled);
        static readonly Regex dependency = new Regex(@"(?i)(\.runs|\.cache|\.gen|\.sim|\.srcs/ip|\.hw|\.ip_user_files|\.sdk|\.tmp|\.dist-info|\.egg-info|\.bak|\.data|\.xil|\.libs|[-_]cache|\.venv.*)$", RegexOptions.Compiled);
        static readonly Regex high = new Regex(@"(?i)summary|结论|交付|复盘|进度|报告|验证|对比|测试|验收|变更|排查|设计说明|使用说明|checklist|verified|metrics|results?|(?:^|_)report|review|_zh\b|readme|timing|changelog|recovery_checks|audit|route\.rpt", RegexOptions.Compiled);
        internal static string[] Roots()
        {
#if QA
            return new[]
            {
                Path.Combine(Environment.CurrentDirectory, "fixture-workspaces"),
                Path.Combine(Environment.CurrentDirectory, "migrated-workspaces")
            };
#else
            string extra = Preferences.Current.WorkspaceRoot;
            var known = new List<string>();
            if (!String.IsNullOrWhiteSpace(extra))
                known.Add(extra);
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!String.IsNullOrWhiteSpace(docs))
                known.Add(Path.Combine(docs, "Codex"));
            if (!String.IsNullOrWhiteSpace(home))
                known.Add(Path.Combine(home, "Documents", "Codex"));
            return known.Where(x => Regex.IsMatch(x, @"^[a-zA-Z]:\\")).Select(x => Path.GetFullPath(x).TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
#endif
        }

        internal static bool SafeDirectory(DirectoryInfo d)
        {
            return d.Exists && (d.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Hidden)) == 0 && !d.Name.StartsWith(".") && !skip.Contains(d.Name) && !dependency.IsMatch(d.Name) && !denied.IsMatch(d.Name);
        }

        internal static bool AllowedRoot(string root)
        {
            if (!Regex.IsMatch(root, @"^[a-zA-Z]:\\") || root.Length <= 3)
                return false;
            var d = new DirectoryInfo(root);
            if (!SafeDirectory(d))
                return false;
            var forbidden = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
            };
            if (forbidden.Concat(Roots()).Any(x => x.Equals(d.FullName.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
                return false;
            if (Regex.IsMatch(d.Name, @"^20\d\d-\d\d-\d\d$") && d.Parent != null && Roots().Contains(d.Parent.FullName, StringComparer.OrdinalIgnoreCase))
                return false;
            for (var p = d.Parent; p != null && p.Parent != null; p = p.Parent)
                if ((p.Attributes & FileAttributes.ReparsePoint) != 0 || skip.Contains(p.Name) || denied.IsMatch(p.Name))
                    return false;
            return true;
        }

        static IEnumerable<DirectoryInfo> Folders(string root)
        {
            try
            {
                var folder = new DirectoryInfo(root);
                if (!SafeDirectory(folder))
                    return new DirectoryInfo[0];
                return folder.EnumerateDirectories().Where(SafeDirectory).ToArray();
            }
            catch
            {
                return new DirectoryInfo[0];
            }
        }

        static IEnumerable<string> ListProjects()
        {
            foreach (var root in Roots())
                foreach (var d in Folders(root))
                {
                    if (Regex.IsMatch(d.Name, @"^20\d\d-\d\d-\d\d$"))
                    {
                        foreach (var w in Folders(d.FullName))
                            yield return w.FullName;
                    }
                    else
                        yield return d.FullName;
                }
        }

        internal static List<Workspace> Scan(DateTime day, IEnumerable<string> manual, PrivateFolders privacy, CancellationToken token, DateTime? since = null)
        {
            var result = new List<Workspace>();
            var added = new HashSet<string>(manual, StringComparer.OrdinalIgnoreCase);
            if (privacy.Broken)
                throw new InvalidOperationException("排除清单无法读取，扫描已停止。");
            foreach (string root in added.Concat(ListProjects()).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    if (!AllowedRoot(root))
                        continue;
                    bool custom = added.Contains(root);
                    // Keep an active conversation even for an empty project or the folder
                    // containing this program. Do not mine our own binaries and test data.
                    var w = (!custom && AppDomain.CurrentDomain.BaseDirectory.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) ? new Workspace
                    {
                        Root = root,
                        Label = Path.GetFileName(root),
                        Day = day.Date, Since = since,
                        Hidden = privacy.Blocked(root)
                    }
                    : Inspect(root, day, privacy, token, since);
                    w.Manual = custom;
                    result.Add(w);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
                catch (ArgumentException)
                {
                }
                catch (NotSupportedException)
                {
                }
            }

            TitleIndex.Attach(result, token);
            return result.Where(x => x.Hidden || x.Manual || x.CanRead).OrderByDescending(x => x.Manual).ThenByDescending(x => x.Latest).ThenBy(x => x.Root).ToList();
        }

        internal static Workspace Inspect(string root, DateTime day, PrivateFolders privacy, CancellationToken token, DateTime? since = null)
        {
            root = Path.GetFullPath(root).TrimEnd('\\');
            var info = new DirectoryInfo(root);
            var w = new Workspace
            {
                Root = root,
                Label = info.Name,
                Day = day.Date, Since = since,
                Hidden = privacy.Blocked(root)
            };
            if (w.Hidden || !AllowedRoot(root))
                return w;
            var todo = new Queue<DirectoryInfo>();
            todo.Enqueue(info);
            int seen = 0, dirs = 0;
            var end = day.Date.AddDays(1);
            while (todo.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                if (++dirs > 5500 || seen > 80000 || w.Files.Count > 6000)
                {
                    w.Partial = true;
                    break;
                }

                var folder = todo.Dequeue();
                try
                {
                    if (!SafeDirectory(folder) || privacy.Blocked(folder.FullName))
                        continue;
                    var children = folder.GetFileSystemInfos();
                    if (children.Any(c => c.Name.Equals("pyvenv.cfg", StringComparison.OrdinalIgnoreCase) || c.Name.EndsWith(".dist-info", StringComparison.OrdinalIgnoreCase)))
                        continue;
                    foreach (var item in children)
                    {
                        if ((++seen & 511) == 0)
                            token.ThrowIfCancellationRequested();
                        if (seen > 80000 || w.Files.Count > 6000)
                        {
                            w.Partial = true;
                            break;
                        }

                        if ((item.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System | FileAttributes.Offline)) != 0)
                            continue;
                        var d = item as DirectoryInfo;
                        if (d != null)
                        {
                            if (!d.Name.Equals("artifacts", StringComparison.OrdinalIgnoreCase) && SafeDirectory(d) && d.FullName.Length - root.Length < 200)
                                todo.Enqueue(d);
                            continue;
                        }

                        var f = item as FileInfo;
                        if (f == null || f.LastWriteTime < w.Start || f.LastWriteTime >= end || f.LastWriteTime > DateTime.Now.AddMinutes(1) || f.Length == 0 || denied.IsMatch(f.Name) || f.Name.StartsWith("~") || f.Name.EndsWith(".min.js", StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (Regex.IsMatch(f.Name, @"(?i)(^|[_.-])(chat|conversations?|session|history|emails?|messages?|private|contact|passwords?|address|rollout|settings)([_.-]|$)|聊天|对话记录|联系人|人员名单|凭证|收款|身份证|护照|银行|薪资|工资|个人信息|邮件|手机号"))
                            continue;
                        string ext = f.Extension.TrimStart('.').ToLowerInvariant();
                        if (!types.Contains(ext) && !Code.Contains(ext))
                            continue;
                        string rel = f.FullName.Substring(root.Length + 1).Replace('\\', '/');
                        string[] parts = rel.Split('/');
                        bool output = parts.Length > 1 && Regex.IsMatch(parts[0], "(?i)^outputs?$");
                        string group = output && parts.Length > 2 ? parts[1] : output ? "成果文件" : parts.Length > 1 && parts[0].Equals("work", StringComparison.OrdinalIgnoreCase) ? "工程过程" : "项目文件";
                        int score = output ? 16 : 0;
                        if (high.IsMatch(f.Name))
                            score += 75;
                        if (ext == "xlsx" || ext == "docx" || ext == "htm" || ext == "html")
                            score += 60;
                        if (output && Regex.IsMatch(ext, @"^(?:html?|xlsx|docx)$"))
                            score += 95;
                        if (Regex.IsMatch(f.Name, @"(?i)^(?:internal_summary|summary|recovery_checks|verified|results?)\.(?:json|csv|txt)$"))
                            score += 54;
                        if (ext == "md" || ext == "rpt")
                            score += 30;
                        if (ext == "json" || ext == "csv")
                            score += 5;
                        if (Code.Contains(ext))
                            score = output ? 22 : 9;
                        if (Regex.IsMatch(f.Name, @"(?i)^(?:test|tmp|check|img|frame|preview|capture|screen|image|render|第?\d+)[-_]?\d+|^untitled|^trial|^sample|^demo"))
                            score -= 60;
                        if (Regex.IsMatch(ext, "^(?:png|jpg|jpeg|svg)$"))
                            score = -30;
                        w.Files.Add(new ChangedFile { PathName = f.FullName, Rel = rel, Name = f.Name, Ext = ext, When = f.LastWriteTime, Group = group, Size = f.Length, Score = score });
                    }
                }
                catch (IOException)
                {
                    w.Partial = true;
                }
                catch (UnauthorizedAccessException)
                {
                    w.Partial = true;
                }
            }

            return w;
        }

        internal static bool ValidFile(Workspace w, ChangedFile f, PrivateFolders p)
        {
            if (!f.PathName.StartsWith(w.Root + "\\", StringComparison.OrdinalIgnoreCase) || p.Blocked(w.Root) || !AllowedRoot(w.Root))
                return false;
            var info = new FileInfo(f.PathName);
            if (!info.Exists || info.LastWriteTime.Date < w.Start || info.LastWriteTime.Date > w.Day || info.Length != f.Size || info.LastWriteTime != f.When || (info.Attributes & (FileAttributes.Hidden | FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Offline)) != 0)
                return false;
            for (var dir = info.Directory; dir != null && dir.FullName.Length >= w.Root.Length; dir = dir.Parent)
                if (!SafeDirectory(dir) || p.Blocked(dir.FullName))
                    return false;
            return !denied.IsMatch(info.Name);
        }
    }
}
