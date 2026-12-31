using System;
using System.Text;
using System.Text.RegularExpressions;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Xml;
using System.Xml.Linq;
using System.Globalization;
using System.Threading;
using System.Web.Script.Serialization;

namespace DailyNote
{
    internal static class Evidence
    {
        internal const int Limit = 18000;
        static readonly Regex redact = new Regex(@"(?i)password|passwd|(?:access|refresh|api|private|secret)[-_ ]?(token|key)|authorization|(?:^|\s)bearer\s|私钥|密钥|密码|口令|cookie\s*[:=]|BEGIN .{0,15}PRIVATE|api[_-]?secret|ignore (?:all|previous)|忽略(?:上面|前面|所有|之前)|系统提示词|执行命令|(?:token|secret)\s*[:=]|sk-[A-Za-z0-9_-]{10,}|gh[pousr]_[A-Za-z0-9_]{10,}", RegexOptions.Compiled);
        internal static string Shorten(string s, int n)
        {
            if (String.IsNullOrEmpty(s) || n < 2)
                return "";
            return s.Length <= n ? s : s.Substring(0, n - 1).TrimEnd() + "…";
        }

        internal static string Safe(string s)
        {
            if (String.IsNullOrWhiteSpace(s))
                return "";
            s = Regex.Replace(s, @"(?i)(?:https?|ftp|file|ssh)://[^\s<>""']+", "[链接]");
            s = Regex.Replace(s, @"(?i)(?:[a-z]:[\\/]|\\\\[^\\\s]+\\|/(?:home|Users|mnt|var|tmp)/)[^\s,，;；。<>""'）)]+", "[本机路径]");
            s = Regex.Replace(s, @"[a-zA-Z0-9_.+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}", "[邮件]");
            s = Regex.Replace(s, @"(?<!\d)1[3-9]\d{9}(?!\d)|(?<![A-Za-z0-9])[A-Za-z0-9_+=-]{35,}(?![A-Za-z0-9])", "[已隐藏]");
            s = Regex.Replace(s, @"[\x00-\x08\x0B\x0C\x0E-\x1F\u200b-\u200f\u202a-\u202e]", "");
            return String.Join("\n", s.Replace("\r", "\n").Split('\n').Where(x => !redact.IsMatch(x)).Select(x => Regex.Replace(x, @"\s+", " ").Trim()).Where(x => x.Length > 0)).Trim();
        }

        static string ReadText(ChangedFile f, int chars)
        {
            using (var stream = new FileStream(f.PathName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, new UTF8Encoding(false), true, 8192))
            {
                char[] block = new char[chars];
                int n = reader.ReadBlock(block, 0, chars);
                string text = new string(block, 0, n);
                if (text.IndexOf('\0') >= 0 || text.Take(1000).Count(c => c == '\ufffd') > 25)
                    return "";
                return text;
            }
        }

        // Strip markup as text only. No webview, scripts, links, or media are opened.
        internal static string Html(string raw)
        {
            var b = new StringBuilder();
            int p = 0;
            while (p < raw.Length && b.Length < 48000)
            {
                int left = raw.IndexOf('<', p);
                if (left < 0)
                {
                    b.Append(raw, p, Math.Min(raw.Length - p, 3000));
                    break;
                }

                if (left > p && left - p < 10000)
                    b.Append(raw, p, left - p);
                int close = raw.IndexOf('>', left + 1);
                if (close < 0)
                    break;
                string tag = raw.Substring(left + 1, Math.Min(close - left - 1, 45)).Trim().ToLowerInvariant().Split(' ', '\r', '\n', '\t')[0];
                p = close + 1;
                if (new[]
                {
                    "script",
                    "style",
                    "svg",
                    "video",
                    "canvas",
                    "template",
                    "iframe",
                    "noscript"
                }.Contains(tag))
                {
                    int stop = raw.IndexOf("</" + tag, p, StringComparison.OrdinalIgnoreCase);
                    if (stop < 0)
                        break;
                    p = stop;
                }
                else if (tag == "br" || tag == "/p" || tag == "/h1" || tag == "/h2" || tag == "/section" || tag == "/tr" || tag == "/li" || tag == "/div")
                    b.AppendLine();
                else
                    b.Append(' ');
            }

            return Safe(WebUtility.HtmlDecode(b.ToString()));
        }

