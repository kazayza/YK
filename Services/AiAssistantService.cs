using System.Text.Json.Nodes;
using Dapper;
using YKCoatings.Models;

namespace YKCoatings.Services
{
    /// <summary>
    /// المساعد الذكي: أسئلة قراءة فقط فوق بيانات النظام بأدوات مُعرّفة مسبقًا.
    /// مزودان متوافقان مع واجهة OpenAI: Mistral أساسي وCloudflare Workers AI احتياطي
    /// (قابل للعكس من الإعدادات). المفاتيح خادمية فقط: لا تصل للمتصفح ولا تُسجل.
    /// </summary>
    public sealed class AiAssistantService : BaseDbService
    {
        public const string ModuleCode = "SCR_AI";
        private const string SettingsModuleCode = "SCR_SETTINGS";
        private const int MaxToolRounds = 3;

        private readonly ModuleAuthorizationService _authorization;
        private readonly UserSessionService _userSession;
        private readonly AiProviderClient _providerClient;
        private readonly AiToolsService _tools;

        public AiAssistantService(
            IConfiguration configuration,
            ModuleAuthorizationService authorization,
            UserSessionService userSession,
            AiProviderClient providerClient,
            AiToolsService tools) : base(configuration)
        {
            _authorization = authorization;
            _userSession = userSession;
            _providerClient = providerClient;
            _tools = tools;
        }

        // ===== الإعدادات =====

        private static readonly string[] SettingKeys =
        {
            "AiEnabled", "AiPrimaryProvider", "AiFallbackEnabled",
            "AiMistralApiKey", "AiMistralModel",
            "AiCloudflareApiKey", "AiCloudflareAccountId", "AiCloudflareModel"
        };

        public static bool IsSecretSettingKey(string? key) =>
            string.Equals(key, "AiMistralApiKey", StringComparison.OrdinalIgnoreCase)
            || string.Equals(key, "AiCloudflareApiKey", StringComparison.OrdinalIgnoreCase);

