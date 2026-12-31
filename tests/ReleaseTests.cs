using System;
using System.IO;
using System.Text;
using System.Net;
using System.Net.Http;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace DailyNote
{
    internal static partial class Tests
    {
        static string fakeKey = "test-" + new string('m', 31);
        static Provider FakeProvider()
        {
            return new Provider
            {
                UseApi = true,
                Model = "gpt-5-mini",
                KeyMode = KeySource.Session,
                SessionKey = fakeKey
            };
        }

        sealed class MockHttp : HttpMessageHandler
        {
            internal int Count, Status = 200;
            internal Uri Target;
            internal string Verb, Authorization, RequestBody = "", Result = "";
            internal bool Wait, FailNetwork;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                Count++;
                Target = request.RequestUri;
                Verb = request.Method.Method;
                Authorization = request.Headers.Authorization.ToString();
                RequestBody = request.Content == null ? "" : await request.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (FailNetwork)
                    throw new HttpRequestException("hidden-private-server-text " + fakeKey);
                if (Wait)
                    await Task.Delay(6000, token).ConfigureAwait(false);
                return new HttpResponseMessage((HttpStatusCode)Status)
                {
                    Content = new StringContent(Result, Encoding.UTF8, "application/json")
                };
            }
        }

        static Exception Failure(Action a)
        {
            try
            {
                a();
                return null;
            }
            catch (Exception e)
            {
                return e;
            }
        }

        // 运行离线发布用例时覆盖飞书映射，不启动浏览器或调用服务。
        static void ReleaseCases()
        {
            DraftCases(); // 原有草稿导入和回写
            FeishuCases(); // 校对飞书两栏和三栏的最终正文
            ProviderCases(); // 本机账号与设置
            NetworkCases(); // 模拟模型服务
            ScopeCases(); // 素材范围
        }

        // 用虚构草稿核对映射、提交开关初始状态和打包资源，不加载个人配置。
        static void FeishuCases()
        {
            var draft = new[] { "核对样件", "整理结果", "需要图纸" }; // 三栏内容必须彼此独立
            var two = Feishu.MapFields(draft, 2); // 飞书表单少一栏时合并协助事项
            Verify(two.SequenceEqual(new[] { "核对样件\r\n\r\n需要协调与帮助\r\n需要图纸", "整理结果" }), "Feishu two fields"); // 计划不重复
            Verify(Feishu.MapFields(draft, 3).SequenceEqual(new[] { "核对样件", "整理结果", "需要图纸" }), "Feishu three fields"); // 切回三栏原稿不变
            var view = (Window)System.Windows.Markup.XamlReader.Parse(Assets.Read("Feishu.xaml")); // 验证内嵌窗口可加载
            Verify(!((Button)view.FindName("Submit")).IsEnabled && Assets.Read("Feishu.cjs").Length > 0, "Feishu defaults"); // 未核对不能提交
            view.Close(); // 释放本次的离线窗口
            string folder = Path.GetFullPath("feishu-test"); // 只在离线用例的隔离目录准备驱动
            string node = Feishu.Driver(folder); // 直接使用内嵌资源，不查全局安装
            string package = Path.Combine(Path.GetDirectoryName(node), "package"); // 同版本模块与运行时相邻
            Verify(File.Exists(node) && File.Exists(Path.Combine(package, "index.js")), "Feishu bundled driver"); // 首次解压即可找到两个入口
        }

        static void DraftCases()
        {
            for (int mask = 1; mask < 8; mask++)
            {
                var values = new[]
                {
                    (mask & 1) == 0 ? "" : "讨论两种方案。",
                    (mask & 2) == 0 ? "" : "对比时序。",
                    (mask & 4) == 0 ? "" : "协调试验设备。"
                };
                var path = Path.GetFullPath("partial " + mask + ".txt");
                Preferences.AtomicText(path, DraftFiles.Encode(values), true);
                var d = DraftFiles.Read(path);
                Verify(d.Values.SequenceEqual(values) && !d.Pending, "open exported sections " + mask);
            }

            var lines = new[]
            {
                "正文\r\n明日计划\r\n\\保留这一行",
                "试验待确认",
                ""
            };
            var copy = DraftFiles.Decode(DraftFiles.Encode(lines, true));
            Verify(copy.Values.SequenceEqual(lines) && copy.Pending, "ambiguous headings round-trip and confirmation retained");
            Verify(Failure(() => DraftFiles.Decode("unrelated file")) != null && Failure(() => DraftFiles.Decode("今日总结\n正文\n今日总结\nother")) != null, "invalid draft rejected");
            Verify(ui.OpenDraft(Path.GetFullPath("partial 1.txt")) && Get<TextBox>("Field0").Text.Contains("方案") && Get<TextBox>("Field1").Text == "", "today-only draft reopens in editor");
            Press("Clear");
            string pendingFile = Path.GetFullPath("proposal.txt");
            Preferences.AtomicText(pendingFile, DraftFiles.Encode(lines, true), true);
            Verify(ui.OpenDraft(pendingFile) && Get<Button>("Save").IsEnabled && !Get<Button>("Copy1").IsEnabled && !Get<Button>("CopyAll").IsEnabled, "unconfirmed plan can be saved without unlocking copy");
            Verify(DraftFiles.Decode(ui.ExportDraft()).Pending, "editor export retains pending status");
            Press("Confirm");
            Verify(!DraftFiles.Decode(ui.ExportDraft()).Pending && Get<Button>("Copy1").IsEnabled, "editor removes pending marker only after confirmation");
            Press("Clear");
        }

        static void ProviderCases()
        {
            var root = Path.GetFullPath("local-state");
            var path = Path.Combine(root, "preferences.json");
            var p = FakeProvider();
            var temp = Preferences.Save(p, path);
            Verify(temp.Key() == fakeKey && !File.ReadAllText(path).Contains(fakeKey), "session key excluded from file");
            Verify(Failure(() => Preferences.Read(path).Key()) != null, "session key unavailable after restart");
            p.KeyMode = KeySource.Windows;
            var protectedCopy = Preferences.Save(p, path);
            Verify(protectedCopy.SessionKey == "" && protectedCopy.Ciphertext != "" && Preferences.Read(path).Key() == fakeKey, "DPAPI round-trip under current Windows identity");
            Verify(!File.ReadAllText(path).Contains(fakeKey), "saved Windows key encrypted");
            var poison = protectedCopy.Copy();
            poison.Ciphertext = "corrupted";
            Verify(Failure(() => poison.Key()) is InvalidDataException, "broken DPAPI data requires explicit repair");
            Preferences.Save(new Provider(), path);
            Verify(Preferences.Read(path).Ciphertext == "" && !File.ReadAllText(path).Contains(protectedCopy.Ciphertext), "changing to Codex discards encrypted key");
            try
            {
                Environment.SetEnvironmentVariable("OPENAI_API_KEY", fakeKey);
                p.KeyMode = KeySource.EnvironmentVariable;
                p.SessionKey = "";
                Preferences.Save(p, path);
                Verify(Preferences.Read(path).Key() == fakeKey && !File.ReadAllText(path).Contains(fakeKey), "environment key resolved on demand, never written");
                var cli = Writer.StartInfo("codex.exe", "login status", root);
                Verify(!cli.EnvironmentVariables.ContainsKey("OPENAI_API_KEY") && !cli.UseShellExecute && cli.CreateNoWindow, "Codex child does not inherit API mode secret");
                Environment.SetEnvironmentVariable("OPENAI_API_KEY", null);
                Verify(Failure(() => Preferences.Read(path).Key()) is InvalidDataException, "missing environment key does not silently switch provider");
            }
            finally
            {
                Environment.SetEnvironmentVariable("OPENAI_API_KEY", null);
            }

            File.WriteAllText(path, "{broken");
            Verify(Preferences.Read(path).InvalidConfig, "invalid settings fail closed");
            Verify(Preferences.Read(root).InvalidConfig && new PrivateFolders(root).Broken, "invalid data path never silently treated as missing");
            Verify(Failure(() => Provider.ValidModel("https://invalid.example/a")) != null && Failure(() => Provider.ValidModel("../../models")) != null && Failure(() => Provider.ValidModel("sk-not-a-model")) != null, "model id cannot substitute an endpoint or key");
            Verify(Failure(() => Provider.ValidKey("Bearer " + fakeKey)) != null && Failure(() => Provider.ValidKey(fakeKey + "\nX: value")) != null, "invalid credential syntax rejected");
            var view = new Settings(null, new Provider());
            Render(view.View, "settings-login", 684, 659);
            ((RadioButton)view.View.FindName("ApiMode")).IsChecked = true;
            Verify(((StackPanel)view.View.FindName("ApiPanel")).Visibility == Visibility.Visible, "provider chooser opens API panel");
            Render(view.View, "settings-api", 684, 659);
            Render(view.View, "settings-small", 548, 440);
            var secret = (PasswordBox)view.View.FindName("Secret");
            secret.Password = fakeKey;
            Verify(view.Candidate().Key() == fakeKey, "typed key used for current API session");
            ((ComboBox)view.View.FindName("KeyMode")).SelectedIndex = (int)KeySource.EnvironmentVariable;
            Verify(secret.Password.Length == 0 && !secret.IsEnabled, "changing key source clears old typed value");
            var savedView = new Settings(null, protectedCopy);
            Verify(((PasswordBox)savedView.View.FindName("Secret")).Password == "" && savedView.Candidate().Key() == fakeKey, "encrypted key can be reused without populating secret field");
        }

        static void NetworkCases()
        {
            var handler = new MockHttp();
            var client = new OpenAiClient(handler);
            var provider = FakeProvider();
            var ct = CancellationToken.None;
            var json = new JavaScriptSerializer();
            var sources = new List<ImportItem>
            {
                new ImportItem
                {
                    Root = @"X:\synthetic-local-folder",
                    Name = "private-folder-id",
                    LocalTitle = "sidebar-title",
                    Text = "文件样本",
                    Dialogue = "讨论样本",
                    Day = DateTime.Today
                }
            };
            string input = Writer.Payload("今天讨论优化", true, sources);
            Verify(input.Contains("讨论样本") && input.Contains("文件样本") && !input.Contains("private-folder-id") && !input.Contains("sidebar-title") && !input.Contains("synthetic-local"), "no source path, title or folder label in transport");
            handler.Result = "{\"id\":\"gpt-5-mini\"}";
            Dispatch(client.Check(provider, ct));
            Verify(handler.Target.AbsoluteUri == "https://api.openai.com/v1/models/gpt-5-mini" && handler.Verb == "GET" && handler.RequestBody == "", "model probe sends no report material");
            handler.Result = json.Serialize(new { status = "completed", output = new object[] { new { type = "reasoning", summary = new string[0] }, new { type = "message", role = "assistant", status = "completed", content = new[] { new { type = "output_text", text = Fixture } } } } });
            var output = client.Generate(provider, Writer.Guidance(2, sources), input, ct);
            Dispatch(output);
            var d = Draft.Parse(output.Result, Writer.Example, true);
            Verify(!d.Suggested && d.Today.Contains("电机驱动板"), "API structured output after non-message items");
            string structuredPayload = handler.RequestBody;
            var previous = Preferences.Current;
            try
            {
                OpenAiClient.Shared = client;
                Preferences.Current = provider;
                Get<TextBox>("Notes").Text = Writer.Example;
                Dispatch(ui.Generate());
                string old = Get<TextBox>("Field0").Text;
                Verify(old.Contains("电机驱动板") && Get<TextBlock>("ProviderBadge").Text == "OpenAI API" && Get<Button>("Copy1").IsEnabled, "full UI routes to mocked official transport");
                handler.Status = 401;
                Dispatch(ui.Generate());
                Verify(Get<TextBlock>("Status").Text.Contains("401") && Get<TextBox>("Field0").Text == old, "API auth failure keeps the editable draft");
                handler.Status = 200;
                handler.Wait = true;
                var inFlight = ui.Generate();
                Verify(Get<TextBox>("Notes").IsReadOnly && !Get<Button>("Settings").IsEnabled, "busy state locks edits and provider changes");
                Press("Generate");
                Dispatch(inFlight);
                Verify(Get<TextBox>("Field0").Text == old && !Get<TextBox>("Notes").IsReadOnly && Get<Button>("Settings").IsEnabled, "API cancel restores editor");
                handler.Wait = false;
                Press("Clear");
            }
            finally
            {
                Preferences.Current = previous;
                OpenAiClient.Shared = null;
            }

            Verify(Draft.Parse(Fixture.Replace("明天换两组参数再测。", "调了电机驱动板"), Writer.Example, true).Suggested, "arbitrary exact quote cannot falsely confirm a plan");
            Verify(Draft.Parse(Fixture.Replace("需要测试同事帮忙借台示波器。", "无需协助。"), "无需协助。", true).Support == "", "negative support statement cannot invent a request");
            Verify(Draft.Parse(Fixture, "不需要测试同事帮忙借台示波器。", true).Support == "", "negation before a partial quote cannot create a help request");
            Verify(Draft.Parse(Fixture, "已取消明天换两组参数再测。", false).Tomorrow == "", "cancelled plans cannot be marked as confirmed");
            Verify(Draft.Parse(Fixture, "已完成讨论。明天暂无安排。", true).Tomorrow == "", "explicitly empty plan suppresses a new AI proposal");
            Verify(Draft.Parse(Fixture.Replace("明天换两组参数再测。", "明天"), "明天", true).Suggested, "a time label alone never verifies a plan");
            Verify(Draft.Parse(Fixture.Replace("明天换两组参数再测。", "明日计划"), "明日计划", true).Suggested, "an empty heading never counts as an explicit commitment");
            var envelope = (Map)json.DeserializeObject(structuredPayload);
            var format = (Map)((Map)envelope["text"])["format"];
            Verify(handler.Verb == "POST" && handler.Target.AbsoluteUri == "https://api.openai.com/v1/responses" && handler.Authorization == "Bearer " + fakeKey, "official endpoint and per-request bearer auth");
            Verify(!(bool)envelope["store"] && (bool)format["strict"] && (string)format["type"] == "json_schema" && !(bool)((Map)format["schema"])["additionalProperties"] && (string)envelope["input"] == input && !structuredPayload.Contains(fakeKey) && !envelope.ContainsKey("tools"), "strict schema, store off, no secrets or tools in payload");
            using (var real = OpenAiClient.NewHandler())
            {
                Verify(!real.AllowAutoRedirect && !real.UseCookies && !real.UseDefaultCredentials, "redirects, cookies and default credentials disabled");
            }

            foreach (var status in new[]
            {
                301,
                400,
                401,
                403,
                404,
                408,
                413,
                422,
                429,
                500,
                502,
                503,
                504
            })
            {
                handler.Status = status;
                handler.Result = json.Serialize(new { error = new { code = "invalid_request_error", message = "private-body " + fakeKey } });
                int n = handler.Count;
                Exception error = Failure(() => Dispatch(client.Generate(provider, "instructions", input, ct)));
                Verify(error is InvalidDataException && handler.Count == n + 1 && !error.Message.Contains(fakeKey) && !error.Message.Contains("private-body"), "safe single request for HTTP " + status);
            }

            handler.Status = 429;
            handler.Result = "{\"error\":{\"code\":\"insufficient_quota\"}}";
            Verify(Failure(() => Dispatch(client.Generate(provider, "i", input, ct))).Message.Contains("额度"), "quota exhaustion distinguished from throttling");
            handler.Status = 400;
            handler.Result = "{\"error\":{\"code\":\"context_length_exceeded\"}}";
            Verify(Failure(() => Dispatch(client.Generate(provider, "i", input, ct))).Message.Contains("精简"), "excess context has actionable message");
            handler.Status = 200;
            foreach (var raw in new[]
            {
                "bad-response",
                "{}",
                "{\"status\":\"incomplete\",\"incomplete_details\":{\"reason\":\"max_output_tokens\"}}",
                "{\"status\":\"completed\",\"output\":[{\"role\":\"assistant\",\"type\":\"message\",\"content\":[{\"type\":\"refusal\",\"refusal\":\"hidden-content\"}]}]}",
                "{\"status\":\"completed\",\"output\":[]}",
                new string('a', 1024 * 1024 + 1)
            })
            {
                handler.Result = raw;
                var ex = Failure(() => Dispatch(client.Generate(provider, "i", input, ct)));
                Verify(ex is InvalidDataException && !ex.Message.Contains("hidden-content"), "reject incomplete, malformed, refusal or oversized API reply");
            }

            handler.FailNetwork = true;
            var fail = Failure(() => Dispatch(client.Check(provider, ct)));
            Verify(fail is InvalidDataException && !fail.Message.Contains(fakeKey) && !fail.Message.Contains("hidden-private"), "network failure hides raw exceptions");
            handler.FailNetwork = false;
            handler.Wait = true;
            using (var cancel = new CancellationTokenSource())
            {
                var action = client.Generate(provider, "i", input, cancel.Token);
                cancel.Cancel();
                Verify(Failure(() => Dispatch(action)) is OperationCanceledException, "API cancellation interrupts transport");
            }

            Verify(Failure(() => Dispatch(client.Send(provider, input, ct, 1))) is TimeoutException, "transport timeout reported accurately");
            var bad = FakeProvider();
            bad.InvalidConfig = true;
            int prior = handler.Count;
            Verify(Failure(() => Dispatch(client.Check(bad, ct))) != null && handler.Count == prior, "corrupt profile never performs network I/O");
        }

        static void ScopeCases()
        {
            string sentinel = "sk-" + "proj-" + new string('x', 48);
            var stop = Failure(() => Writer.CheckForCredentials(sentinel, new List<ImportItem>()));
            Verify(stop is InvalidDataException && !stop.Message.Contains(sentinel), "key pasted into notes stopped locally without echo");
            Verify(Failure(() => Writer.CheckForCredentials("密钥是" + sentinel, new List<ImportItem>())) is InvalidDataException, "key attached to Chinese words still stopped");
            Verify(Failure(() => Writer.CheckForCredentials("API key：\"" + fakeKey + "\"", new List<ImportItem>())) is InvalidDataException, "quoted API key with full-width punctuation stopped");
            Verify(Failure(() => Writer.CheckForCredentials("safe", new List<ImportItem> { new ImportItem { Dialogue = sentinel } })) is InvalidDataException, "secret added in a manually edited chat excerpt cannot reach the provider");
            var a = new PrivateFolders();
            var b = new PrivateFolders();
            string folder = Path.GetFullPath("safe-sample");
            string nested = Path.Combine(folder, "skip");
            string other = Path.GetFullPath("second-protected-sample");
            var x = new ImportItem
            {
                Root = folder,
                PrivacyStamp = a.Stamp,
                Text = "示例",
                Day = DateTime.Today
            };
            Verify(!a.Set(nested, true) && b.Set(other, true), "concurrent change detected within the exclusion update lock");
            var fresh = new PrivateFolders();
            Verify(fresh.Blocked(nested) && fresh.Blocked(other), "overlapping windows cannot lose another exclusion");
            Verify(!fresh.CanSend(x), "privacy changes invalidate older material, including a parent directory snapshot");
            Verify(Failure(() => Dispatch(Writer.Run("", 2, true, CancellationToken.None, new List<ImportItem> { x }))) is InvalidDataException, "submission guard refuses stale material before the CLI or API");
            a.Set(nested, false);
            b.Set(other, false);
            var f = Path.GetFullPath("invalid-rules.txt");
            File.WriteAllText(f, "oops");
            var corrupt = new PrivateFolders(f);
            Verify(corrupt.Broken && corrupt.Blocked(folder) && !corrupt.CanSend(x), "unreadable exclusion list fails closed");
            x.Day = DateTime.Today.AddDays(-1);
            Verify(Failure(() => Dispatch(Writer.Run("", 2, true, CancellationToken.None, new List<ImportItem> { x }))) is InvalidDataException, "stale day fails before any network call");
        }
    }
}
