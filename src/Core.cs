using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Collections.Generic;

namespace DailyNote
{
    internal static class Assets
    {
        // Parse only the XAML shipped in this assembly. Each window owns its resource tree.
        internal static System.Windows.Window CreateWindow(string markup)
        {
            var window = (System.Windows.Window)System.Windows.Markup.XamlReader.Parse(markup);
            ApplyTheme(window);
            return window;
        }

        internal static void ApplyTheme(System.Windows.Window window)
        {
            var controls = (System.Windows.ResourceDictionary)System.Windows.Markup.XamlReader.Parse(Read("Controls.xaml"));
            window.Resources.MergedDictionaries.Add(controls);
        }

        internal static string Read(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (var r = new StreamReader(s, Encoding.UTF8))
                return r.ReadToEnd();
        }
    }

    internal sealed class Report
    {
        public string[] today { get; set; }
        public string[] tomorrow { get; set; }
        public string[] support { get; set; }
        public string planKind { get; set; }
        public string planQuote { get; set; }
        public string helpQuote { get; set; }
        public string detailTip { get; set; }
    }

    internal class Draft
    {
        internal string Today = "", Tomorrow = "", Support = "", Warning = "", PlanQuote = "", HelpQuote = "", Tip = "";
        internal bool Suggested;
        internal static string Clean(string s)
        {
            if (String.IsNullOrWhiteSpace(s))
                return "";
            return Regex.Replace(s.Trim(), @"\s*[\r\n]+\s*", " ").Trim();
        }

        internal static string Display(string[] list)
        {
            var lines = list.Select(Clean).Select(x => Regex.Replace(x, @"^(?:[-*•·]\s+|[0-9]{1,2}(?:[、)）]|\.(?!\d))\s*)", "")).Where(x => x.Length > 0).Distinct().ToArray();
            return String.Join(Environment.NewLine, lines.Select((x, i) => lines.Length == 1 ? x : (i + 1) + "、" + x));
        }

        static string Compact(string s)
        {
            return Regex.Replace(s ?? "", @"\s+", "");
        }

        // A model can quote the tail of a negative statement ("不需要" -> "需要").
        // Check the surrounding clause as well, and require more than a label.
        static bool Cited(string source, string quote, bool plan, bool weekly = false)
        {
            string text = Regex.Replace(source ?? "", @"[^\S\r\n]", "");
            string value = Regex.Replace(quote ?? "", @"[^\S\r\n]", "");
            if (value.Count(Char.IsLetterOrDigit) < 4)
                return false;
            int i = text.IndexOf(value, StringComparison.Ordinal);
            if (i < 0)
                return false;
            const string breaks = "。！？!?，,；;\n\r";
            int before = i, after = i + value.Length;
            while (before > 0 && i - before < 28 && breaks.IndexOf(text[before - 1]) < 0)
                before--;
            if (breaks.IndexOf(value[value.Length - 1]) < 0)
                while (after < text.Length && after - i - value.Length < 28 && breaks.IndexOf(text[after]) < 0)
                    after++;
            string context = text.Substring(before, after - before);
            if (plan)
            {
                string marker = weekly ? @"下周|下星期|下一周|下个星期|下礼拜|nextweek" : @"明天|明日|次日|明早|明晚|下一工作日|下个工作日|明上午|明下午|tomorrow";
                string action = Regex.Replace(value, marker + "|计划|安排", "", RegexOptions.IgnoreCase);
                return Regex.IsMatch(value, marker, RegexOptions.IgnoreCase) && action.Count(Char.IsLetterOrDigit) >= 2
                    && !Regex.IsMatch(context, @"不安排|没有(?:明确)?(?:计划|安排)|暂无(?:计划|安排)|取消|已撤回|尚未决定|待定|不确定|未确定|暂不|不再|不打算|不准备|不计划|[?？]");
            }
            return Regex.IsMatch(value, @"协助|帮忙|协调|借|配合|需要|希望|请|支持|help|support", RegexOptions.IgnoreCase)
                && !Regex.IsMatch(context, @"无需|不需要|不必|无须|不用|不再|暂不|取消|已解决|已协调|没有.*(?:协助|帮助|请求)|notneeded|nohelp|nosupport|don'tneed|donotneed", RegexOptions.IgnoreCase);
        }

        static HashSet<string> Numbers(string value)
        {
            return new HashSet<string>(Regex.Matches(value ?? "", @"\d+(?:\.\d+)?").Cast<Match>().Select(x => x.Value));
        }