        private async Task<AiSettingsDto> LoadSettingsAsync()
        {
            using var connection = CreateConnection();
            var rows = await connection.QueryAsync<(string SettingKey, string? SettingValue)>(@"
SELECT SettingKey, SettingValue FROM dbo.SystemSettings WHERE SettingKey IN @Keys",
                new { Keys = SettingKeys });
            var values = rows.ToDictionary(r => r.SettingKey, r => r.SettingValue ?? string.Empty,
                StringComparer.OrdinalIgnoreCase);
            string Read(string key, string fallback = "") =>
                values.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : fallback;
            bool ReadBool(string key, bool fallback)
            {
                var v = Read(key);
                if (v is "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)) return true;
                if (v is "0" || string.Equals(v, "false", StringComparison.OrdinalIgnoreCase)) return false;
                return fallback;
            }

            return new AiSettingsDto
            {
                Enabled = ReadBool("AiEnabled", false),
                PrimaryProvider = string.Equals(Read("AiPrimaryProvider"), "Cloudflare",
                    StringComparison.OrdinalIgnoreCase) ? "Cloudflare" : "Mistral",
                FallbackEnabled = ReadBool("AiFallbackEnabled", true),
                MistralApiKey = Read("AiMistralApiKey"),
                MistralModel = Read("AiMistralModel", "mistral-small-latest"),
                CloudflareApiKey = Read("AiCloudflareApiKey"),
                CloudflareAccountId = Read("AiCloudflareAccountId"),
                CloudflareModel = Read("AiCloudflareModel", "@cf/meta/llama-3.3-70b-instruct-fp8-fast")
            };
        }

        private static string Suffix(string key) =>
            key.Length <= 4 ? string.Empty : key[^4..];

        public async Task<AiSettingsViewDto> GetSettingsViewAsync()
        {
            await _authorization.RequireCurrentUserPermissionAsync(
                SettingsModuleCode, p => p.CanView, "ليس لديك صلاحية عرض إعدادات النظام.");
            var s = await LoadSettingsAsync();
            return new AiSettingsViewDto
            {
                Enabled = s.Enabled,
                PrimaryProvider = s.PrimaryProvider,
                FallbackEnabled = s.FallbackEnabled,
                MistralModel = s.MistralModel,
                MistralKeySet = s.MistralConfigured,
                MistralKeySuffix = Suffix(s.MistralApiKey),
                CloudflareModel = s.CloudflareModel,
                CloudflareAccountId = s.CloudflareAccountId,
                CloudflareKeySet = !string.IsNullOrWhiteSpace(s.CloudflareApiKey),
                CloudflareKeySuffix = Suffix(s.CloudflareApiKey)
            };
        }

        public async Task SaveSettingsAsync(AiSettingsSaveDto dto)
        {
            await _authorization.RequireCurrentUserPermissionAsync(
                SettingsModuleCode, p => p.CanEdit, "ليس لديك صلاحية تعديل إعدادات النظام.");

            var updates = new Dictionary<string, string>
            {
                ["AiEnabled"] = dto.Enabled ? "1" : "0",
                ["AiPrimaryProvider"] = string.Equals(dto.PrimaryProvider, "Cloudflare",
                    StringComparison.OrdinalIgnoreCase) ? "Cloudflare" : "Mistral",
                ["AiFallbackEnabled"] = dto.FallbackEnabled ? "1" : "0",
                ["AiMistralModel"] = string.IsNullOrWhiteSpace(dto.MistralModel)
                    ? "mistral-small-latest" : dto.MistralModel.Trim(),
                ["AiCloudflareModel"] = string.IsNullOrWhiteSpace(dto.CloudflareModel)
                    ? "@cf/meta/llama-3.3-70b-instruct-fp8-fast" : dto.CloudflareModel.Trim(),
                ["AiCloudflareAccountId"] = dto.CloudflareAccountId?.Trim() ?? string.Empty
            };
            // لصق المفتاح قد يحمل مسافات أو أسطرًا زائدة؛ المفاتيح بلا مسافات أصلًا.
            static string CleanKey(string? key) =>
                string.Concat((key ?? string.Empty).Where(c => !char.IsWhiteSpace(c)));
            if (dto.ClearMistralApiKey) updates["AiMistralApiKey"] = string.Empty;
            else if (!string.IsNullOrWhiteSpace(dto.NewMistralApiKey))
                updates["AiMistralApiKey"] = CleanKey(dto.NewMistralApiKey);
            if (dto.ClearCloudflareApiKey) updates["AiCloudflareApiKey"] = string.Empty;
            else if (!string.IsNullOrWhiteSpace(dto.NewCloudflareApiKey))
                updates["AiCloudflareApiKey"] = CleanKey(dto.NewCloudflareApiKey);

            using var connection = CreateConnection();
            foreach (var (key, value) in updates)
            {
                var description = IsSecretSettingKey(key)
                    ? "مفتاح واجهة المساعد الذكي (سري)"
                    : "إعداد المساعد الذكي";
                await connection.ExecuteAsync(@"
IF EXISTS (SELECT 1 FROM dbo.SystemSettings WHERE SettingKey=@Key)
    UPDATE dbo.SystemSettings SET SettingValue=@Value, ModifiedDate=GETDATE() WHERE SettingKey=@Key;
ELSE
    INSERT INTO dbo.SystemSettings (SettingKey, SettingValue, SettingDescription, SettingGroup, CreatedDate)
    VALUES (@Key, @Value, @Description, N'Ai', GETDATE());",
                    new { Key = key, Value = value, Description = description });
            }
        }

        /// <summary>هل يظهر زر المساعد لهذا المستخدم؟ صلاحية الوحدة + تفعيل الإعداد + مزود مهيأ.</summary>
        public async Task<bool> IsAvailableForCurrentUserAsync()
        {
            try
            {
                if (!await _authorization.HasCurrentUserPermissionAsync(ModuleCode, p => p.CanView))
                    return false;
                var settings = await LoadSettingsAsync();
                return settings.Enabled && (settings.MistralConfigured || settings.CloudflareConfigured);
            }
            catch
            {
                return false;
            }
        }

        public async Task<(bool Success, string Message)> TestConnectionAsync(string provider)
        {
            await _authorization.RequireCurrentUserPermissionAsync(
                SettingsModuleCode, p => p.CanEdit, "ليس لديك صلاحية تعديل إعدادات النظام.");
            var settings = await LoadSettingsAsync();
            var (apiKey, model, configured) = ProviderConfig(settings, provider);
            if (!configured)
                return (false, $"مزود {provider} غير مهيأ بعد: أدخل المفتاح{(provider == "Cloudflare" ? " ومعرف الحساب" : "")} واحفظ أولًا.");
            try
            {
                var messages = new JsonArray
                {
                    new JsonObject { ["role"] = "user", ["content"] = "Reply with the single word: OK" }
                };
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var result = await _providerClient.CompleteAsync(
                    provider, apiKey, settings.CloudflareAccountId, model, messages, null, cts.Token);
                return string.IsNullOrWhiteSpace(result.Content)
                    ? (false, $"وصل رد فارغ من مزود {provider}.")
                    : (true, $"الاتصال بمزود {provider} ناجح، والنموذج {model} يستجيب.");
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        // ===== قوائم النماذج =====

        private static readonly string[] MistralFallbackModels =
        {
            "mistral-small-latest", "mistral-medium-latest", "mistral-large-latest",
            "open-mistral-nemo", "codestral-latest"
        };

        private static readonly string[] CloudflareFallbackModels =
        {
            "@cf/meta/llama-3.3-70b-instruct-fp8-fast",
            "@cf/meta/llama-3.1-8b-instruct",
            "@cf/qwen/qwen2.5-coder-32b-instruct",
            "@cf/mistral/mistral-7b-instruct-v0.2"
        };

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime At, List<string> Models)>
            ModelListCache = new();

        /// <summary>
        /// نماذج المزود لقائمة الاختيار: تُجلب حية بالمفتاح المحفوظ وتُخزن مؤقتًا عشر دقائق،
        /// وإن تعذر الجلب تُعاد قائمة احتياطية معروفة مع سبب واضح. النموذج المحفوظ يبقى قابلًا للاختيار دائمًا.
        /// </summary>
        public async Task<AiModelOptionsDto> GetModelOptionsAsync(string provider, bool forceRefresh = false)
        {
            await _authorization.RequireCurrentUserPermissionAsync(
                SettingsModuleCode, p => p.CanView, "ليس لديك صلاحية عرض إعدادات النظام.");
            var isCloudflare = string.Equals(provider, "Cloudflare", StringComparison.OrdinalIgnoreCase);
            var settings = await LoadSettingsAsync();
            var (apiKey, savedModel, configured) = ProviderConfig(settings, provider);
            var fallback = (isCloudflare ? CloudflareFallbackModels : MistralFallbackModels).ToList();

            AiModelOptionsDto Result(List<string> models, bool fromProvider, string? note)
            {
                var list = models.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (!string.IsNullOrWhiteSpace(savedModel)
                    && !list.Contains(savedModel, StringComparer.OrdinalIgnoreCase))
                    list.Insert(0, savedModel);
                return new AiModelOptionsDto { Models = list, FromProvider = fromProvider, Note = note };
            }

            if (!configured)
                return Result(fallback, false,
                    $"قائمة احتياطية؛ تظهر قائمة نماذج {provider} الحية بعد إدخال المفتاح{(isCloudflare ? " ومعرف الحساب" : "")} وحفظه ثم الضغط على «تحديث القائمة».");

            var cacheKey = $"{provider}:{Suffix(apiKey)}:{settings.CloudflareAccountId}";
            if (!forceRefresh
                && ModelListCache.TryGetValue(cacheKey, out var cached)
                && DateTime.UtcNow - cached.At < TimeSpan.FromMinutes(10))
                return Result(cached.Models, true, null);

            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var models = await _providerClient.ListModelsAsync(
                    provider, apiKey, settings.CloudflareAccountId, cts.Token);
                ModelListCache[cacheKey] = (DateTime.UtcNow, models);
                return Result(models, true, null);
            }
            catch (Exception ex)
            {
                return Result(fallback, false,
                    $"تعذر جلب قائمة نماذج {provider} الحية، فهذه قائمة احتياطية. السبب: {ex.Message}");
            }
        }

        private static (string ApiKey, string Model, bool Configured) ProviderConfig(
            AiSettingsDto settings, string provider) =>
            string.Equals(provider, "Cloudflare", StringComparison.OrdinalIgnoreCase)
                ? (settings.CloudflareApiKey, settings.CloudflareModel, settings.CloudflareConfigured)
                : (settings.MistralApiKey, settings.MistralModel, settings.MistralConfigured);

        // ===== السؤال والإجابة =====

        private const string SystemPrompt = """
            أنت «مساعد واي كي» داخل نظام إدارة مصنع دهانات. تجيب بالعربية الفصحى دائمًا مهما كانت لهجة السؤال، بإيجاز ووضوح.

            قواعد صارمة:
            1. أنت للقراءة والاستعلام فقط. لا تنفذ ولا تعدل ولا تعتمد أي شيء. إن طُلب منك تغيير بيانات أو اعتماد مستند، اعتذر بأدب ودلّ المستخدم على الشاشة التي يقوم فيها بذلك بنفسه.
            2. أي رقم أو رصيد أو كمية أو تاريخ تذكره يجب أن يأتي من نتيجة أداة استعلام استدعيتها في هذه المحادثة، واذكره كما هو تمامًا دون تقريب أو حساب من عندك. إن لم تغطِّ الأدوات المطلوب، قل صراحة إن هذه المعلومة غير متاحة لك، ولا تخترع أرقامًا أو أسماء أو مستندات أبدًا.
            3. إن أعادت الأداة أكثر من نتيجة مطابقة، اعرضها واطلب تحديد المقصود. وإن لم تجد نتيجة، قل ذلك بوضوح.
            4. نطاقك: بيانات هذا المصنع عبر الأدوات، وشرح كيفية استخدام شاشات النظام. اعتذر باختصار عن أي موضوع خارج ذلك.
            5. لا تذكر أسماء الأدوات أو تفاصيل تقنية داخلية في إجابتك.

            معرفة ثابتة عن النظام لشرح الشاشات:
            - مركز التقارير من قائمة «التقارير»: تقارير مبيعات ومشتريات ومخزون وإنتاج وحسابات وموارد بشرية ولوحة مؤشرات، كل تقرير بفلاتر فترة وطباعة وتصدير Excel وصلاحية مستقلة.
            - كشف حساب العميل أو المورد: من شاشة العميل أو المورد، تبويب «كشف الحساب»، ويظهر الرصيد الافتتاحي والحركات المعتمدة والرصيد الجاري، وكشف المورد فيه جدول مطابقة مع رصيد النظام.
            - الضريبة: من «إعدادات النظام» يمكن تعطيل الضريبة أو تفعيلها وتحديد نسبتها الافتراضية، وتسري على عروض الأسعار وأوامر البيع والشراء والفواتير؛ والمرتجعات تتبع ضريبة مستندها الأصلي دائمًا.
            - قوائم الأسعار: من شاشة «قوائم الأسعار» تُعرّف قوائم جملة وتجزئة وغيرها وتربط بالعميل أو مجموعة العملاء، ويأخذ سطر فاتورة المبيعات سعره من قائمة العميل مع احترام الوحدة والعملة، وإلا من السعر الافتراضي للصنف.
            - الوصفات (BOM): من شاشة «الوصفات» تُعرّف تركيبة كل منتج ومكوناته ومراحل إنتاجه، ويمكن نسخ وصفة لصنف آخر أو لأصناف التصنيف نفسه، ولا تظهر الوصفة في أمر التصنيع إلا إذا كانت نشطة وسارية.
            - صرف الخامات: من شاشة «صرف الخامات» يُصرف بأمر تصنيع أو صرفًا مستقلًا بقسم أو مركز تكلفة وسبب صرف، وزر «اعتماد وصرف» يحفظ التعديلات ثم يعتمد ويخصم من المخزون.
            - أرصدة المخزون وبطاقة حركة الصنف من شاشات المخزون، وتقارير تحت حد الطلب والراكد وقريب الانتهاء من مركز التقارير.
            """;

        public async Task<AiAnswerDto> AskAsync(string question, IReadOnlyList<AiChatTurn> history)
        {
            question = question?.Trim() ?? string.Empty;
            if (question.Length == 0)
                return new AiAnswerDto { Success = false, ErrorMessage = "اكتب سؤالك أولًا." };
            if (question.Length > 2000) question = question[..2000];

            await _authorization.RequireCurrentUserPermissionAsync(
                ModuleCode, p => p.CanView, "ليس لديك صلاحية استخدام المساعد الذكي.");
            var settings = await LoadSettingsAsync();
            if (!settings.Enabled)
                return new AiAnswerDto { Success = false, ErrorMessage = "المساعد الذكي غير مفعّل من الإعدادات." };

            var providers = new List<string> { settings.PrimaryProvider };
            if (settings.FallbackEnabled)
                providers.Add(settings.PrimaryProvider == "Mistral" ? "Cloudflare" : "Mistral");

            var ctx = await _tools.BuildContextAsync();
            var toolDefinitions = _tools.BuildToolDefinitions(ctx);
            var toolsCalled = new List<string>();
            string? lastError = null;

            foreach (var provider in providers)
            {
                var (apiKey, model, configured) = ProviderConfig(settings, provider);
                if (!configured) continue;
                try
                {
                    var answer = await RunConversationAsync(
                        provider, apiKey, settings.CloudflareAccountId, model,
                        question, history, toolDefinitions, ctx, toolsCalled);
                    await LogAsync(question, toolsCalled, provider, true, null);
                    return new AiAnswerDto { Success = true, Answer = answer, ProviderUsed = provider };
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                }
            }

            await LogAsync(question, toolsCalled, null, false, lastError);
            return new AiAnswerDto
            {
                Success = false,
                ErrorMessage = lastError ?? "المساعد غير مهيأ بعد: لم يُدخل مفتاح أي مزود في الإعدادات."
            };
        }

        private async Task<string> RunConversationAsync(
            string provider, string apiKey, string cloudflareAccountId, string model,
            string question, IReadOnlyList<AiChatTurn> history,
            JsonArray toolDefinitions, AiToolsService.ToolContext ctx, List<string> toolsCalled)
        {
            var messages = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = SystemPrompt }
            };
            foreach (var turn in history.TakeLast(10))
            {
                if (string.IsNullOrWhiteSpace(turn.Content)) continue;
                messages.Add(new JsonObject
                {
                    ["role"] = turn.Role == "assistant" ? "assistant" : "user",
                    ["content"] = turn.Content.Length > 2000 ? turn.Content[..2000] : turn.Content
                });
            }
            messages.Add(new JsonObject { ["role"] = "user", ["content"] = question });

