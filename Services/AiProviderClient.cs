using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace YKCoatings.Services
{
    /// <summary>استدعاء أداة طلبه النموذج.</summary>
    public sealed class AiToolCall
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string ArgumentsJson { get; set; } = "{}";
    }

    public sealed class AiCompletionResult
    {
        public string? Content { get; set; }
        /// <summary>وصل محتوى تفكير (reasoning) دون إجابة ظاهرة — نماذج التفكير قد تستهلك الحد كله في التفكير.</summary>
        public bool HasReasoningContent { get; set; }
        /// <summary>سبب إنهاء الرد كما أرسله المزود (stop/length/tool_calls...).</summary>
        public string? FinishReason { get; set; }
        public List<AiToolCall> ToolCalls { get; } = new();
        /// <summary>رسالة المساعد الخام لإعادتها في الجولة التالية عند وجود استدعاءات أدوات.</summary>
        public JsonObject? RawAssistantMessage { get; set; }
    }

    /// <summary>خطأ مزود يستحق التحويل للمزود الاحتياطي (حد استخدام/خادم/مهلة/شبكة).</summary>
    public sealed class AiProviderUnavailableException : Exception
    {
        public AiProviderUnavailableException(string message) : base(message) { }
    }

    /// <summary>رفض صريح من المزود (مفتاح/نموذج) برسالة عربية تشخص السبب المرجح.</summary>
    public sealed class AiProviderRequestException : Exception
    {
        public int StatusCode { get; }
        public AiProviderRequestException(int statusCode, string message) : base(message)
            => StatusCode = statusCode;
    }

    /// <summary>
    /// عميل موحد لواجهة Chat Completions المتوافقة مع OpenAI لدى Cloudflare Workers AI وMistral وOpenAI.
    /// المفاتيح تمرر خادميًا فقط ولا تُسجل في أي سجل.
    /// </summary>
    public sealed class AiProviderClient
    {
        private readonly IHttpClientFactory _httpClientFactory;

        public AiProviderClient(IHttpClientFactory httpClientFactory)
        {
            _httpClientFactory = httpClientFactory;
        }

        public static string BaseUrlFor(string provider, string cloudflareAccountId) =>
            string.Equals(provider, "Cloudflare", StringComparison.OrdinalIgnoreCase)
                ? $"https://api.cloudflare.com/client/v4/accounts/{Uri.EscapeDataString(cloudflareAccountId.Trim())}/ai/v1"
                : string.Equals(provider, "OpenAI", StringComparison.OrdinalIgnoreCase)
                    ? "https://api.openai.com/v1"
                    : "https://api.mistral.ai/v1";

        public async Task<AiCompletionResult> CompleteAsync(
            string provider, string apiKey, string cloudflareAccountId, string model,
            JsonArray messages, JsonArray? tools, CancellationToken cancellationToken,
            int maxTokens = 4096)
        {
            var payload = new JsonObject
            {
                ["model"] = model,
                ["messages"] = messages.DeepClone(),
                ["temperature"] = 0.2,
                // صريح دائمًا: بعض نماذج Cloudflare تقف عند 256 رمزًا إن غاب.
                ["max_tokens"] = maxTokens
            };
            if (tools is { Count: > 0 })
            {
                payload["tools"] = tools.DeepClone();
                payload["tool_choice"] = "auto";
            }

            using var request = new HttpRequestMessage(
                HttpMethod.Post, BaseUrlFor(provider, cloudflareAccountId) + "/chat/completions");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
            request.Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");

            var client = _httpClientFactory.CreateClient("AiAssistant");
            HttpResponseMessage response;
            try
            {
                response = await client.SendAsync(request, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                throw new AiProviderUnavailableException($"تعذر الاتصال بمزود {provider}.");
            }

            using (response)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                if (!response.IsSuccessStatusCode)
                    throw DescribeError(provider, model, response.StatusCode, body, apiKey);

                return ParseCompletion(body, provider);
            }
        }

        /// <summary>
        /// قائمة النماذج المتاحة للحساب لدى المزود، بالمفتاح المحفوظ خادميًا.
        /// Mistral: GET /v1/models. أما Cloudflare فلا يوجد لديه هذا المسار في
        /// الواجهة المتوافقة (405)؛ كتالوجه الحقيقي /ai/models/search.
        /// </summary>
        public async Task<List<string>> ListModelsAsync(
            string provider, string apiKey, string cloudflareAccountId,
            CancellationToken cancellationToken)
        {
            var isCloudflare = string.Equals(provider, "Cloudflare", StringComparison.OrdinalIgnoreCase);
            var url = isCloudflare
                ? $"https://api.cloudflare.com/client/v4/accounts/{Uri.EscapeDataString(cloudflareAccountId.Trim())}/ai/models/search?task=Text%20Generation&per_page=100"
                : BaseUrlFor(provider, cloudflareAccountId) + "/models";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());

            var client = _httpClientFactory.CreateClient("AiAssistant");
            HttpResponseMessage response;
            try
            {
                response = await client.SendAsync(request, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                throw new AiProviderUnavailableException($"تعذر الاتصال بمزود {provider} لجلب قائمة النماذج.");
            }

            using (response)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                if (!response.IsSuccessStatusCode)
                    throw DescribeError(provider, null, response.StatusCode, body, apiKey);

                JsonObject? root;
                try { root = JsonNode.Parse(body) as JsonObject; }
                catch { root = null; }

                var models = new List<string>();
                if (isCloudflare)
                {
                    // الشكل: { result: [ { name: "@cf/...", task: { name: "Text Generation" }, ... } ] }
                    if (root?["result"] is JsonArray result)
                    {
                        foreach (var node in result)
                        {
                            if (node is not JsonObject item || IsDeprecated(item)) continue;
                            var taskName = (item["task"] as JsonObject)?["name"]?.GetValue<string>();
                            if (!string.IsNullOrWhiteSpace(taskName)
                                && !string.Equals(taskName.Trim(), "Text Generation", StringComparison.OrdinalIgnoreCase))
                                continue;
                            var name = item["name"]?.GetValue<string>()?.Trim();
                            if (!string.IsNullOrWhiteSpace(name) && !models.Contains(name))
                                models.Add(name);
                        }
                    }
                }
                else if (root?["data"] is JsonArray data)
                {
                    var isOpenAi = string.Equals(provider, "OpenAI", StringComparison.OrdinalIgnoreCase);
                    foreach (var node in data)
                    {
                        var id = (node as JsonObject)?["id"]?.GetValue<string>()?.Trim();
                        if (string.IsNullOrWhiteSpace(id) || models.Contains(id)) continue;
                        // قائمة OpenAI تحمل كل الأنواع؛ نبقي نماذج المحادثة gpt فقط.
                        if (isOpenAi && !IsOpenAiChatModel(id)) continue;
                        models.Add(id);
                    }
                }
                if (models.Count == 0)
                    throw new AiProviderUnavailableException(
                        $"لم يُعد مزود {provider} قائمة نماذج مفهومة.");
                models.Sort(StringComparer.OrdinalIgnoreCase);
                return models;
            }
        }

        private static bool IsOpenAiChatModel(string id)
        {
            if (!id.StartsWith("gpt-", StringComparison.OrdinalIgnoreCase)) return false;
            string[] excluded = { "audio", "realtime", "transcribe", "tts", "image", "search" };
            return !excluded.Any(part => id.Contains(part, StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsDeprecated(JsonObject item)
        {
            static bool Truthy(JsonNode? node) => node switch
            {
                JsonValue v when v.TryGetValue<bool>(out var b) => b,
                JsonValue v when v.TryGetValue<string>(out var text) =>
                    string.Equals(text.Trim(), "true", StringComparison.OrdinalIgnoreCase),
                _ => false
            };
            if (Truthy(item["deprecated"])) return true;
            if (item["properties"] is JsonArray properties)
            {
                foreach (var node in properties)
                {
                    if (node is not JsonObject property) continue;
                    var id = property["property_id"]?.GetValue<string>()
                             ?? property["name"]?.GetValue<string>();
                    if (string.Equals(id?.Trim(), "deprecated", StringComparison.OrdinalIgnoreCase)
                        && Truthy(property["value"]))
                        return true;
                }
            }
            return false;
        }

        private static Exception DescribeError(
            string provider, string? model, HttpStatusCode status, string body, string apiKey)
        {
            var code = (int)status;
            var detail = ProviderDetail(body, apiKey);
            var suffix = detail is null ? string.Empty : $" (تفاصيل المزود: {detail})";
            var isCloudflare = string.Equals(provider, "Cloudflare", StringComparison.OrdinalIgnoreCase);
            if (status == HttpStatusCode.TooManyRequests)
                return new AiProviderUnavailableException(
                    $"بلغ مزود {provider} حد الاستخدام (429)؛ انتظر ثم أعد المحاولة.{suffix}");
            if (code >= 500 || status == HttpStatusCode.RequestTimeout)
                return new AiProviderUnavailableException(
                    $"مزود {provider} غير متاح حاليًا ({code})؛ أعد المحاولة لاحقًا.{suffix}");
            if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                var hint = isCloudflare
                    ? "تأكد من المفتاح ومعرف الحساب، وأن للمفتاح صلاحية Workers AI بدرجتي Read وEdit على هذا الحساب؛ صلاحية القراءة وحدها لا تكفي للتشغيل."
                    : string.Equals(provider, "OpenAI", StringComparison.OrdinalIgnoreCase)
                        ? "تأكد أن المفتاح منسوخ كاملًا دون مسافات، وأن لحساب OpenAI رصيد API مدفوعًا؛ اشتراك ChatGPT لا يشمله."
                        : "تأكد أن المفتاح منسوخ كاملًا دون مسافات، وأن خطة Mistral المدفوعة مفعلة؛ وإن استمر الرفض أنشئ مفتاحًا جديدًا من قسم API Keys.";
                return new AiProviderRequestException(code,
                    $"رفض مزود {provider} المفتاح أو الصلاحية ({code}). {hint}{suffix}");
            }
            if (code == 410)
                return new AiProviderRequestException(code,
                    $"النموذج «{model}» متقاعد لدى مزود {provider} ولم يعد متاحًا (410)؛ اختر نموذجًا آخر من القائمة ثم احفظ واختبر.{suffix}");
            if (status == HttpStatusCode.NotFound)
                return new AiProviderRequestException(code, model is null
                    ? $"لم يجد مزود {provider} الخدمة المطلوبة (404)؛ تحقق من معرف الحساب إن كان المزود Cloudflare.{suffix}"
                    : $"النموذج «{model}» غير موجود لدى مزود {provider} (404)؛ اختر نموذجًا آخر من القائمة ثم احفظ واختبر.{suffix}");
            if (status == HttpStatusCode.BadRequest)
                return new AiProviderRequestException(code,
                    $"رفض مزود {provider} الطلب (400)؛ غالبًا النموذج المختار غير متاح لحسابك أو لا يدعم الأدوات، فاختر نموذجًا آخر من القائمة ثم احفظ واختبر.{suffix}");
            return new AiProviderRequestException(code,
                $"رفض مزود {provider} الطلب ({code}). تحقق من المفتاح والنموذج المختار في الإعدادات.{suffix}");
        }

        /// <summary>
        /// رمز خطأ المزود ورسالته القصيرة من جسم الرد، لتشخيص السبب دون تخمين.
        /// يدعم شكل Cloudflare ‏(errors[]) وشكل OpenAI ‏(error). لا يمر المفتاح أبدًا.
        /// </summary>
        private static string? ProviderDetail(string body, string apiKey)
        {
            JsonObject? root;
            try { root = JsonNode.Parse(body) as JsonObject; }
            catch { return null; }
            if (root is null) return null;

            string? code = null, message = null;
            if (root["errors"] is JsonArray errors && errors.Count > 0
                && errors[0] is JsonObject first)
            {
                code = NodeText(first["code"]);
                message = NodeText(first["message"]);
            }
            else if (root["error"] is JsonObject error)
            {
                code = NodeText(error["code"]) ?? NodeText(error["type"]);
                message = NodeText(error["message"]);
            }
            else
            {
                message = NodeText(root["message"]);
            }

            static string? NodeText(JsonNode? node) => node switch
            {
                JsonValue v when v.TryGetValue<string>(out var text) => text,
                JsonValue v when v.TryGetValue<long>(out var number) => number.ToString(),
                _ => null
            };

            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                code = code?.Replace(apiKey.Trim(), "***", StringComparison.Ordinal);
                message = message?.Replace(apiKey.Trim(), "***", StringComparison.Ordinal);
            }
            message = string.IsNullOrWhiteSpace(message)
                ? null
                : string.Join(" ", message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (message is { Length: > 180 }) message = message[..180] + "…";
            return (code, message) switch
            {
                (not null, not null) => $"{code} — {message}",
                (not null, null) => code,
                (null, not null) => message,
                _ => null
            };
        }

        private static AiCompletionResult ParseCompletion(string body, string provider)
        {
            JsonObject? root;
            try { root = JsonNode.Parse(body) as JsonObject; }
            catch { root = null; }

            var choice = root?["choices"]?[0] as JsonObject;
            if (choice is null)
                throw new AiProviderUnavailableException($"رد غير مفهوم من مزود {provider}.");
            var message = choice["message"] as JsonObject;

            static string? TextOf(JsonNode? node) =>
                node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

            var result = new AiCompletionResult
            {
                Content = TextOf(message?["content"]),
                // محتوى التفكير لا يُعرض للمستخدم أبدًا؛ وجوده فقط دليل أن النموذج وصل وفكّر.
                HasReasoningContent =
                    !string.IsNullOrWhiteSpace(TextOf(message?["reasoning_content"]))
                    || !string.IsNullOrWhiteSpace(TextOf(message?["reasoning"])),
                FinishReason = TextOf(choice["finish_reason"]),
                RawAssistantMessage = message is null ? null : SanitizeAssistantMessage(message)
            };
            if (message is null) return result;

            if (message["tool_calls"] is JsonArray calls)
            {
                foreach (var node in calls)
                {
                    if (node is not JsonObject call) continue;
                    var fn = call["function"] as JsonObject;
                    var name = fn?["name"]?.GetValue<string>();
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var args = fn?["arguments"];
                    result.ToolCalls.Add(new AiToolCall
                    {
                        Id = call["id"]?.GetValue<string>() ?? Guid.NewGuid().ToString("N"),
                        Name = name,
                        ArgumentsJson = args switch
                        {
                            JsonValue v when v.TryGetValue<string>(out var s) => s,
                            JsonObject o => o.ToJsonString(),
                            _ => "{}"
                        }
                    });
                }
            }
            return result;
        }

        /// <summary>
        /// رسالة المساعد كما تُعاد للمزود في جولة الأدوات التالية: الحقول القياسية
        /// فقط. الحقول الزائدة التي تضيفها بعض النماذج (reasoning وغيره) قد
        /// ترفضها واجهة Cloudflare المتوافقة بـ400 عند إعادة إرسالها.
        /// </summary>
        private static JsonObject SanitizeAssistantMessage(JsonObject message)
        {
            var clean = new JsonObject { ["role"] = "assistant" };
            var content = message["content"] is JsonValue value
                && value.TryGetValue<string>(out var text) ? text : null;
            clean["content"] = content ?? string.Empty;
            if (message["tool_calls"] is JsonArray calls && calls.Count > 0)
            {
                var cleanCalls = new JsonArray();
                foreach (var node in calls)
                {
                    if (node is not JsonObject call) continue;
                    var fn = call["function"] as JsonObject;
                    var name = fn?["name"]?.GetValue<string>();
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var args = fn?["arguments"] switch
                    {
                        JsonValue v when v.TryGetValue<string>(out var argText) => argText,
                        JsonObject o => o.ToJsonString(),
                        _ => "{}"
                    };
                    cleanCalls.Add(new JsonObject
                    {
                        ["id"] = call["id"]?.GetValue<string>() ?? Guid.NewGuid().ToString("N"),
                        ["type"] = "function",
                        ["function"] = new JsonObject
                        {
                            ["name"] = name,
                            ["arguments"] = args
                        }
                    });
                }
                if (cleanCalls.Count > 0) clean["tool_calls"] = cleanCalls;
            }
            return clean;
        }
    }
}
