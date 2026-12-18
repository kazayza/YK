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
    /// عميل موحد لواجهة Chat Completions المتوافقة مع OpenAI لدى Mistral وCloudflare Workers AI.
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
                : "https://api.mistral.ai/v1";

        public async Task<AiCompletionResult> CompleteAsync(
            string provider, string apiKey, string cloudflareAccountId, string model,
            JsonArray messages, JsonArray? tools, CancellationToken cancellationToken)
        {
            var payload = new JsonObject
            {
                ["model"] = model,
                ["messages"] = messages.DeepClone(),
                ["temperature"] = 0.2,
                ["max_tokens"] = 900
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
                    // لا نعرض جسم الرد للمستخدم ولا نسجله؛ قد يحمل تفاصيل لا تخصه.
                    throw DescribeError(provider, model, response.StatusCode);

                return ParseCompletion(body, provider);
            }
        }

        /// <summary>قائمة النماذج المتاحة للحساب لدى المزود، بالمفتاح المحفوظ خادميًا.</summary>
        public async Task<List<string>> ListModelsAsync(
            string provider, string apiKey, string cloudflareAccountId,
            CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get, BaseUrlFor(provider, cloudflareAccountId) + "/models");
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
                    throw DescribeError(provider, null, response.StatusCode);

                JsonObject? root;
                try { root = JsonNode.Parse(body) as JsonObject; }
                catch { root = null; }

                var models = new List<string>();
                if (root?["data"] is JsonArray data)
                {
                    foreach (var node in data)
                    {
                        var id = (node as JsonObject)?["id"]?.GetValue<string>()?.Trim();
                        if (!string.IsNullOrWhiteSpace(id) && !models.Contains(id))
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

        private static Exception DescribeError(string provider, string? model, HttpStatusCode status)
        {
            var code = (int)status;
            if (status == HttpStatusCode.TooManyRequests)
                return new AiProviderUnavailableException(
                    $"بلغ مزود {provider} حد الاستخدام المؤقت (429)؛ انتظر قليلًا ثم أعد المحاولة.");
            if (code >= 500 || status == HttpStatusCode.RequestTimeout)
                return new AiProviderUnavailableException(
                    $"مزود {provider} غير متاح حاليًا ({code})؛ أعد المحاولة لاحقًا.");
            if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                var hint = string.Equals(provider, "Cloudflare", StringComparison.OrdinalIgnoreCase)
                    ? "تأكد من صحة المفتاح ومعرف الحساب، وأن للمفتاح صلاحية Workers AI."
                    : "تأكد أن المفتاح منسوخ كاملًا دون مسافات، وأن الخطة المجانية مفعلة في لوحة تحكم Mistral بعد تأكيد رقم الهاتف؛ وإن استمر الرفض أنشئ مفتاحًا جديدًا من قسم API Keys.";
                return new AiProviderRequestException(code,
                    $"رفض مزود {provider} المفتاح ({code}): المفتاح غير صحيح أو منتهٍ أو لم تُفعَّل الخطة بعد. {hint}");
            }
            if (status == HttpStatusCode.NotFound)
                return new AiProviderRequestException(code, model is null
                    ? $"لم يجد مزود {provider} الخدمة المطلوبة (404)؛ تحقق من معرف الحساب إن كان المزود Cloudflare."
                    : $"النموذج «{model}» غير موجود لدى مزود {provider} (404)؛ اختر نموذجًا آخر من القائمة ثم احفظ واختبر.");
            if (status == HttpStatusCode.BadRequest)
                return new AiProviderRequestException(code,
                    $"رفض مزود {provider} الطلب (400)؛ غالبًا النموذج المختار غير متاح لحسابك أو خطتك، فاختر نموذجًا آخر من القائمة ثم احفظ واختبر.");
            return new AiProviderRequestException(code,
                $"رفض مزود {provider} الطلب ({code}). تحقق من المفتاح والنموذج المختار في الإعدادات.");
        }

        private static AiCompletionResult ParseCompletion(string body, string provider)
        {
            JsonObject? root;
            try { root = JsonNode.Parse(body) as JsonObject; }
            catch { root = null; }

            var message = root?["choices"]?[0]?["message"] as JsonObject;
            if (message is null)
                throw new AiProviderUnavailableException($"رد غير مفهوم من مزود {provider}.");

            var result = new AiCompletionResult
            {
                Content = message["content"]?.GetValue<string>(),
                RawAssistantMessage = (JsonObject)message.DeepClone()
            };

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
    }
}