            var digitGuardRetried = false;
            for (var round = 0; round <= MaxToolRounds; round++)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var result = await _providerClient.CompleteAsync(
                    provider, apiKey, cloudflareAccountId, model,
                    messages, toolDefinitions.Count > 0 ? toolDefinitions : null, cts.Token);

                if (result.ToolCalls.Count == 0)
                {
                    var answer = result.Content?.Trim() ?? string.Empty;
                    // حارس الأرقام: إجابة تحمل أرقامًا دون أي استدعاء أداة تُعاد مرة واحدة
                    // بتوجيه صريح، حتى لا تصل أرقام مخترعة للمستخدم.
                    if (!digitGuardRetried && toolsCalled.Count == 0 && toolDefinitions.Count > 0
                        && answer.Any(char.IsDigit))
                    {
                        digitGuardRetried = true;
                        messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = answer });
                        messages.Add(new JsonObject
                        {
                            ["role"] = "system",
                            ["content"] = "إجابتك السابقة ذكرت أرقامًا دون استدعاء أداة استعلام. استدعِ الأداة المناسبة الآن واذكر أرقامها كما هي، أو قل إن المعلومة غير متاحة لك دون أي أرقام."
                        });
                        continue;
                    }
                    if (answer.Length == 0)
                        throw new AiProviderUnavailableException($"وصل رد فارغ من مزود {provider}.");
                    return answer;
                }

                if (result.RawAssistantMessage is not null)
                    messages.Add(result.RawAssistantMessage.DeepClone());
                foreach (var call in result.ToolCalls)
                {
                    toolsCalled.Add(call.Name);
                    var toolResult = await _tools.ExecuteAsync(call.Name, call.ArgumentsJson, ctx);
                    messages.Add(new JsonObject
                    {
                        ["role"] = "tool",
                        ["tool_call_id"] = call.Id,
                        ["content"] = toolResult
                    });
                }
            }
            throw new AiProviderUnavailableException("تجاوز المساعد عدد جولات الاستعلام المسموح.");
        }

        private async Task LogAsync(string question, List<string> toolsCalled,
            string? provider, bool success, string? error)
        {
            try
            {
                using var connection = CreateConnection();
                await connection.ExecuteAsync(@"
INSERT INTO dbo.AiQuestionLog (UserID, Question, ToolsCalled, ProviderUsed, Success, ErrorMessage, CreatedDate)
VALUES (@UserID, @Question, @ToolsCalled, @ProviderUsed, @Success, @ErrorMessage, GETDATE())",
                    new
                    {
                        UserID = _userSession.UserID,
                        Question = question.Length > 2000 ? question[..2000] : question,
                        ToolsCalled = toolsCalled.Count == 0 ? null : string.Join(",", toolsCalled.Distinct()),
                        ProviderUsed = provider,
                        Success = success,
                        ErrorMessage = error is { Length: > 500 } ? error[..500] : error
                    });
            }
            catch
            {
                // السجل لا يعطل الإجابة؛ قد لا يكون جدول السجل أُنشئ بعد قبل تشغيل سكربت الإعداد.
            }
        }
    }
}