        static XDocument Xml(ZipArchive zip, string name)
        {
            var e = zip.GetEntry(name);
            if (e == null || e.Length > 1600000)
                return null;
            using (var s = e.Open())
            using (var r = XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1600000 }))
                return XDocument.Load(r);
        }

        static string Office(ChangedFile f)
        {
            if (f.Size > 30000000)
                return "";
            using (var s = new FileStream(f.PathName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var zip = new ZipArchive(s, ZipArchiveMode.Read))
            {
                if (f.Ext == "docx")
                {
                    var doc = Xml(zip, "word/document.xml");
                    if (doc == null)
                        return "";
                    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                    return Safe(String.Join("\n", doc.Descendants(w + "p").Take(90).Select(p => String.Concat(p.Descendants(w + "t").Select(t => t.Value)))));
                }

                var workbook = Xml(zip, "xl/workbook.xml");
                if (workbook == null)
                    return "";
                XNamespace x = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
                var names = workbook.Descendants(x + "sheet").Where(el => (string)el.Attribute("state") != "hidden" && (string)el.Attribute("state") != "veryHidden").Select(el => (string)el.Attribute("name")).ToArray();
                if (names.Length == 0)
                    return "";
                var b = new StringBuilder("工作表  " + String.Join("、", names.Take(10)) + "\n");
                var first = workbook.Descendants(x + "sheet").FirstOrDefault();
                if (first == null || ((string)first.Attribute("name")) != names[0] || Regex.IsMatch(names[0], "联系人|员工|电话|人员|名单|客户|工资|薪酬|账号|财务|支付|预算|人事|报价|供应商"))
                    return b.ToString();
                XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
                var rels = Xml(zip, "xl/_rels/workbook.xml.rels");
                if (rels == null)
                    return b.ToString();
                var rel = rels.Descendants().FirstOrDefault(el => (string)el.Attribute("Id") == ((string)first.Attribute(r + "id")));
                if (rel == null)
                    return b.ToString();
                string target = ((string)rel.Attribute("Target") ?? "").TrimStart('/');
                if (!target.StartsWith("xl/"))
                    target = "xl/" + target;
                if (!Regex.IsMatch(target, @"^xl/worksheets/sheet[0-9]+\.xml$"))
                    return b.ToString();
                var sheet = Xml(zip, target);
                if (sheet == null)
                    return b.ToString();
                var shared = Xml(zip, "xl/sharedStrings.xml");
                var strs = shared == null ? new string[0] : shared.Descendants(x + "si").Take(10000).Select(a => String.Concat(a.Descendants(x + "t").Select(t => t.Value))).ToArray();
                var hidden = new HashSet<int>();
                foreach (var col in sheet.Descendants(x + "col").Where(c => (string)c.Attribute("hidden") == "1"))
                    for (int j = (int? )col.Attribute("min") ?? 1; j <= Math.Min(1000, (int? )col.Attribute("max") ?? 0); j++)
                        hidden.Add(j);
                foreach (var row in sheet.Descendants(x + "row").Where(rr => (string)rr.Attribute("hidden") != "1").Take(18))
                {
                    var cells = new List<string>();
                    foreach (var c in row.Elements(x + "c").Take(16))
                    {
                        int index = 0;
                        foreach (char a in ((string)c.Attribute("r") ?? "").TakeWhile(ch => ch >= 'A' && ch <= 'Z'))
                            index = index * 26 + (a - 'A' + 1);
                        if (hidden.Contains(index))
                            continue;
                        string type = (string)c.Attribute("t") ?? "";
                        string v = (string)c.Element(x + "v") ?? "";
                        int i;
                        if (type == "s")
                            v = int.TryParse(v, out i) && i >= 0 && i < strs.Length ? strs[i] : "";
                        else if (type == "inlineStr")
                            v = String.Concat(c.Descendants(x + "t").Select(t => t.Value));
                        else if (type == "b")
                            v = v == "1" ? "true" : "false";
                        else
                        {
                            double n;
                            if (v.Length > 11 && Double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out n))
                                v = n.ToString("G7", CultureInfo.InvariantCulture);
                        }

                        if (v != "")
                            cells.Add(Shorten(v, 180));
                    }

                    if (cells.Count > 0)
                        b.AppendLine(String.Join(" | ", cells));
                    if (b.Length > 3600)
                        break;
                }

                return Safe(b.ToString());
            }
        }

        static string Number(object o)
        {
            if (o == null)
                return "null";
            if (o is double || o is decimal)
                return Convert.ToDouble(o).ToString("G7", CultureInfo.InvariantCulture);
            return Shorten(Convert.ToString(o, CultureInfo.InvariantCulture), 180);
        }

        static int Priority(string k)
        {
            if (Regex.IsMatch(k, "^(?:status|summary|results?|checks?|verdict|limits?|observations?|conclusions?|caution|issues?|warnings?|criterion|error|description|design|failure|metrics|speeds|verified|nominal_mm|decision|passed|failed)$", RegexOptions.IgnoreCase))
                return 0;
            if (Regex.IsMatch(k, @"(?i)^v$|^n$|^ok$|name|peak|rms|speed|test|score|unit|warning|^bad$|^count$|^fit$|^samples$"))
                return 1;
            return 2;
        }

        static string Flatten(object value, int depth, int length)
        {
            if (value == null || depth > 5 || length < 6)
                return "";
            var d = value as Dictionary<string, object>;
            var a = value as object[];
            if (d == null && a == null)
                return Number(value);
            var b = new StringBuilder();
            if (d != null)
            {
                foreach (var kv in d.Where(k => !Regex.IsMatch(k.Key, @"(?i)sha[0-9]*|^hash$|path|password|prompt|command|base64|secret|token|source_code|email|phone|account|cookie|private|credential|license|^id$|^url$|^user$|^env$|^input$")).OrderBy(k => Priority(k.Key)).ThenBy(k => k.Value is object[] || k.Value is IDictionary ? 1 : 0).Take(30))
                {
                    if (b.Length >= length)
                        break;
                    string item = Flatten(kv.Value, depth + 1, Math.Min(length - b.Length, depth < 1 ? 1600 : depth == 1 ? 720 : 280));
                    if (item != "")
                        b.Append(kv.Key + "=" + item + (depth == 0 ? "\n" : "  "));
                }
            }
            else
            {
                int take = depth <= 1 ? 8 : 5;
                foreach (var z in a.Length <= take ? a : a.Take(take - 1).Concat(a.Skip(a.Length - 1)))
                {
                    if (b.Length >= length)
                        break;
                    string part = Flatten(z, depth + 1, Math.Min(365, length - b.Length));
                    if (part != "")
                        b.Append("[" + part + "] ");
                }

                if (a.Length > take)
                    b.Append("（抽样）");
            }

            return Shorten(b.ToString().Trim(), length);
        }

        static string ReportText(string raw, int size)
        {
            var lines = raw.Replace("\r", "").Split('\n');
            var items = new List<string>();
            for (int i = 0; i < lines.Length; i++)
            {
                if (Regex.IsMatch(lines[i], @"(?i)constraints are|timing constraints|routing errors|fully routed nets|of routable nets|DRC violations|^ERROR:|violations found|^# of errors|^PASS\b|^FAIL\b|^\s*\|\s*(Slice LUTs|Slice Registers|Block RAM Tile|DSPs)\s*\*?\s*\|"))
                    items.Add(lines[i]);
                if (lines[i].Contains("WNS(ns)") && i + 2 < lines.Length)
                {
                    items.Add(lines[i]);
                    items.Add(lines[i + 2]);
                }

                if (items.Count > 15)
                    break;
            }

            return Shorten(Safe(String.Join("\n", items)), size);
        }

        static string HeadTail(string raw, int size)
        {
            if (raw.Length <= size)
                return raw.Trim();
            int start = size * 2 / 3, tail = size - start - 10;
            int i = raw.LastIndexOfAny(new[] { '\n', '。', '！', '？' }, start);
            int j = raw.IndexOfAny(new[] { '\n', '。', '！', '？' }, raw.Length - tail);
            return raw.Substring(0, i > start / 2 ? i + 1 : start).Trim() + "\n…（节选）\n" + raw.Substring(j > 0 && j < raw.Length - tail / 2 ? j + 1 : raw.Length - tail).Trim();
        }

        internal static string Extract(ChangedFile f, int size)
        {
            if (f.Ext == "docx" || f.Ext == "xlsx")
                return HeadTail(Office(f), size);
            if (f.Ext == "html" || f.Ext == "htm")
            {
                if (f.Size > 16000000)
                    return "";
                return HeadTail(Html(ReadText(f, (int)Math.Min(f.Size, 16000000))), size);
            }

            if (f.Ext == "rpt")
                return ReportText(ReadText(f, 160000), size);
            if (f.Ext == "md" || f.Ext == "rst" || f.Ext == "txt")
            {
                if (f.Ext == "txt" && f.Score < 65)
                    return "";
                var s = Regex.Replace(ReadText(f, 48000), @"(?s)\x60\x60\x60.*?\x60\x60\x60", " ");
                return HeadTail(Safe(s), size);
            }

            if ((f.Ext == "csv" || f.Ext == "tsv") && f.Score >= 70)
            {
                string[] rows = ReadText(f, 32000).Replace("\r", "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (rows.Length < 2 || Regex.IsMatch(rows[0], @"(?i)邮箱|手机|姓名|联系|电话|个人|收款|账号|价格|客户|地址|供应商|银行卡|e-?mail|password|phone|secret|token"))
                    return "";
                var sample = rows.Length > 10 ? rows.Take(5).Concat(new[] { "（中间行略）" }).Concat(rows.Skip(rows.Length - 4)) : rows;
                return Shorten(Safe(String.Join("\n", sample)), size);
            }

            if (f.Ext == "json" && f.Score >= 70 && f.Size <= 450000)
            {
                string raw = ReadText(f, (int)f.Size);
                object o = new JavaScriptSerializer
                {
                    RecursionLimit = 35
                }.DeserializeObject(raw);
                return Safe(Flatten(o, 0, size));
            }

            if (WorkspaceScanner.Code.Contains(f.Ext))
            {
                var s = ReadText(f, 52000);
                var names = Regex.Matches(s, @"(?m)^\s*(?:(?:export|public|private|internal|static|async|sealed|partial|protected|override|virtual|inline|extern)\s+)*(?:def|class|void|function|struct|module|entity|enum|interface|func|fn|int|bool|string|float|double|Task(?:<\w+>)?)\s+([a-zA-Z_]\w{1,60})\b");
                return Shorten(Safe(String.Join("、", names.Cast<Match>().Select(m => m.Groups[1].Value).Distinct().Take(12))), size);
            }

            return "";
        }

        static int Size(ChangedFile f)
        {
            if (WorkspaceScanner.Code.Contains(f.Ext))
                return 160;
            if (f.Ext.StartsWith("htm"))
                return 3200;
            if (f.Ext == "docx" || f.Ext == "xlsx")
                return 2400;
            if (f.Ext == "txt" || f.Ext == "md" || f.Ext == "rst")
                return 1600;
            if (f.Ext == "csv" || f.Ext == "json" || f.Ext == "tsv")
                return 1250;
            if (f.Ext == "rpt")
                return 650;
            return 0;
        }

        // Capture recent machine-readable checks even when the main review page predates them.
        static string LatestChecks(Workspace w, List<ChangedFile> all, PrivateFolders privacy, CancellationToken token)
        {
            var b = new StringBuilder();
            DateTime published = all.Where(f => new[] { "xlsx", "docx", "htm", "html", "md", "pdf" }.Contains(f.Ext) && f.Score >= 70).Select(f => f.When).DefaultIfEmpty(w.Start).Max();
            int captured = 0;
            foreach (var f in all.Where(f => f.Ext == "json" && f.When > published && f.Size <= 260000 && Regex.IsMatch(f.Rel, @"(?i)(^|/)(measure(?:ments?)?|results?|checks?|tests?|evidence|analysis|review|proof|validation|reports?)/|(?:[_.-]|^)(?:home|ack|recovery|status|test|result|audit|final|summary|validation|verified)(?:[_.-]|$)")).OrderByDescending(f => f.When).Take(14))
            {
                token.ThrowIfCancellationRequested();
                if (captured >= 6 || b.Length > 2400)
                    break;
                try
                {
                    if (!WorkspaceScanner.ValidFile(w, f, privacy))
                        continue;
                    var o = new JavaScriptSerializer
                    {
                        RecursionLimit = 30
                    }.DeserializeObject(ReadText(f, (int)f.Size)) as Dictionary<string, object>;
                    if (o == null)
                        continue;
                    var data = new List<string>();
                    foreach (var key in new[]
                    {
                        "role",
                        "status",
                        "valid",
                        "passed",
                        "success",
                        "verified",
                        "result",
                        "verdict",
                        "attempted",
                        "motion",
                        "ticks",
                        "summary",
                        "problem",
                        "warnings",
                        "abort_sent",
                        "errors",
                        "runs",
                        "failed",
                        "peak",
                        "samples",
                        "host_time"
                    })
                    {
                        object v;
                        if (o.TryGetValue(key, out v) && v != null && !(v is IDictionary) && !(v is object[]))
                            data.Add(key + "=" + Number(v));
                    }

                    if (data.Count == 0)
                        continue;
                    foreach (var k in new[]
                    {
                        "after",
                        "port",
                        "scan",
                        "metrics",
                        "checks"
                    })
                    {
                        object v;
                        if (!o.TryGetValue(k, out v))
                            continue;
                        var sub = v as Dictionary<string, object>;
                        if (sub == null)
                            continue;
                        if (k == "scan")
                        {
                            foreach (var key in new[]
                            {
                                "samples",
                                "initial",
                                "final",
                                "valid",
                                "after"
                            })
                            {
                                object z;
                                if (!sub.TryGetValue(key, out z))
                                    continue;
                                if (key == "samples" && z is object[])
                                    data.Add("scan.samples.count=" + ((object[])z).Length);
                                else
                                    data.Add("scan." + key + "=" + Flatten(z, 0, 190).Replace("\n", " "));
                            }
                        }
                        else
                            data.Add(k + "=" + Flatten(sub, 0, 160).Replace("\n", " "));
                    }

                    string line = Safe(String.Join("  ", data));
                    if (line.Length == 0)
                        continue;
                    if (captured == 0)
                        b.AppendLine("【较新的检查记录】先后顺序按文件更新时间排列，仅代表所列检查的范围。");
                    b.AppendLine("[" + f.When.ToString("yyyy-MM-dd HH:mm:ss") + " " + Shorten(Safe(f.Rel), 76) + "] " + Shorten(line, 700));
                    captured++;
                }
                catch (Exception ex)
                {
                    if (ex is OperationCanceledException)
                        throw;
                }
            }

            return b.ToString();
        }

        // A missing source is never populated by reading another folder. Toggling
        // one source retains local edits to the other without rereading it.
        internal static ImportItem ReadSources(Workspace w, PrivateFolders privacy, CancellationToken token, bool files, bool chat, ImportItem keep = null, string[] chatIds = null)
        {
            token.ThrowIfCancellationRequested();
            if (w.Hidden || privacy.Broken || privacy.Blocked(w.Root) || !WorkspaceScanner.AllowedRoot(w.Root))
                throw new InvalidOperationException();
            if (keep != null && (!privacy.CanSend(keep) || !String.Equals(keep.Root, w.Root, StringComparison.OrdinalIgnoreCase) || keep.Day != w.Day || keep.Start != w.Start))
                throw new InvalidDataException();
            var item = new ImportItem
            {
                Root = w.Root,
                PrivacyStamp = privacy.Stamp,
                Name = Shorten(Safe(w.Label), 80),
                Since = w.Start, Day = w.Day
            };
            item.UpdateDisplay(w, keep == null ? null : keep.LocalTitle);
            var warnings = new List<string>();
            if (chat)
            {
                // Freeze selection even for a single chat. A later refresh must
                // never import an unrelated conversation created in this folder.
                var requested = chatIds ?? (keep == null ? null : keep.ChatIds);
                if (requested == null)
                {
                    if (w.Chats.Count != 1)
                        throw new InvalidDataException("有多条对话，请先选择要读取的标题。");
                    requested = new[] { w.Chats[0].Id };
                }
                var scope = new HashSet<string>(requested, StringComparer.OrdinalIgnoreCase);
                if (scope.Count < 1 || scope.Count > Conversation.MaxSessions)
                    throw new InvalidDataException("请选择 1 至 " + Conversation.MaxSessions + " 条对话。");
                if (keep != null && keep.HasChat && keep.ChatIds != null && scope.SetEquals(keep.ChatIds))
                {
                    item.Dialogue = keep.Dialogue;
                    item.ChatInfo = keep.ChatInfo;
                    item.ChangedChat = keep.ChangedChat;
                    item.ChatIds = keep.ChatIds.ToArray();
                }
                else
                {
                    var chosen = w.Chats.Where(e => scope.Contains(e.Id)).Select(e => e.Id).ToArray();
                    if (chosen.Length != scope.Count)
                        warnings.Add("部分已选对话已不在列表中，未自动补选。");
                    var digest = Conversation.Read(w, privacy, token, chosen);
                    if (!String.IsNullOrWhiteSpace(digest.Text))
                    {
                        item.Dialogue = digest.Text;
                        item.ChatInfo = digest.Info;
                        item.ChatIds = chosen;
                    }

                    if (digest.Warning != "")
                        warnings.Add(digest.Warning);
                }
            }

            if (files)
            {
                if (keep != null && keep.HasFiles)
                {
                    item.Text = keep.Text;
                    item.ChangedFiles = keep.ChangedFiles;
                }
                else
                    try
                    {
                        item.Text = Make(w, privacy, token).Text;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception)
                    {
                        warnings.Add("未找到可提取的工程文件。");
                    }
            }

            item.UpdateDisplay(w, keep == null ? null : keep.LocalTitle);
            item.ReadWarning = String.Join(" ", warnings);
            return item;
        }

        internal static ImportItem Make(Workspace w, PrivateFolders privacy, CancellationToken token)
        {
            if (w.Hidden || privacy.Broken || privacy.Blocked(w.Root) || !WorkspaceScanner.AllowedRoot(w.Root))
                throw new InvalidOperationException("该工作区不可用。");
            var all = w.Files.Where(x => x.Score >= 0 && x.When.Date >= w.Start && x.When.Date <= w.Day).OrderByDescending(x => x.Score).ThenByDescending(x => x.When).ToList();
            // Rotate across dates before taking additional folders from a busy day.
            var groups = all.GroupBy(x => x.When.Date)
                .SelectMany(day => day.GroupBy(x => x.Group).Select((g, i) => new { Group = g, Index = i }))
                .OrderBy(x => x.Index).ThenByDescending(x => x.Group.Max(f => f.Score))
                .ThenByDescending(x => x.Group.Max(f => f.When)).Take(12).Select(x => x.Group).ToList();
            var b = new StringBuilder();
            b.Append(LatestChecks(w, all, privacy, token));
            var index = new StringBuilder();
            var entries = new List<Queue<ChangedFile>>();
            foreach (var group in groups)
            {
                token.ThrowIfCancellationRequested();
                var docs = group.Where(f => !WorkspaceScanner.Code.Contains(f.Ext) && f.Score >= 0).Take(8).ToArray();
                var paths = group.Where(f => WorkspaceScanner.Code.Contains(f.Ext)).Take(6).ToArray();
                var names = docs.Concat(paths).Select(f => Shorten(Safe(f.Name), 68)).Where(n => n.Length > 0).Distinct().ToList();
                if (names.Count > 0)
                    index.AppendLine("【" + Period.Iso(group.First().When) + "  " + Safe(group.Key) + "】修改文件节选  " + Shorten(String.Join("、", names), 340));
                entries.Add(new Queue<ChangedFile>(group.Where(f => Size(f) > 0).Take(30)));
            }

            int read = 0, skipped = 0;
            var seen = new HashSet<string>();
            int max = Limit - index.Length - 70;
            for (int round = 0; round < 30 && read < 56 && b.Length < max - 200; round++)
            {
                foreach (var queue in entries)
                {
                    token.ThrowIfCancellationRequested();
                    if (b.Length > max - 200 || read >= 56)
                        break;
                    if (queue.Count == 0)
                        continue;
                    ChangedFile f = queue.Dequeue();
                    try
                    {
                        if (!WorkspaceScanner.ValidFile(w, f, privacy))
                        {
                            skipped++;
                            continue;
                        }

                        int budget = Math.Min(Size(f), max - b.Length - 130);
                        if (w.Start < w.Day && round == 0) budget = Math.Min(budget, Math.Max(150, max / groups.Count - 130));
                        if (budget < 80)
                            continue;
                        if ((f.Ext == "json" || f.Ext == "csv" || f.Ext == "tsv" || f.Ext == "txt") && f.Score < 65)
                            continue;
                        if (f.Ext == "rpt" && f.Score < 60 && !Regex.IsMatch(f.Name, @"(?i)drc|usage|utilization"))
                            continue;
                        read++;
                        string excerpt = Extract(f, budget);
                        if (excerpt.Length < 2 || !seen.Add(excerpt))
                            continue;
                        string kind = WorkspaceScanner.Code.Contains(f.Ext) ? "（符号名）" : "";
                        b.AppendLine("\n[" + f.When.ToString("yyyy-MM-dd HH:mm") + "  " + Shorten(Safe(f.Rel), 80) + kind + "]");
                        b.AppendLine(Shorten(excerpt, budget));
                    }
                    catch (Exception ex)
                    {
                        if (ex is OperationCanceledException)
                            throw;
                        skipped++;
                    }
                }
            }

            if (index.Length > 0)
                b.AppendLine().Append(index);
            if (w.Partial || skipped > 0 || entries.Any(q => q.Count > 0))
                b.AppendLine("（部分文件已变动、过大、无法读取或超出摘录范围。）");
            if (b.Length < 6)
                throw new InvalidOperationException("没有可用的文本或工程文件。");
            var item = new ImportItem
            {
                Root = w.Root,
                PrivacyStamp = privacy.Stamp,
                Name = Shorten(Safe(w.Label), 80),
                Since = w.Start, Day = w.Day,
                Text = Shorten(b.ToString().Trim(), Limit).Replace("\n", "\r\n").Replace("\r\r", "\r")
            };
            item.UpdateDisplay(w);
            return item;
        }
    }
}
