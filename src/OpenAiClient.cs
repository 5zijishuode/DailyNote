using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace DailyNote
{
    // The only direct HTTP integration. No configurable endpoint, third-party
    // relay, cross-host redirect, request logs, or automatic retry on a paid POST.
    internal sealed class OpenAiClient
    {
        const int ResponseLimit = 1024 * 1024;
        const string Api = "https://api.openai.com/v1/";
#if QA
        // A test binary must never send a direct API request.
        internal static OpenAiClient Shared;
#else
        internal static readonly OpenAiClient Shared = new OpenAiClient(NewHandler());
#endif
        readonly HttpClient http;
        internal static HttpClientHandler NewHandler()
        {
            return new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseDefaultCredentials = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
        }

        internal OpenAiClient(HttpMessageHandler handler)
        {
            http = new HttpClient(handler);
            http.Timeout = Timeout.InfiniteTimeSpan;
        }

        static JavaScriptSerializer Json()
        {
            return new JavaScriptSerializer
            {
                MaxJsonLength = ResponseLimit,
                RecursionLimit = 48
            };
        }

        static object Get(Map data, string key)
        {
            object value;
            return data != null && data.TryGetValue(key, out value) ? value : null;
        }

        static string Field(Map data, string key)
        {
            return Get(data, key) as string ?? "";
        }

        static Map Decode(string value)
        {
            try
            {
                return Json().DeserializeObject(value) as Map;
            }
            catch (Exception)
            {
                return null;
            }
        }

        internal static string BuildRequest(string model, string guidance, string input)
        {
            var schema = Json().DeserializeObject(Assets.Read("schema.json"));
            return Json().Serialize(new { model = Provider.ValidModel(model), store = false, instructions = guidance, input = input, max_output_tokens = 8192, text = new { format = new { type = "json_schema", name = "daily_note", strict = true, schema = schema } } });
        }

        internal static string Extract(string body)
        {
            var root = Decode(body);
            if (root == null)
                throw new InvalidDataException("API 返回了无法解析的数据。请检查网络代理，原稿已保留。");
            if (Field(root, "status") == "incomplete")
            {
                bool capped = Field(Get(root, "incomplete_details") as Map, "reason") == "max_output_tokens";
                throw new InvalidDataException(capped ? "输出达到长度上限。请减少素材或选择精简模式。" : "API 未完成本次回答，请核对内容后重试。");
            }

            if (Field(root, "status") != "completed" || Get(root, "error") != null)
                throw new InvalidDataException("API 未正常完成生成，原稿已保留。请检查模型设置后重试。");
            var output = Get(root, "output") as object[] ?? new object[0];
            var result = new StringBuilder();
            foreach (var msg in output.OfType<Map>())
            {
                if (Field(msg, "type") != "message" || Field(msg, "role") != "assistant")
                    continue;
                if (Field(msg, "status") != "" && Field(msg, "status") != "completed")
                    throw new InvalidDataException("收到未完成的回答，请稍后再试。");
                var content = Get(msg, "content") as object[] ?? new object[0];
                foreach (var part in content.OfType<Map>())
                {
                    if (Field(part, "type") == "refusal")
                        throw new InvalidDataException("模型没有接受这次请求。请核对素材，与工作无关的内容可以删除。");
                    if (Field(part, "type") == "output_text")
                        result.Append(Field(part, "text"));
                }
            }

            if (result.ToString().Trim().Length == 0)
                throw new InvalidDataException("未收到日报正文。请选择支持 Responses 结构化输出的文本模型。");
            return result.ToString();
        }

        static InvalidDataException Error(int status, string raw, bool probe)
        {
            // API error text can echo a prompt or a key. Only interpret known codes.
            string code = Field(Get(Decode(raw), "error") as Map, "code");
            if (status >= 300 && status < 400)
                return new InvalidDataException("API 请求遇到重定向，已停止。请检查网络代理。");
            if (status == 401)
                return new InvalidDataException("401 认证失败。检查 API Key 是否正确、被撤销或属于其他项目。");
            if (status == 403)
                return new InvalidDataException(probe ? "403 无权查看模型。只允许生成的密钥可能无法检查，仍可保存后手动试用。" : "403 请求被拒。请检查项目权限、模型访问范围及服务可用性。");
            if (status == 404 || code == "model_not_found")
                return new InvalidDataException("404 找不到该模型或无访问权限。请在模型设置中核对模型 ID。");
            if (status == 408 || status == 504)
                return new InvalidDataException("服务响应超时。请稍后重试，避免重复计费。");
            if (status == 429 || status == 402)
                return new InvalidDataException(status == 402 || code == "insufficient_quota" || code == "billing_hard_limit_reached" ? "API 可用额度不足。请检查对应项目的余额、预算和计费设置。" : "429 请求过于频繁。请稍后重试或减少本次素材。");
            if (status == 413 || code == "context_length_exceeded")
                return new InvalidDataException("内容超过模型限制，请精简素材或减少工作区数量。");
            if (status == 400 || status == 422)
                return new InvalidDataException("API 不接受本次参数。请检查模型是否支持 Responses 和结构化输出。");
            if (status >= 500)
                return new InvalidDataException("OpenAI 服务暂时不可用。请稍后手动重试，软件不会重复发送。");
            return new InvalidDataException("API 请求失败（HTTP " + status + "）。请检查网络、模型和账户设置。");
        }

        static async Task<string> ReadBounded(HttpContent content, CancellationToken cancel)
        {
            if (content == null)
                return "";
            if (content.Headers.ContentLength.GetValueOrDefault() > ResponseLimit)
                throw new InvalidDataException("API 返回内容过大，已中止读取。");
            using (var stream = await content.ReadAsStreamAsync().ConfigureAwait(false))
            using (var output = new MemoryStream())
            {
                var bytes = new byte[8192];
                for (;;)
                {
                    cancel.ThrowIfCancellationRequested();
                    int n = await stream.ReadAsync(bytes, 0, bytes.Length, cancel).ConfigureAwait(false);
                    if (n == 0)
                        break;
                    if (output.Length + n > ResponseLimit)
                        throw new InvalidDataException("API 返回内容过大，已中止读取。");
                    output.Write(bytes, 0, n);
                }

                return Encoding.UTF8.GetString(output.ToArray()).TrimStart('\ufeff');
            }
        }

        internal async Task<string> Check(Provider profile, CancellationToken cancel)
        {
            string text = await Send(profile, null, cancel, 20).ConfigureAwait(false);
            if (Field(Decode(text), "id") != profile.Model)
                throw new InvalidDataException("未能核对模型 ID。请检查网络和模型名称。");
            return "密钥可访问此模型。未发送日报素材，实际生成还需要 Responses 写入权限。";
        }

        internal async Task<string> Generate(Provider profile, string guidance, string input, CancellationToken cancel)
        {
            string body = BuildRequest(profile.Model, guidance, input);
            return Extract(await Send(profile, body, cancel, 240).ConfigureAwait(false));
        }

        internal async Task<string> Send(Provider profile, string payload, CancellationToken cancel, int seconds)
        {
            cancel.ThrowIfCancellationRequested();
            if (profile.InvalidConfig || !profile.UseApi)
                throw new InvalidDataException("请先确认官方 API 设置。");
            string model = Provider.ValidModel(profile.Model);
            string key = profile.Key();
            bool probe = payload == null;
            var target = new Uri(Api + (probe ? "models/" + Uri.EscapeDataString(model) : "responses"));
            using (var request = new HttpRequestMessage(probe ? HttpMethod.Get : HttpMethod.Post, target))
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                request.Headers.UserAgent.ParseAdd("DailyNote/1.0");
                if (!probe)
                    request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
                timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
                try
                {
                    using (var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false))
                    using (timeout.Token.Register(response.Dispose))
                    {
                        string text = await ReadBounded(response.Content, timeout.Token).ConfigureAwait(false);
                        timeout.Token.ThrowIfCancellationRequested();
                        if (!response.IsSuccessStatusCode)
                            throw Error((int)response.StatusCode, text, probe);
                        return text;
                    }
                }
                catch (InvalidDataException)
                {
                    throw;
                }
                catch (Exception)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (timeout.IsCancellationRequested)
                        throw new TimeoutException("API 请求超时，软件没有重发。请核对网络和本次用量。");
                    throw new InvalidDataException("无法连接 api.openai.com。请检查网络、代理和系统时间，软件没有重发。");
                }
            }
        }
    }
}
