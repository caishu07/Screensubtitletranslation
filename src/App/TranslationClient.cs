using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ScreenSubtitlePaddle
{
    /// <summary>
    /// OpenAI 兼容的翻译客户端（LM Studio / Ollama / vLLM / OpenAI 都适用）。
    /// OCR 模式下只发文字，视觉模式下发截图，两种请求都走 /chat/completions。
    /// </summary>
    public sealed class TranslationClient : IDisposable
    {
        public const string NoSubtitle = "无字幕";

        /// <summary>最近一次请求体与返回原文，供 --once 自检写日志排查。</summary>
        public static string LastRequestBody = "";
        public static string LastRawResponse = "";
        public static string LastParseError = "";

        private readonly HttpClient client;
        private readonly string baseUrl;
        private readonly string model;
        private readonly string token;
        private readonly string language;
        private readonly bool textOnly;
        private readonly bool noThink;
        private bool noThinkExtras = true;
        private bool disposed;

        public TranslationClient(string url, string model, string token, string language, bool textOnly)
            : this(url, model, token, language, textOnly, true)
        {
        }

        public TranslationClient(string url, string model, string token, string language, bool textOnly, bool noThink)
        {
            this.baseUrl = NormalizeBase(url);
            this.model = string.IsNullOrEmpty(model) ? "gpt-4o-mini" : model;
            this.token = token == null ? "" : token;
            this.language = string.IsNullOrEmpty(language) ? "简体中文" : language;
            this.textOnly = textOnly;
            this.noThink = noThink;
            this.client = CreateClient(true);
        }

        private static string NormalizeBase(string url)
        {
            string b = (url == null ? "" : url.Trim()).TrimEnd('/');
            if (b.Length == 0)
            {
                b = "http://127.0.0.1:1234/v1";
            }
            if (!b.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !b.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                b = "http://" + b;
            }
            return b;
        }

        private string Endpoint
        {
            get
            {
                if (this.baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
                {
                    return this.baseUrl + "/chat/completions";
                }
                return this.baseUrl + "/v1/chat/completions";
            }
        }

        private string ModelsEndpoint
        {
            get
            {
                if (this.baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
                {
                    return this.baseUrl + "/models";
                }
                return this.baseUrl + "/v1/models";
            }
        }

        /// <summary>
        /// Ollama 原生的模型清单接口。有的 Ollama 版本/镜像没实现 OpenAI 的 /v1/models，
        /// 但 /api/tags 一直是有的，所以作为兜底。
        /// </summary>
        private string NativeTagsEndpoint
        {
            get
            {
                string root = this.baseUrl;
                if (root.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
                {
                    root = root.Substring(0, root.Length - 3);
                }
                return root + "/api/tags";
            }
        }

        private static HttpClient CreateClient(bool useProxy)
        {
            HttpClientHandler handler = new HttpClientHandler();
            handler.UseProxy = useProxy;
            handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            HttpClient c = new HttpClient(handler);
            c.Timeout = TimeSpan.FromSeconds(120);
            return c;
        }

        // ---- 请求 ----

        private HttpRequestMessage NewRequest(HttpMethod method, string url, string body)
        {
            HttpRequestMessage req = new HttpRequestMessage(method, url);
            if (!string.IsNullOrEmpty(this.token))
            {
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + this.token);
            }
            if (body != null)
            {
                req.Content = new StringContent(body, new UTF8Encoding(false), "application/json");
            }
            return req;
        }

        /// <summary>
        /// 读取服务端模型列表：先走 OpenAI 兼容的 /v1/models，
        /// 不行再退到 Ollama 原生的 /api/tags（两种返回格式都认）。
        /// </summary>
        public async Task<List<string>> Models(CancellationToken cancel)
        {
            List<string> ids = new List<string>();
            string lastError = null;
            try
            {
                ids = await this.FetchModels(this.ModelsEndpoint, cancel).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
            }
            if (ids.Count == 0)
            {
                try
                {
                    List<string> native = await this.FetchModels(this.NativeTagsEndpoint, cancel).ConfigureAwait(false);
                    if (native.Count > 0)
                    {
                        ids = native;
                        lastError = null;
                    }
                }
                catch (Exception ex)
                {
                    if (lastError == null)
                    {
                        lastError = ex.Message;
                    }
                }
            }
            if (ids.Count == 0 && lastError != null)
            {
                throw new HttpRequestException(lastError);
            }
            ids.Sort(StringComparer.OrdinalIgnoreCase);
            return ids;
        }

        private async Task<List<string>> FetchModels(string url, CancellationToken cancel)
        {
            using (HttpRequestMessage req = NewRequest(HttpMethod.Get, url, null))
            using (HttpResponseMessage resp = await this.client.SendAsync(req, cancel).ConfigureAwait(false))
            {
                string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    throw new HttpRequestException(FriendlyStatus(resp.StatusCode, body));
                }
                return ParseModelIds(body);
            }
        }

        /// <summary>
        /// 兼容两种返回：{"data":[{"id":...}]} 与 {"models":[{"name"/"model":...}]}。
        /// 注意 JavaScriptSerializer 把 JSON 数组反序列化成 ArrayList 而不是 object[]，
        /// 所以这里必须按 IList 处理（之前用 object[] 导致列表永远是空的）。
        /// </summary>
        private static List<string> ParseModelIds(string body)
        {
            List<string> ids = new List<string>();
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            Dictionary<string, object> map = serializer.Deserialize<Dictionary<string, object>>(body);
            if (map == null)
            {
                return ids;
            }
            AppendIds(map, "data", "id", ids);
            AppendIds(map, "models", "id", ids);
            AppendIds(map, "models", "name", ids);
            AppendIds(map, "models", "model", ids);
            return ids;
        }

        private static void AppendIds(Dictionary<string, object> map, string arrayKey, string idKey, List<string> ids)
        {
            object raw;
            if (!map.TryGetValue(arrayKey, out raw))
            {
                return;
            }
            System.Collections.IList list = raw as System.Collections.IList;
            if (list == null)
            {
                return;
            }
            foreach (object item in list)
            {
                Dictionary<string, object> entry = item as Dictionary<string, object>;
                if (entry == null)
                {
                    continue;
                }
                object value;
                if (!entry.TryGetValue(idKey, out value) || value == null)
                {
                    continue;
                }
                string id = Convert.ToString(value, CultureInfo.InvariantCulture);
                if (!string.IsNullOrEmpty(id) && !ids.Contains(id))
                {
                    ids.Add(id);
                }
            }
        }

        /// <summary>翻译一次。payload 在 OCR 模式下是文本，视觉模式下是 data URL。</summary>
        public Task<string> Translate(string payload, CancellationToken cancel)
        {
            return this.TranslatePipeline(payload, cancel);
        }

        /// <summary>
        /// C# 5 不允许在 catch 里 await，所以用循环重试：
        /// 带“禁止思考”参数被服务端拒绝（400/422）时，退回最朴素的请求体重试一次。
        /// </summary>
        private async Task<string> TranslatePipeline(string payload, CancellationToken cancel)
        {
            bool retried = false;
            while (true)
            {
                try
                {
                    return await this.TranslateOnce(payload, cancel).ConfigureAwait(false);
                }
                catch (HttpRequestException ex)
                {
                    if (retried || !this.noThink || !this.noThinkExtras || !LooksLikeBadRequest(ex))
                    {
                        throw;
                    }
                    retried = true;
                    this.noThinkExtras = false;
                }
            }
        }

        private static bool LooksLikeBadRequest(HttpRequestException ex)
        {
            if (ex == null || ex.Message == null)
            {
                return false;
            }
            string m = ex.Message;
            return m.IndexOf("(400)", StringComparison.Ordinal) >= 0
                || m.IndexOf("(422)", StringComparison.Ordinal) >= 0
                || m.IndexOf("服务返回 400", StringComparison.Ordinal) >= 0
                || m.IndexOf("服务返回 422", StringComparison.Ordinal) >= 0;
        }

        private async Task<string> TranslateOnce(string payload, CancellationToken cancel)
        {
            string body = this.BuildBody(payload);
            using (HttpRequestMessage req = NewRequest(HttpMethod.Post, Endpoint, body))
            using (HttpResponseMessage resp = await this.client.SendAsync(req, cancel).ConfigureAwait(false))
            {
                string text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    throw new HttpRequestException(FriendlyStatus(resp.StatusCode, text));
                }
                string content;
                try
                {
                    content = ExtractContent(text);
                }
                catch (Exception ex)
                {
                    LastParseError = ex.GetType().Name + ": " + ex.Message;
                    content = "";
                }
                LastRawResponse = text;
                LastRequestBody = body;
                return Cleanup(content);
            }
        }

        private string BuildBody(string payload)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = 64 * 1024 * 1024;

            Dictionary<string, object> root = new Dictionary<string, object>();
            root["model"] = this.model;
            root["stream"] = false;
            root["temperature"] = 0.2;
            if (this.noThink && this.noThinkExtras)
            {
                // 关掉“先思考再回答”：llama.cpp / vLLM / Ollama(0.6+) / 部分云端服务都认其中之一
                root["reasoning_effort"] = "none";
                root["think"] = false;
                Dictionary<string, object> kwargs = new Dictionary<string, object>();
                kwargs["enable_thinking"] = false;
                root["chat_template_kwargs"] = kwargs;
            }

            List<object> messages = new List<object>();

            Dictionary<string, object> system = new Dictionary<string, object>();
            system["role"] = "system";
            system["content"] = this.SystemPrompt();
            messages.Add(system);

            Dictionary<string, object> user = new Dictionary<string, object>();
            user["role"] = "user";
            if (this.textOnly)
            {
                // 纯文字请求用最保守的写法：content 直接是字符串。
                // 分段数组（[{type:text,...}]）部分本地推理服务解析不了，会返回空内容。
                user["content"] = this.noThink ? payload + " /no_think" : payload;
            }
            else
            {
                List<object> parts = new List<object>();
                Dictionary<string, object> imagePart = new Dictionary<string, object>();
                imagePart["type"] = "image_url";
                Dictionary<string, object> url = new Dictionary<string, object>();
                url["url"] = payload;
                imagePart["image_url"] = url;
                parts.Add(imagePart);
                Dictionary<string, object> textPart = new Dictionary<string, object>();
                textPart["type"] = "text";
                textPart["text"] = "请把图中字幕翻译成" + this.language + "。" + (this.noThink ? " /no_think" : "");
                parts.Add(textPart);
                user["content"] = parts;
            }
            messages.Add(user);
            root["messages"] = messages;

            return serializer.Serialize(root);
        }

        private string SystemPrompt()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("你是字幕翻译引擎。把用户给出的字幕翻译成");
            sb.Append(this.language);
            sb.Append("。规则：");
            sb.Append("1) 只输出译文本身，不要解释、不要引号、不要重复原文；");
            sb.Append("2) 输入有多行时，译文按语义合并成一句通顺的话，不要逐行硬拆；");
            sb.Append("3) 保留人名、术语与数字；");
            sb.Append("4) 如果内容不是字幕、看不清或是乱码，只输出“");
            sb.Append(NoSubtitle);
            sb.Append("”。");
            return sb.ToString();
        }

        private static string ExtractContent(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return "";
            }
            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = 64 * 1024 * 1024;
                Dictionary<string, object> root = serializer.Deserialize<Dictionary<string, object>>(json);
                object choicesObj;
                if (root == null || !root.TryGetValue("choices", out choicesObj))
                {
                    return "";
                }
                // 注意：JavaScriptSerializer 把 JSON 数组反序列化成 ArrayList（不是 object[]），
                // 这里必须按 IList 处理，否则 choices 永远取不到、译文恒为空。
                System.Collections.IList choices = choicesObj as System.Collections.IList;
                if (choices == null || choices.Count == 0)
                {
                    return "";
                }
                Dictionary<string, object> first = choices[0] as Dictionary<string, object>;
                if (first == null)
                {
                    return "";
                }
                object messageObj;
                if (!first.TryGetValue("message", out messageObj))
                {
                    return "";
                }
                Dictionary<string, object> message = messageObj as Dictionary<string, object>;
                if (message == null)
                {
                    return "";
                }
                object contentObj;
                if (!message.TryGetValue("content", out contentObj) || contentObj == null)
                {
                    return "";
                }
                string content = contentObj as string;
                if (content != null)
                {
                    return content;
                }
                // 有些服务返回分段数组
                System.Collections.IList parts = contentObj as System.Collections.IList;
                if (parts != null)
                {
                    StringBuilder sb = new StringBuilder();
                    foreach (object part in parts)
                    {
                        Dictionary<string, object> d = part as Dictionary<string, object>;
                        if (d != null && d.ContainsKey("text"))
                        {
                            sb.Append(Convert.ToString(d["text"], CultureInfo.InvariantCulture));
                        }
                    }
                    return sb.ToString();
                }
                return Convert.ToString(contentObj, CultureInfo.InvariantCulture);
            }
            catch
            {
                return "";
            }
        }

        private static string Cleanup(string content)
        {
            if (content == null)
            {
                return "";
            }
            string text = StripThinking(content).Trim();
            if (text.StartsWith("```", StringComparison.Ordinal))
            {
                int firstBreak = text.IndexOf('\n');
                if (firstBreak > 0)
                {
                    text = text.Substring(firstBreak + 1);
                }
                int fence = text.LastIndexOf("```", StringComparison.Ordinal);
                if (fence >= 0)
                {
                    text = text.Substring(0, fence);
                }
                text = text.Trim();
            }
            if (text.Length >= 2 && ((text[0] == '"' && text[text.Length - 1] == '"') || (text[0] == '“' && text[text.Length - 1] == '”')))
            {
                text = text.Substring(1, text.Length - 2).Trim();
            }
            if (text.Length == 0 || text.IndexOf(NoSubtitle, StringComparison.Ordinal) >= 0)
            {
                return "";
            }
            return text;
        }

        /// <summary>
        /// 剥掉模型的思考过程：Qwen3 的 &lt;think&gt;…&lt;/think&gt;、以及 &lt;|end▁of▁thinking|&gt; 之后才是正式回答。
        /// 只留下最终译文，避免思考内容被当成字幕显示出来。
        /// </summary>
        private static string StripThinking(string content)
        {
            if (content == null || content.Length == 0)
            {
                return "";
            }
            string text = content;
            string[] endMarkers = new string[] { "<|end▁of▁thinking|>", "<|end_of_thinking|>", "&lt;|end▁of▁thinking|&gt;" };
            for (int i = 0; i < endMarkers.Length; i++)
            {
                int at = text.LastIndexOf(endMarkers[i], StringComparison.Ordinal);
                if (at >= 0)
                {
                    text = text.Substring(at + endMarkers[i].Length);
                    break;
                }
            }
            string closeTag = "</" + "think" + ">";
            int close = text.LastIndexOf(closeTag, StringComparison.Ordinal);
            if (close >= 0)
            {
                text = text.Substring(close + closeTag.Length);
            }
            string openTag = "<" + "think" + ">";
            int open = text.IndexOf(openTag, StringComparison.Ordinal);
            if (open >= 0)
            {
                // 没有闭合标签 = 输出被截断，思考内容不能当译文用，直接丢掉。
                text = text.Substring(0, open);
            }
            text = text.Replace(openTag, "").Replace(closeTag, "");
            return text;
        }

        private static string FriendlyStatus(HttpStatusCode status, string body)
        {
            string snippet = body == null ? "" : body.Replace("\r", " ").Replace("\n", " ").Trim();
            if (snippet.Length > 300)
            {
                snippet = snippet.Substring(0, 300) + "…";
            }
            int code = (int)status;
            if (code == 401 || code == 403)
            {
                return "鉴权失败（" + code + "），请检查 API 密钥";
            }
            if (code == 404)
            {
                return "接口不存在（404），请检查 API 地址是否以 /v1 结尾";
            }
            if (code == 429)
            {
                return "请求过于频繁（429），请稍后再试";
            }
            return "服务返回 " + code + ": " + snippet;
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }
            this.disposed = true;
            this.client.Dispose();
        }
    }
}
