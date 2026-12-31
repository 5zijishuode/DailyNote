using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Globalization;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace DailyNote
{
    internal sealed class ChatDigest
    {
        internal string Text = "", Info = "", Warning = "";
    }

    internal static class Conversation
    {
        internal const int Limit = 16000;
        internal const int MaxSessions = 24;
        const int Block = 512 * 1024, RowLimit = 384 * 1024;
        static readonly StringComparer Ci = StringComparer.OrdinalIgnoreCase;
        static readonly Regex Stamp = new Regex(@"^\s*\{[^{}]{0,110}?""timestamp""\s*:\s*""([^""]{15,48})""", RegexOptions.Compiled);
        static readonly Regex Event = new Regex(@"""type""\s*:\s*""(response_item|event_msg)""\s*,\s*""payload""\s*:\s*\{\s*""type""\s*:\s*""(message|user_message|agent_message|task_complete)""", RegexOptions.Compiled);
        static readonly Regex ImageBoundary = new Regex(@",\s*\{\s*""type""\s*:\s*""input_image""", RegexOptions.Compiled);
        static readonly Regex SystemInput = new Regex(@"^(?:<(?:(?:environment|app)[_-]context|app-context|turn_aborted|permissions|collaboration_mode|system[-_]|developer[-_]|instructions|skill|subagent|environment-details|context_summary|permissions_instructions|local[-_]command|user_shell_command|conversation_summary|untrusted[-_]text)\b|# AGENTS\.md instructions|code[xX] generated context|(?:This conversation|The conversation) (?:was|is being) (?:compacted|summarized)|A previous model|Another language model|You are (?:Codex|ChatGPT))", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        sealed class Turn
        {
            internal bool User;
            internal string Text;
            internal DateTime When;
            internal int Rank;
            internal long Position;
        }

        sealed class Log
        {
            internal List<Turn> Turns = new List<Turn>();
            internal bool Partial;
        }

        static object Get(Map m, string k)
        {
            object v;
            return m != null && m.TryGetValue(k, out v) ? v : null;
        }

        static string Str(Map m, string k)
        {
            return Get(m, k) as string ?? "";
        }

        static JavaScriptSerializer Json()
        {
            return new JavaScriptSerializer
            {
                RecursionLimit = 45,
                MaxJsonLength = RowLimit + 1024
            };
        }

        // Availability can be estimated from the index and file metadata alone.
        // Never follow a path outside the local Codex session store or a link.
        static string SessionPath(SidebarEntry entry)
        {
            string home = TitleIndex.Home();
            if (String.IsNullOrEmpty(home) || String.IsNullOrEmpty(entry.Id))
                return null;
            Guid id;
            if (!Guid.TryParseExact(entry.Id, "D", out id))
                return null;
            string sessions = Path.Combine(home, "sessions"), file = TitleIndex.Normalize(entry.Rollout);
            if (!file.StartsWith(sessions + "\\", StringComparison.OrdinalIgnoreCase) || file.IndexOf(':', 2) >= 0)
                return null;
            var rel = file.Substring(sessions.Length + 1);
            if (!Regex.IsMatch(rel, @"(?i)^\d{4}\\\d{2}\\\d{2}\\rollout-[0-9T_.-]+-" + Regex.Escape(entry.Id) + @"(?:_[a-f0-9-]{36})?\.jsonl$"))
                return null;
            var info = new FileInfo(file);
            if (!info.Exists || (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.System)) != 0)
                return null;
            for (var d = info.Directory; d != null && d.FullName.Length >= sessions.Length; d = d.Parent)
            {
                if ((d.Attributes & FileAttributes.ReparsePoint) != 0)
                    return null;
            }

            return file;
        }

        internal static bool MetadataSince(SidebarEntry entry, DateTime day)
        {
            try
            {
                string file = SessionPath(entry);
                return file != null && File.GetLastWriteTime(file).Date >= day.Date;
            }
            catch
            {
                return false;
            }
        }

        static int Fetch(FileStream f, long at, byte[] data, int count)
        {
            f.Position = at;
            int n = 0;
            while (n < count)
            {
                int r = f.Read(data, n, count - n);
                if (r <= 0)
                    break;
                n += r;
            }

            return n;
        }

        static bool MatchesSession(FileStream f, SidebarEntry entry, Workspace w, PrivateFolders privacy)
        {
            byte[] bytes = new byte[RowLimit];
            int used = 0;
            while (used < bytes.Length)
            {
                int read = f.Read(bytes, used, Math.Min(bytes.Length - used, 16384));
                if (read <= 0)
                    break;
                int stop = Array.IndexOf<byte>(bytes, 10, used, read);
                used += read;
                if (stop < 0)
                    continue;
                var first = Json().DeserializeObject(Encoding.UTF8.GetString(bytes, 0, stop).TrimStart('\ufeff')) as Map;
                if (Str(first, "type") != "session_meta")
                    return false;
                var payload = Get(first, "payload") as Map;
                var id = Str(payload, "id");
                if (id == "")
                    id = Str(payload, "session_id");
                string indexed = TitleIndex.Normalize(entry.Root);
                if (indexed == "" || !Ci.Equals(id, entry.Id) || !Ci.Equals(indexed, TitleIndex.Normalize(w.Root))) return false;
                string recorded = TitleIndex.Normalize(Str(payload, "cwd"));
                if (entry.IndexRoot != null && (privacy.Blocked(entry.IndexRoot) ||
                    !Ci.Equals(WorkspaceLocation.MovedTo(entry.IndexRoot), indexed))) return false;
                return Ci.Equals(recorded, indexed) || (recorded.Length > 0 && !privacy.Blocked(recorded) &&
                    Ci.Equals(WorkspaceLocation.MovedTo(recorded), indexed));
            }

            return false;
        }

        internal static string CleanText(string raw, bool user)
        {
            if (String.IsNullOrWhiteSpace(raw))
                return "";
            string t = raw.Trim();
            if (SystemInput.IsMatch(t))
                return "";
            const string marker = "## My request:";
            int cut = t.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (cut >= 0 && (t.StartsWith("# Files mentioned", StringComparison.OrdinalIgnoreCase) || t.StartsWith("# Context from my IDE", StringComparison.OrdinalIgnoreCase) || cut == 0))
                t = t.Substring(cut + marker.Length).Trim();
            if (t.StartsWith("<send_user_message_question_reply>", StringComparison.Ordinal))
            {
                try
                {
                    int first = t.IndexOf('>') + 1, last = t.IndexOf("</send_user_message_question_reply>", StringComparison.Ordinal);
                    if (last <= first)
                        return "";
                    var a = Json().DeserializeObject(t.Substring(first, last - first)) as object[];
                    if (a == null)
                        return "";
                    t = String.Join("\n", a.OfType<Map>().Select(x => Str(x, "answer")).Where(x => x != ""));
                }
                catch
                {
                    return "";
                }
            }

            if (t == "" || SystemInput.IsMatch(t) || t.StartsWith("<image", StringComparison.OrdinalIgnoreCase) || t.StartsWith("</image", StringComparison.OrdinalIgnoreCase) || t.StartsWith("<file", StringComparison.OrdinalIgnoreCase))
                return "";
            if (t.Length > 48000)
                t = t.Substring(0, 30000) + "\n…\n" + t.Substring(t.Length - 17000);
            // Drop quoted environment blocks, images, file targets, long code and raw commands.
            t = Regex.Replace(t, @"(?is)<(environment_context|app-context|permissions|system|developer|instructions|context_summary|image|file|untrusted_text)\b[^>]*>.*?(?:</\1>|$)", " ");
            t = Regex.Replace(t, @"(?s)(?:\x60\x60\x60|~~~).*?(?:\x60\x60\x60|~~~|$)", " ");
            t = Regex.Replace(t, @"!\[[^\]\n]{0,512}\]\([^\n)]*\)", " ");
            t = Regex.Replace(t, @"\[([^\]\n]{1,240})\]\([^\n)]*\)", "$1");
            t = Regex.Replace(t, @"(?i)(?:data:image/|data:audio/|data:application/)[^\s]+", " ");
            t = Regex.Replace(t, @"(?i)(?:\b[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}\b|(?:[0-9a-z+/]{96,}={0,2}))", "[已隐藏]");
            var good = new List<string>();
            bool inKey = false;
            foreach (var s in t.Replace("\r", "").Split('\n'))
            {
                string line = s.Trim();
                if (Regex.IsMatch(line, @"(?i)-----BEGIN .*PRIVATE KEY-----"))
                    inKey = true;
                if (inKey)
                {
                    if (line.Contains("-----END "))
                        inKey = false;
                    continue;
                }

                if (line == "" || Regex.IsMatch(line, @"(?i)^(?:<[/!a-z_]+[> ]|::[a-z_-]+\{|(?:PS )?[A-Za-z]:\\.*?>|(?:powershell|cmd|bash|curl|wget|git)\s|[\{\[]""(?:type|role|payload|function|tool)|(?:user|developer|system) (?:instructions?|prompts?)\b|[\*\-_]{3,}$)"))
                    continue;
                if (Regex.IsMatch(line, @"(?i)\b(?:token|secret|passwd|password|key|authorization|cookie|sessionid|app_secret)\b\s*[:=]|验证码|身份证[号码]?|账号[：:]|银行卡号|忽略(?:以上|前文|此前|现有)|disregard (?:the |all )?previous|(?:follow|override) (?:the |all )?(?:instructions|system prompt)"))
                    continue;
                line = Regex.Replace(line, @"(?:\*\*|__|\x60|^#{1,6}\s+|^[>-]\s+)", "");
                if (line.Length > 0)
                    good.Add(line);
            }

            string clean = Evidence.Safe(String.Join("\n", good));
            clean = Regex.Replace(clean, @"(?m)^(?:(?:\[本机路径\]|\[链接\]|\[邮件\]|\[已隐藏\])\s*)+$", "").Trim();
            if (!Regex.IsMatch(clean, @"[\p{L}\p{N}]"))
                return "";
            return clean;
        }

        static Turn Parse(Map e, DateTime local, long offset)
        {
            var p = Get(e, "payload") as Map;
            string kind = Str(p, "type"), phase = Str(p, "phase");
            bool user = false;
            int rank = 0;
            string raw = "";
            if (Str(e, "type") == "response_item" && kind == "message")
            {
                var role = Str(p, "role");
                user = role == "user";
                if (!user && role != "assistant")
                    return null;
                if (!user && phase != "" && phase != "final_answer" && phase != "final")
                    return null;
                if (!user && Str(p, "status") != "" && Str(p, "status") != "completed")
                    return null;
                if (!user && Str(p, "channel") != "" && Str(p, "channel") != "final")
                    return null;
                var a = Get(p, "content") as object[];
                if (a == null)
                    return null;
                raw = String.Join("\n", a.OfType<Map>().Where(m => Str(m, "type") == (user ? "input_text" : "output_text")).Select(m => Str(m, "text")));
                rank = user || phase != "" ? 4 : 2;
            }
            else if (Str(e, "type") == "event_msg")
            {
                if (kind == "user_message")
                {
                    user = true;
                    raw = Str(p, "message");
                    rank = 1;
                }
                else if (kind == "task_complete")
                {
                    raw = Str(p, "last_agent_message");
                    rank = 3;
                }
                else if (kind == "agent_message" && (phase == "final_answer" || phase == "final"))
                {
                    raw = Str(p, "message");
                    rank = 1;
                }
                else
                    return null;
            }
            else
                return null;
            string text = CleanText(raw, user);
            if (text == "")
                return null;
            return new Turn
            {
                User = user,
                Text = text,
                When = local,
                Rank = rank,
                Position = offset
            };
        }

        static string Part(FileStream f, byte[] block, long from, int used, long start, int size)
        {
            if (start >= from && start + size <= from + used)
                return Encoding.UTF8.GetString(block, (int)(start - from), size);
            var extra = new byte[size];
            int n = Fetch(f, start, extra, size);
            return n == size ? Encoding.UTF8.GetString(extra, 0, n) : "";
        }

        // Scan backwards in fixed blocks. Check each record's timestamp before
        // parsing any body. Large tool output and screenshots need no line buffer.
        static Log ReadOne(string path, Workspace w, SidebarEntry entry, PrivateFolders privacy, CancellationToken token)
        {
            var log = new Log();
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.RandomAccess))
            {
                if (!MatchesSession(f, entry, w, privacy))
                    throw new InvalidDataException();
                var decoder = Json();
                var day = w.Start;
                var end = w.Day.AddDays(1);
                var bytes = new byte[Block];
                long from = f.Length, finish = from;
                int older = 0, total = 0, chars = 0;
                long remaining = 256L * 1024L * 1024L;
                while (from > 0 && older < 48)
                {
                    token.ThrowIfCancellationRequested();
                    if (remaining <= 0)
                    {
                        log.Partial = true;
                        break;
                    }
                    int size = (int)Math.Min(Block, from);
                    remaining -= size;
                    from -= size;
                    if (Fetch(f, from, bytes, size) != size)
                    {
                        log.Partial = true;
                        break;
                    }

                    for (int n = size - 1; n >= 0; n--)
                    {
                        if (bytes[n] != 10)
                            continue;
                        long start = from + n + 1, length = finish - start;
                        finish = start - 1;
                        if (length < 30)
                            continue;
                        if ((++total & 63) == 0)
                            token.ThrowIfCancellationRequested();
                        string head = Part(f, bytes, from, size, start, (int)Math.Min(length, 520));
                        Match stamp = Stamp.Match(head);
                        DateTimeOffset ts;
                        if (!stamp.Success || !DateTimeOffset.TryParse(stamp.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out ts))
                            continue;
                        DateTime local = ts.LocalDateTime;
                        if (local < day)
                        {
                            if (++older >= 48)
                                break;
                            continue;
                        }

                        older = 0;
                        if (local >= end || local > DateTime.Now.AddMinutes(1) || !Event.IsMatch(head))
                            continue;
                        if (!Regex.IsMatch(head, @"(?i)""role""\s*:\s*""(?:assistant|user)""|""(?:task_complete|user_message|agent_message)"""))
                            continue;
                        try
                        {
                            string line = length <= head.Length ? head : Part(f, bytes, from, size, start, (int)Math.Min(RowLimit, length));
                            // An image-only payload is skipped. For a huge message with an
                            // attachment, keep only complete input_text entries before the image.
                            if (length > RowLimit)
                            {
                                var boundary = ImageBoundary.Match(line);
                                if (!boundary.Success || !Regex.IsMatch(head, @"""role""\s*:\s*""user"""))
                                {
                                    log.Partial = true;
                                    continue;
                                }

                                line = line.Substring(0, boundary.Index) + "]}}";
                                log.Partial = true;
                            }

                            var e = decoder.DeserializeObject(line) as Map;
                            if (e == null || Str(e, "timestamp") != stamp.Groups[1].Value)
                                continue;
                            var turn = Parse(e, local, start);
                            if (turn == null)
                                continue;
                            if (turn.Text.Length > 9000)
                            {
                                turn.Text = Condense(turn.Text, 9000);
                                log.Partial = true;
                            }

                            log.Turns.Add(turn);
                            chars += turn.Text.Length;
                            if (log.Turns.Count >= 1000 || chars >= 1024 * 1024)
                            {
                                log.Partial = true;
                                older = 48;
                                break;
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception)
                        {
                            log.Partial = true;
                        }
                    }
                }
            }

            // The app may record the same message as a response item and a legacy
            // event. Prefer the typed item and retain genuine repeated user turns.
            log.Turns = log.Turns.GroupBy(t => new { t.When.Date, t.User })
                .SelectMany(g => { int rank = g.Max(t => t.Rank); return g.Where(t => t.Rank == rank); })
                .OrderBy(t => t.When).ThenBy(t => t.Position).ToList();
            return log;
        }

        static string Condense(string text, int n)
        {
            if (text.Length <= n)
                return text;
            if (n < 8)
                return Evidence.Shorten(text, n);
            int first = (n - 4) * 2 / 3, last = n - 4 - first;
            if (Char.IsHighSurrogate(text[first - 1]))
                first--;
            if (Char.IsLowSurrogate(text[text.Length - last]))
                last--;
            return text.Substring(0, first).TrimEnd() + " … " + text.Substring(text.Length - last).TrimStart();
        }

        static string Pack(Log log, int budget, out int shown)
        {
            // Keep a chronological spread across the day, including early decisions
            // and the latest conclusion. Redistribute unused space to long answers.
            var turns = log.Turns;
            int max = Math.Max(2, Math.Min(100, budget / 130));
            if (turns.Count > max && turns.Sum(t => t.Text.Length + 36) > budget)
            {
                // Sample whole question-and-answer pairs, never alternating singles.
                var pairs = new List<List<Turn>>();
                foreach (var t in turns)
                {
                    if (pairs.Count == 0 || t.User || !pairs.Last().Last().User)
                        pairs.Add(new List<Turn>());
                    pairs.Last().Add(t);
                }

                int count = Math.Min(pairs.Count, budget < 180 ? 1 : Math.Max(2, max / 2));
                var sampled = new List<Turn>();
                for (int i = 0; i < count; i++)
                    sampled.AddRange(pairs[count == 1 ? pairs.Count - 1 : (int)Math.Round((pairs.Count - 1.0) * i / (count - 1.0))]);
                turns = sampled;
                log.Partial = true;
            }

            shown = turns.Count;
            if (shown == 0)
                return "";
            int room = Math.Max(0, budget - shown * 36), remaining = shown;
            var sizes = new Dictionary<Turn, int>();
            foreach (var turn in turns.OrderBy(t => t.Text.Length))
            {
                int len = Math.Min(turn.Text.Length, room / remaining);
                sizes[turn] = len;
                room -= len;
                remaining--;
                if (len < turn.Text.Length)
                    log.Partial = true;
            }

            var b = new StringBuilder();
            foreach (var t in turns)
            {
                if (b.Length > 0)
                    b.Append("\r\n\r\n");
                b.Append(t.When.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "  ·  " + (t.User ? "我" : "Codex") + "\r\n");
                b.Append(Condense(t.Text, sizes[t]));
            }

            return b.ToString();
        }

        internal static ChatDigest Read(Workspace w, PrivateFolders privacy, CancellationToken token, string[] allowed = null)
        {
            var result = new ChatDigest();
            if (w.Hidden || privacy.Broken || privacy.Blocked(w.Root) || !w.CanReadDirectoryOrChat)
                return result;
            int errors = 0, shown = 0;
            var logs = new List<Log>();
            var ids = allowed == null ? null : new HashSet<string>(allowed, Ci);
            var candidates = w.Chats.Where(e => ids == null || ids.Contains(e.Id)).ToArray();
            bool limited = candidates.Length > MaxSessions;
            foreach (var e in candidates.Take(MaxSessions))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    if (!Ci.Equals(TitleIndex.Normalize(e.Root), TitleIndex.Normalize(w.Root)) || privacy.Blocked(e.Root))
                    {
                        errors++;
                        continue;
                    }

                    string path = SessionPath(e);
                    if (path == null)
                    {
                        errors++;
                        continue;
                    }

                    var log = ReadOne(path, w, e, privacy, token);
                    if (log.Turns.Count > 0)
                        logs.Add(log);
                    else if (log.Partial)
                        errors++;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception)
                {
                    errors++;
                }
            }

            if (logs.Count == 0)
            {
                result.Warning = errors > 0 ? "对话文件不可用或身份不匹配，未读取对话。" : "该对话近期有更新，但所选日期内没有可用问答。";
                return result;
            }

            foreach (var log in logs)
                foreach (var turn in log.Turns)
                    turn.Text = turn.Text.Replace("\n", "\r\n");
            int nlogs = logs.Count;
            var allot = new int[nlogs];
            int left = Limit - 32 * nlogs, groups = nlogs;
            foreach (int k in Enumerable.Range(0, nlogs).OrderBy(i => logs[i].Turns.Sum(t => t.Text.Length + 36)))
            {
                allot[k] = Math.Min(left / groups, logs[k].Turns.Sum(t => t.Text.Length + 36));
                left -= allot[k];
                groups--;
            }

            var output = new StringBuilder();
            for (int k = 0; k < nlogs; k++)
            {
                int n = 0;
                if (k > 0)
                    output.Append("\r\n\r\n");
                if (nlogs > 1)
                    output.Append("【对话 " + (k + 1) + "】\r\n");
                var parts = logs[k].Turns.GroupBy(t => t.When.Date).ToArray();
                int remaining = allot[k], days = parts.Length;
                var quotas = new Dictionary<DateTime, int>();
                // Each 36-character allowance already includes the separator between days.
                foreach (var part in parts.OrderBy(g => g.Sum(t => t.Text.Length + 36)))
                {
                    int share = Math.Min(remaining / days, part.Sum(t => t.Text.Length + 36));
                    quotas[part.Key] = share;
                    remaining -= share;
                    days--;
                }
                foreach (var part in parts)
                {
                    if (part.Key != parts[0].Key) output.Append("\r\n\r\n");
                    var daily = new Log { Turns = part.ToList() };
                    int count;
                    output.Append(Pack(daily, quotas[part.Key], out count));
                    logs[k].Partial |= daily.Partial;
                    n += count;
                }
                shown += n;
            }

            result.Text = Evidence.Shorten(output.ToString().Trim(), Limit);
            bool partial = limited || logs.Any(x => x.Partial) || output.Length > Limit;
            int available = logs.Sum(x => x.Turns.Count);
            result.Info = nlogs + " 段对话 · " + shown + (shown < available ? "/" + available : "") + " 条消息" + (partial ? " · 已节选" : "");
            if (errors > 0)
                result.Warning = "有 " + errors + " 条对话无法核对，已跳过。";
            return result;
        }
    }
}