        internal static Draft Parse(string output, string notes, bool suggestions, string projectText = "", bool weekly = false)
        {
            if (String.IsNullOrWhiteSpace(output) || output.Length > 100000)
                throw new InvalidDataException("返回内容为空或过长，已保留原稿。");
            Report r = null;
            try
            {
                r = new JavaScriptSerializer().Deserialize<Report>(output.Trim());
            }
            catch (Exception)
            {
            }

            if (r == null || r.today == null || r.tomorrow == null || r.support == null ||
                r.today.Concat(r.tomorrow).Concat(r.support).Any(x => x == null || x.Length > 24000) ||
                !(new[] { "given", "suggested", "none" }).Contains(r.planKind))
                throw new InvalidDataException("返回的报告格式不完整。请再试一次，原稿已保留。");
            var d = new Draft
            {
                Today = Display(r.today),
                Tip = Clean(r.detailTip)
            };
            var warns = new List<string>();
            bool given = r.planKind == "given" && Cited(notes, r.planQuote, true, weekly);
            bool noPlan = Regex.IsMatch(Compact(notes), (weekly ? @"(?:下周|下星期|下一周|下个星期|下礼拜)" : @"(?:明天|明日|下一工作日)") + @"(?:暂时|目前|还)?(?:(?:没有|暂无|无)(?:明确)?(?:工作)?(?:安排|计划)|不安排工作|休假|请假)");
            if (given || suggestions && !noPlan && r.planKind != "none")
            {
                d.Tomorrow = Display(r.tomorrow);
                d.Suggested = !given && d.Tomorrow != "";
                if (given)
                    d.PlanQuote = Clean(r.planQuote);
            }

            if (Cited(notes, r.helpQuote, false))
            {
                d.Support = Display(r.support);
                d.HelpQuote = Clean(r.helpQuote);
            }
            else if (Display(r.support) != "")
                warns.Add("协助请求缺少原文依据，已留空");
            var known = Numbers(notes + " " + projectText);
            var numbers = known.Select(x =>
            {
                double v;
                return Double.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : Double.NaN;
            }).ToArray();
            var extra = Numbers(String.Join(" ", r.today.Concat(r.tomorrow).Concat(r.support))).Except(known).Where(x =>
            {
                int p = x.IndexOf('.');
                if (p < 0 || x.Length - p > 12)
                    return true;
                double v;
                if (!Double.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v))
                    return true;
                return !numbers.Any(n => Math.Round(n, x.Length - p - 1) == v);
            }).ToArray();
            if (extra.Length > 0)
                warns.Add("请核对新增数字 " + String.Join("、", extra.Take(4)));
            if (d.Today == "" && d.Tomorrow == "" && d.Support == "")
                throw new InvalidDataException("没有提取到工作内容。请补充做了什么，或下一步打算做什么。");
            if (d.Today == "")
                warns.Add(weekly ? "请补充本周总结" : "请补充今日总结");
            if (d.Tomorrow == "")
                warns.Add(weekly ? "请补充下周计划" : "请补充明日计划");
            d.Warning = String.Join("，", warns);
            return d;
        }

        internal static string All(string today, string tomorrow, string help)
        {
            var parts = new List<string>();
            string[] a =
            {
                today,
                tomorrow,
                help
            };
            for (int i = 0; i < 3; i++)
                if (!String.IsNullOrWhiteSpace(a[i]))
                    parts.Add(Names[i] + Environment.NewLine + a[i].Trim());
            return String.Join(Environment.NewLine + Environment.NewLine, parts);
        }

        internal static readonly string[] Names =
        {
            "今日总结",
            "明日计划",
            "需要协调与帮助"
        };
    }

    internal static class Writer
    {
        // Catch likely accidental credentials even after someone edits an excerpt.
        // This is a final local guard, not a comprehensive data classifier.
        static readonly Regex Credentials = new Regex(@"(?i)(?:(?<![a-z0-9])sk-(?:proj-|svcacct-|admin-)?[a-z0-9_-]{20,}|(?<![a-z0-9])gh[pousr]_[a-z0-9_]{20,}|-----BEGIN (?:[A-Z0-9]+ )?PRIVATE KEY-----|(?:OPENAI_API_KEY|api[_ -]?key|authorization)\s*[:=：]\s*[""']?(?:bearer\s+)?[a-z0-9_./+=~-]{12,})", RegexOptions.Compiled);
        internal static void CheckForCredentials(string notes, List<ImportItem> items)
        {
            if (Credentials.IsMatch(notes ?? "") || items.Any(x => Credentials.IsMatch(x.Dialogue ?? "") || Credentials.IsMatch(x.Text ?? "")))
                throw new InvalidDataException("在要点或摘录中发现疑似密钥，已停止发送。请删除后重试，密钥只填在模型设置里。");
        }

        internal const string Example = "调了电机驱动板，低速抖动比之前小了，原因还没确定。\r\n和结构同事核对了安装孔，间距还差 0.5 mm。\r\n明天换两组参数再测。\r\n需要测试同事帮忙借台示波器。";
        static readonly string[] Styles =
        {
            "精简。把相关工作合并成简短的要点，去掉重复背景，保留重要的条件和结论。",
            "自然。按事项组织，用朴素的工程语言写清操作、当前进度和已有结果，读起来像本人写的{报告}。",
            "详细。对照原文把每个事项的对象、采取的动作、发现和待确认事项写清楚。可把口语省略的主语或对象补齐，保留条件和过程细节。不能用假设、臆测或套话扩充篇幅。"
        };
        internal static string Guidance(int style, List<ImportItem> items, Period period = null)
        {
            var workspace = (items ?? new List<ImportItem>()).ToArray();
            string mode = workspace.Length == 0 ? "本次只有个人笔记，按笔记写。" : "本次包含所选工作区的区间素材。" + (workspace.All(x => !x.HasFiles) ? "本次只有讨论记录与可能的手写要点。把方案论证作为工作本身，清楚写出可选路径、取舍、结论边界和待验证项。" : "") + (style == 2 ? "使用详细工作{报告}模式。信息充分时，{总结}按工作事项分成 5 至 9 项，约 800 至 1500 个汉字，内容更丰富时可以写得更长。每项以简洁的工作对象或动作开头，随后写方法、讨论依据、可复核的数据、结果解释、当前限制。每项可写三至五句。先讲关键进展，再写分项依据。尤其保留负面结果、未通过的目标和下一步依赖。技术细节多时宁可分条，不压成三句。不够时按事实写，不凑篇幅。" : "按用户选择的精简或自然程度写，不必覆盖所有次要细节。");
            var range = period ?? Period.Default(false);
            string rules = (Assets.Read("writing.txt") + "\n写作风格采用" + Styles[style] + "\n" + mode)
                .Replace("{报告}", range.Kind).Replace("{总结}", range.Names[0])
                .Replace("{计划}", range.Names[1]).Replace("{下期}", range.Weekly ? "下周" : "明天");
            if (range.Weekly)
            {
                // Keep the response schema stable for both providers.
                return rules + "\n工作周报的统计区间为 " + range.Range +
                    "（含首尾）。today 汇总整个区间，按项目归并跨日进展，写清起点、关键变化、最新结论和未解决风险。" +
                    "不要逐天拼接日报，不要重复累计滚动统计。缺记录的日期不补写。tomorrow 只写下周安排，历史对话的明天不等于下周。";
            }
            return rules +
                "\n日报对应 " + Period.Iso(range.Last) + "，取材范围 " + range.Range +
                "。早于日报日期的记录只用于背景与进展对比，不能计为当日成果。";
        }

        internal static string Payload(string notes, bool suggest, List<ImportItem> items, Period period = null)
        {
            // Only reviewed content and an opaque project number cross the boundary.
            var data = ImportItem.Projects(items ?? new List<ImportItem>()).Select((group, i) => new
            {
                workspace = "项目 " + (i + 1),
                date = Period.Iso(group.First().Day),
                startDate = Period.Iso(group.First().Start),
                discussion = String.Join("\n\n", group.Where(x => x.HasChat).Select(x => x.Dialogue)),
                fileExcerpt = String.Join("\n\n", group.Where(x => x.HasFiles && !x.MergedOnly)
                    .OrderBy(x => x.ParentRoot != null).Select(x => x.Text))
            }).ToArray();
            return new JavaScriptSerializer().Serialize(new { reportType = (period ?? Period.Default(false)).Kind, notes = notes.Trim(), allowSuggestion = suggest, projects = data });
        }

        internal static string Prompt(string notes, int style, bool suggest, List<ImportItem> items = null, Period period = null)
        {
            return Guidance(style, items, period) + "\n工作记录如下\n" + Payload(notes, suggest, items, period);
        }

        internal static string FindCli()
        {
            // Prefer the signed-in desktop app's versioned binary. Never search the current directory.
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenAI", "Codex", "bin");
            try
            {
                if (Directory.Exists(root))
                {
                    string f = Directory.GetDirectories(root).Select(d => Path.Combine(d, "codex.exe")).Where(File.Exists).OrderByDescending(x => File.GetLastWriteTimeUtc(x)).FirstOrDefault();
                    if (f != null)
                        return f;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            foreach (var raw in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                string path = raw.Trim().Trim('"');
                if (!Regex.IsMatch(path, @"^[A-Za-z]:\\"))
                    continue;
                try
                {
                    string d = Path.GetFullPath(path).TrimEnd('\\');
                    if (d.Equals(Environment.CurrentDirectory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) || d.Equals(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                        continue;
                    string f = Path.Combine(d, "codex.exe");
                    if (File.Exists(f))
                        return f;
                }
                catch (ArgumentException)
                {
                }
                catch (NotSupportedException)
                {
                }
                catch (IOException)
                {
                }
            }

            return null;
        }

        const string Args = "exec --ignore-user-config --no-subagents --no-read-memories --ephemeral --skip-git-repo-check --sandbox read-only --web-search disabled --disable shell_tool --disable unified_exec --disable apps --disable plugins --disable hooks --disable image_generation --disable browser_use --disable multi_agent_v2 --enable skip_host_skill_discovery --effort low --color never --output-schema schema.json -";
        static void Stop(Process p)
        {
            try
            {
                if (!p.HasExited)
                    p.Kill();
            }
            catch (InvalidOperationException)
            {
            }
            catch (System.ComponentModel.Win32Exception)
            {
            }
        }

        internal static ProcessStartInfo StartInfo(string cli, string args, string dir)
        {
            var info = new ProcessStartInfo(cli, args)
            {
                WorkingDirectory = dir,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            foreach (string key in info.EnvironmentVariables.Keys.Cast<string>().ToArray())
                if ((key.StartsWith("CODEX_", StringComparison.OrdinalIgnoreCase) && !key.Equals("CODEX_HOME", StringComparison.OrdinalIgnoreCase)) || key.StartsWith("OPENAI_", StringComparison.OrdinalIgnoreCase))
                    info.EnvironmentVariables.Remove(key);
            return info;
        }

        internal static async Task<string> CheckCodex(string cli, CancellationToken cancel)
        {
            if (String.IsNullOrWhiteSpace(cli))
                throw new InvalidDataException("未找到 codex.exe。请安装并登录 Codex，或选择官方 API。");
            cancel.ThrowIfCancellationRequested();
            using (var p = new Process
            {
                StartInfo = StartInfo(cli, "login status", Path.GetTempPath())
            })
            using (var time = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                time.CancelAfter(TimeSpan.FromSeconds(15));
                p.Start();
                using (time.Token.Register(() => Stop(p)))
                {
                    var a = p.StandardError.ReadToEndAsync();
                    var b = p.StandardOutput.ReadToEndAsync();
                    p.StandardInput.Close();
                    await Task.Run(() => p.WaitForExit()).ConfigureAwait(false);
                    cancel.ThrowIfCancellationRequested();
                    if (time.IsCancellationRequested)
                        throw new TimeoutException("检查登录状态超时。请重新打开 Codex 后再试。");
                    string status = (await a.ConfigureAwait(false)) + "\n" + (await b.ConfigureAwait(false));
                    if (p.ExitCode != 0 || !Regex.IsMatch(status, @"(?im)^\s*logged in using chatgpt\b"))
                        throw new InvalidDataException("未检测到 ChatGPT 登录。请在 Codex 中登录，或在模型设置中选择官方 API。");
                }
            }

            return "已检测到 Codex 的 ChatGPT 登录状态，未发送素材。";
        }

        static Exception Explain(string error)
        {
            // Never surface raw logs. Codex echoes the prompt on standard error.
            var e = error.ToLowerInvariant();
            if (e.Contains("unexpected argument") || e.Contains("unknown feature") || e.Contains("unrecognized option"))
                return new InvalidDataException("Codex 命令版本不兼容。请更新 Codex 桌面版后重试。");
            if (e.Contains("usage limit") || e.Contains("quota") || e.Contains("rate limit") || e.Contains("429 too many"))
                return new InvalidDataException("Codex 暂时已达使用限制。请稍后再试，原稿已保留。");
            if (e.Contains("unauthorized") || e.Contains("not logged in") || e.Contains("auth required") || e.Contains("401 ") || e.Contains("invalid_grant") || e.Contains("please sign in"))
                return new InvalidDataException("请在 Codex 桌面版中重新登录后再试。无需填写 API Key。");
            return new InvalidDataException("Codex 未能完成扩写。请检查网络和登录状态后重试，原稿已保留。");
        }

        internal static async Task<Draft> Run(string notes, int style, bool allowSuggestion, CancellationToken cancel, List<ImportItem> items = null, Period period = null)
        {
            items = ImportItem.Clone(items);
            if (String.IsNullOrWhiteSpace(notes) && items.Count == 0)
                throw new InvalidDataException("请勾选工作区或输入工作要点。");
            if (items.Any(x => !x.Ready))
                throw new InvalidDataException("有空白素材，请补充或取消这一项。");
            if (items.Sum(s => s.Length) > 48000)
                throw new InvalidDataException("所选素材超过 48,000 字符，请删减后再试。");
            period = period ?? Period.Default(false);
            if (!period.Current || items.Any(x => !period.Matches(x)))
                throw new InvalidDataException("素材日期已过期或不一致，请在工作区重新选择近 7 天内的日期。");
            if (items.Count > 0)
            {
                var privacy = new PrivateFolders();
                if (items.Any(x => !privacy.CanSend(x)))
                    throw new InvalidDataException("排除设置已变更或工作区已排除。请重新选择并核对素材。");
            }

            if (notes.Length > 8000)
                throw new InvalidDataException("要点超过 8000 字，请分次整理。");
            CheckForCredentials(notes, items);
            cancel.ThrowIfCancellationRequested();
            var profile = Preferences.Current.Copy();
            if (profile.InvalidConfig)
                throw new InvalidDataException("设置文件无法读取。请在模型设置中重新确认后再生成。");
            if (profile.UseApi)
            {
                var answer = await OpenAiClient.Shared.Generate(profile, Guidance(style, items, period), Payload(notes, allowSuggestion, items, period), cancel);
                cancel.ThrowIfCancellationRequested();
                return Draft.Parse(answer, notes, allowSuggestion, String.Join("\n", items.Select(x => (x.Text ?? "") + "\n" + (x.Dialogue ?? ""))), period.Weekly);
            }

            string cli = FindCli();
            if (String.IsNullOrEmpty(cli))
                throw new InvalidDataException("未找到 codex.exe。请安装 Codex 并登录，或在模型设置中改用官方 API。");
            await CheckCodex(cli, cancel);
            string dir = Path.Combine(Path.GetTempPath(), "DailyNote-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir, "schema.json");
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(path, Assets.Read("schema.json"), new UTF8Encoding(false));
                var info = StartInfo(cli, Args, dir);
                using (var p = new Process
                {
                    StartInfo = info
                })
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    limit.CancelAfter(TimeSpan.FromSeconds(items.Count == 0 ? 150 : 260));
                    p.Start();
                    using (limit.Token.Register(() => Stop(p)))
                    {
                        try
                        {
                            Task<string> stdout = p.StandardOutput.ReadToEndAsync();
                            Task<string> stderr = p.StandardError.ReadToEndAsync();
                            byte[] input = new UTF8Encoding(false).GetBytes(Prompt(notes, style, allowSuggestion, items, period) + "\n");
                            await p.StandardInput.BaseStream.WriteAsync(input, 0, input.Length).ConfigureAwait(false);
                            p.StandardInput.Close();
                            await Task.Run(() => p.WaitForExit()).ConfigureAwait(false);
                            var result = await stdout.ConfigureAwait(false);
                            string err = await stderr.ConfigureAwait(false);
                            limit.Token.ThrowIfCancellationRequested();
                            if (p.ExitCode != 0 || String.IsNullOrWhiteSpace(result))
                                throw Explain(err);
                            return Draft.Parse(result, notes, allowSuggestion, String.Join("\n", items.Select(x => (x.Text ?? "") + "\n" + (x.Dialogue ?? ""))), period.Weekly);
                        }
                        catch
                        {
                            Stop(p);
                            cancel.ThrowIfCancellationRequested();
                            if (limit.IsCancellationRequested)
                                throw new TimeoutException("本次生成已超时，请检查网络后重试。");
                            throw;
                        }
                    }
                }
            }
            finally
            {
                try
                {
                    File.Delete(path);
                    Directory.Delete(dir, false);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
