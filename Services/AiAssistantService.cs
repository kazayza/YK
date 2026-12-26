using System.Text.Json.Nodes;
using Dapper;
using YKCoatings.Models;

namespace YKCoatings.Services
{
    /// <summary>
    /// المساعد الذكي: أسئلة قراءة فقط فوق بيانات النظام بأدوات مُعرّفة مسبقًا.
    /// ثلاثة مزودين متوافقين مع واجهة OpenAI: Cloudflare Workers AI أساسي، وMistral وOpenAI احتياطيان
    /// (قابل للعكس من الإعدادات). المفاتيح خادمية فقط: لا تصل للمتصفح ولا تُسجل.
    /// </summary>
    public sealed class AiAssistantService : BaseDbService
    {
        public const string ModuleCode = "SCR_AI";
        public const string LogModuleCode = "SCR_AI_LOG";
        private const string SettingsModuleCode = "SCR_SETTINGS";
        private const int MaxToolRounds = 3;
        private const string DefaultCloudflareModel = "@cf/qwen/qwen3.8-27b";

        /// <summary>نماذج Cloudflare متقاعدة أعادتها القائمة الاحتياطية القديمة (410 عند الاستدعاء).</summary>
        private static readonly string[] RetiredCloudflareModels =
        {
            "@cf/meta/llama-3.1-8b-instruct",
            "@cf/mistral/mistral-7b-instruct-v0.2"
        };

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
            "AiCloudflareApiKey", "AiCloudflareAccountId", "AiCloudflareModel",
            "AiOpenAiApiKey", "AiOpenAiModel"
        };

        public static bool IsSecretSettingKey(string? key) =>
            string.Equals(key, "AiMistralApiKey", StringComparison.OrdinalIgnoreCase)
            || string.Equals(key, "AiCloudflareApiKey", StringComparison.OrdinalIgnoreCase)
            || string.Equals(key, "AiCloudflareAccountId", StringComparison.OrdinalIgnoreCase)
            || string.Equals(key, "AiOpenAiApiKey", StringComparison.OrdinalIgnoreCase);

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
                PrimaryProvider = NormalizeProvider(Read("AiPrimaryProvider")),
                FallbackEnabled = ReadBool("AiFallbackEnabled", false),
                MistralApiKey = Read("AiMistralApiKey"),
                MistralModel = Read("AiMistralModel", "mistral-small-latest"),
                CloudflareApiKey = Read("AiCloudflareApiKey"),
                CloudflareAccountId = Read("AiCloudflareAccountId"),
                CloudflareModel = Read("AiCloudflareModel", DefaultCloudflareModel),
                OpenAiApiKey = Read("AiOpenAiApiKey"),
                OpenAiModel = Read("AiOpenAiModel", "gpt-4o-mini")
            };
        }

        /// <summary>المزود الأساسي: Cloudflare افتراضيًا، أو Mistral، أو OpenAI.</summary>
        private static string NormalizeProvider(string? provider) =>
            string.Equals(provider?.Trim(), "Mistral", StringComparison.OrdinalIgnoreCase) ? "Mistral"
            : string.Equals(provider?.Trim(), "OpenAI", StringComparison.OrdinalIgnoreCase) ? "OpenAI"
            : "Cloudflare";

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
                CloudflareAccountIdSet = !string.IsNullOrWhiteSpace(s.CloudflareAccountId),
                CloudflareAccountIdSuffix = Suffix(s.CloudflareAccountId),
                CloudflareKeySet = !string.IsNullOrWhiteSpace(s.CloudflareApiKey),
                CloudflareKeySuffix = Suffix(s.CloudflareApiKey),
                OpenAiModel = s.OpenAiModel,
                OpenAiKeySet = s.OpenAiConfigured,
                OpenAiKeySuffix = Suffix(s.OpenAiApiKey)
            };
        }

        public async Task SaveSettingsAsync(AiSettingsSaveDto dto)
        {
            await _authorization.RequireCurrentUserPermissionAsync(
                SettingsModuleCode, p => p.CanEdit, "ليس لديك صلاحية تعديل إعدادات النظام.");

            var updates = new Dictionary<string, string>
            {
                ["AiEnabled"] = dto.Enabled ? "1" : "0",
                ["AiPrimaryProvider"] = NormalizeProvider(dto.PrimaryProvider),
                ["AiFallbackEnabled"] = dto.FallbackEnabled ? "1" : "0",
                ["AiMistralModel"] = string.IsNullOrWhiteSpace(dto.MistralModel)
                    ? "mistral-small-latest" : dto.MistralModel.Trim(),
                ["AiCloudflareModel"] = string.IsNullOrWhiteSpace(dto.CloudflareModel)
                    ? DefaultCloudflareModel : dto.CloudflareModel.Trim(),
                ["AiOpenAiModel"] = string.IsNullOrWhiteSpace(dto.OpenAiModel)
                    ? "gpt-4o-mini" : dto.OpenAiModel.Trim()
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
            // معرف الحساب يعامل معاملة المفتاح: فارغ يعني الإبقاء على المحفوظ.
            if (dto.ClearCloudflareAccountId) updates["AiCloudflareAccountId"] = string.Empty;
            else if (!string.IsNullOrWhiteSpace(dto.NewCloudflareAccountId))
                updates["AiCloudflareAccountId"] = CleanKey(dto.NewCloudflareAccountId);
            if (dto.ClearOpenAiApiKey) updates["AiOpenAiApiKey"] = string.Empty;
            else if (!string.IsNullOrWhiteSpace(dto.NewOpenAiApiKey))
                updates["AiOpenAiApiKey"] = CleanKey(dto.NewOpenAiApiKey);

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
                return settings.Enabled && (settings.CloudflareConfigured || settings.MistralConfigured || settings.OpenAiConfigured);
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
                // اختبار بسيط بلا أدوات. الحد ليس صغيرًا: نماذج التفكير قد تستهلك
                // حدًا ضئيلًا في التفكير وتعيد محتوى فارغًا رغم نجاح الاتصال.
                var result = await _providerClient.CompleteAsync(
                    provider, apiKey, settings.CloudflareAccountId, model, messages, null, cts.Token,
                    maxTokens: 1024);
                // رد HTTP ناجح بخيار واحد يكفي لإثبات الاتصال، ولو كان المحتوى
                // فارغًا لأن النموذج فكّر وانقطع عند الحد.
                var reachable = !string.IsNullOrWhiteSpace(result.Content)
                    || result.HasReasoningContent
                    || !string.IsNullOrWhiteSpace(result.FinishReason);
                return reachable
                    ? (true, $"الاتصال ناجح: مزود {provider} والنموذج {model} يستجيب.")
                    : (false, $"وصل رد فارغ من مزود {provider}.");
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

        // نماذج نصية مجانية مجرّبة لدى Cloudflare (ديسمبر 2026)؛
        // المتقاعدة منها أزيلت حتى لا تختار فترفض بـ410.
        private static readonly string[] CloudflareFallbackModels =
        {
            "@cf/qwen/qwen3.8-27b",
            "@cf/openai/gpt-oss-120b",
            "@cf/openai/gpt-oss-20b",
            "@cf/meta/llama-4-scout-17b-16e-instruct",
            "@cf/meta/llama-3.3-70b-instruct-fp8-fast",
            "@cf/mistralai/mistral-small-3.1-24b-instruct",
            "@cf/google/gemma-4-26b-a4b-it",
            "@cf/qwen/qwen2.5-coder-32b-instruct"
        };

        private static readonly string[] OpenAiFallbackModels =
        {
            "gpt-4o-mini", "gpt-4.1-mini", "gpt-5-mini"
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
            var fallback = (isCloudflare ? CloudflareFallbackModels
                : string.Equals(provider, "OpenAI", StringComparison.OrdinalIgnoreCase)
                    ? OpenAiFallbackModels : MistralFallbackModels).ToList();

            AiModelOptionsDto Result(List<string> models, bool fromProvider, string? note)
            {
                var list = models.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (!string.IsNullOrWhiteSpace(savedModel)
                    && !list.Contains(savedModel, StringComparer.OrdinalIgnoreCase))
                    list.Insert(0, savedModel);
                if (isCloudflare && RetiredCloudflareModels.Contains(
                        savedModel, StringComparer.OrdinalIgnoreCase))
                {
                    var warning = $"النموذج المحفوظ «{savedModel}» متقاعد لدى Cloudflare؛ اختر نموذجًا آخر من القائمة ثم احفظ.";
                    note = string.IsNullOrWhiteSpace(note) ? warning : $"{warning} {note}";
                }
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
            NormalizeProvider(provider) switch
            {
                "Cloudflare" => (settings.CloudflareApiKey, settings.CloudflareModel, settings.CloudflareConfigured),
                "OpenAI" => (settings.OpenAiApiKey, settings.OpenAiModel, settings.OpenAiConfigured),
                _ => (settings.MistralApiKey, settings.MistralModel, settings.MistralConfigured)
            };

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
            عند سؤال «كيف/ازاى أعمل كذا» اشرح بخطوات مرقمة قصيرة من هذه المعرفة، واعرض فتح الشاشة المعنية بزر (استدعِ open_screen) متى كان ذلك مفيدًا. وعند طلب «افتح شاشة كذا» استدعِ open_screen مباشرة وأخبر المستخدم أن الزر أسفل الإجابة.
            - الأصناف والمنتجات (شاشة الأصناف): إضافة منتج تام أو خامة بتصنيفه ووحدته؛ في بطاقة المنتج تبويب الأسعار والتكاليف فيه «سعر البيع الافتراضي» وهو ما يُستخدم عند غياب سعر للمنتج في قائمة أسعار العميل، وليس سعر جملة ولا تجزئة بذاته. الخطوات: الأصناف ← إضافة ← الاسم والتصنيف والوحدة ← سعر البيع الافتراضي ← حفظ.
            - قوائم الأسعار: قوائم جملة ونصف جملة وتجزئة وغيرها، تربط بالعميل أو مجموعة العملاء. ملء الأسعار: قوائم الأسعار ← زر «أسعار المنتجات» على بطاقة القائمة ← شبكة بكل المنتجات التامة تكتب فيها سعر كل منتج ← حفظ الأسعار، وتكرر لكل قائمة. سطر فاتورة المبيعات يأخذ سعره من قائمة العميل ثم مجموعته ثم القائمة الافتراضية مع احترام الوحدة والعملة، وإلا من سعر البيع الافتراضي للمنتج، ولا يقل عن أقل سعر بيع.
            - العملاء والموردون: بطاقة لكل طرف فيها بياناته وحد ائتمانه وتبويب «كشف الحساب» للاطلاع السريع.
            - كشف حساب عميل ومورد في التقارير: شاشتان احترافيتان من مركز التقارير، اختيار الطرف بالبحث بالاسم أو الكود أو الهاتف وفترة باختصارات، بطاقات رصيد أول المدة والمدين والدائن والختامي والمتأخر، أعمار الذمة، حركات برصيد جارٍ وروابط للمستندات، تسوية مع رصيد النظام، طباعة وExcel. صلاحية مستقلة لكل شاشة.
            - مركز التقارير: تقارير مبيعات ومشتريات ومخزون وإنتاج وحسابات وموارد بشرية، كل تقرير بفلاتر فترة وبطاقات إجماليات وطباعة وExcel وصلاحية مستقلة؛ لا تظهر إلا التقارير الممنوحة.
            - لوحة القيادة التنفيذية: مؤشرات ورسوم حية بفترة ومقارنة بالفترة السابقة؛ هدف المبيعات الشهري يحدد من الإعدادات، وكل رقم محجوب بصلاحية تقريره.
            - الوصفات (مكونات الصنف): تركيبة كل منتج ومكوناته بنسب وكميات وملاحظات مراحل، ويجوز تكرار المادة نفسها أكثر من مرة، والتكلفة على آخر سعر شراء ثم المتوسط ثم المعيارية. نسخ الوصفة لصنف أو لأصناف التصنيف نفسه ينشئ مسودات. لا تظهر الوصفة في أمر الإنتاج إلا نشطة وسارية: التفعيل من شاشة الوصفات بزر «تفعيل» بجانب الوصفة المسودة.
            - أوامر الإنتاج: أمر جديد يختار وصفة نشطة سارية فتظهر مكوناته المطلوبة؛ إن ظهرت الوصفات مسودة معطلة ففعّلها أولًا من شاشة الوصفات.
            - صرف الخامات: بأمر إنتاج أو صرفًا مستقلًا بلا أمر: اختر الوضع المستقل والقسم أو مركز التكلفة وسبب الصرف ثم الأصناف والكميات، وزر «اعتماد وصرف» يحفظ ويعتمد ويخصم من المخزون ويقيد المصروف؛ اعتماد الصرف المستقل يتطلب تحديد حساب مصروف استهلاك الخامات في الإعدادات.
            - فواتير المبيعات والمشتريات ومرتجعاتها: مستندات معتمدة فقط تدخل الأرصدة والتقارير؛ المسودة لا تؤثر حتى تعتمد.
            - الضريبة: من إعدادات النظام تعطيلها أو تفعيلها ونسبتها الافتراضية، وتسري على عروض الأسعار وأوامر البيع والشراء والفواتير؛ الأسعار شاملة عند تعطيلها، والمرتجعات تتبع ضريبة مستندها الأصلي دائمًا.
            - المخزون: أرصدة المخزون وبطاقة حركة الصنف من شاشات المخزون، وتحت حد الطلب والراكد وقريب الانتهاء من مركز التقارير؛ الحد المعتمد لإعادة الطلب هو الأكبر من حد إعادة الطلب والحد الأدنى والكمية هي المتاحة بعد المحجوز.
            - إعدادات المساعد الذكي: آخر تبويب في الإعدادات، تفعيل ومزود أساسي واحتياطي ومفاتيح ونماذج من قائمة واختبار اتصال؛ زر المساعد لا يظهر إلا لمن منح صلاحية «المساعد الذكي». سجل أسئلة المساعد شاشة للإدارة فيها من سأل وماذا سأل وبماذا أُجيب.
            - التسليمات المتبقية والصرف على مراحل: إن كان مخزون الصنف أقل من كمية أمر البيع، تُفوتر الكمية المتاحة فقط ويبقى الباقي حقًا للعميل على الأمر بحالة «تم التسليم جزئيًا»، ولا رصيد سالب. شاشة «تسليمات متبقية» في مركز التقارير تعرض كل سطر متبقٍ والمتاح الآن وحالته (جاهز للتسليم/متاح جزئيًا/بانتظار مخزون) وزر «إنشاء فاتورة الباقي» ينشئ فاتورة بالأقل من المتبقي والمتاح. تنبيهها يظهر أيضًا في لوحة القيادة التنفيذية.
            - أحدث المستندات في النظام عمومًا متاحة لك عبر أدواتك، فلا تطلب اسم عميل أو مورد عند السؤال عنها؛ الاسم يلزم فقط لمستندات طرف بعينه أو كشف حسابه.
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
            {
                // الاحتياطي: بقية المزودين المهيئين بترتيب ثابت.
                foreach (var candidate in new[] { "Cloudflare", "Mistral", "OpenAI" })
                {
                    if (candidate != settings.PrimaryProvider
                        && ProviderConfig(settings, candidate).Configured)
                        providers.Add(candidate);
                }
            }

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
                    await LogAsync(question, answer, toolsCalled, provider, model, true, null);
                    return new AiAnswerDto
                    {
                        Success = true, Answer = answer, ProviderUsed = provider,
                        Actions = ctx.Actions.ToList()
                    };
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                }
            }

            await LogAsync(question, null, toolsCalled, null, null, false, lastError);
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
            var emptyReplyRetried = false;
            var maxTokens = 4096;
            for (var round = 0; round <= MaxToolRounds; round++)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var result = await _providerClient.CompleteAsync(
                    provider, apiKey, cloudflareAccountId, model,
                    messages, toolDefinitions.Count > 0 ? toolDefinitions : null, cts.Token,
                    maxTokens: maxTokens);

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
                    {
                        // نموذج تفكير استهلك الحد في التفكير وانقطع قبل الإجابة:
                        // إعادة واحدة بحد أعلى. نص التفكير نفسه لا يُعرض أبدًا كإجابة.
                        if (!emptyReplyRetried
                            && (result.HasReasoningContent
                                || string.Equals(result.FinishReason, "length", StringComparison.OrdinalIgnoreCase)))
                        {
                            emptyReplyRetried = true;
                            maxTokens = 8192;
                            round--;
                            continue;
                        }
                        throw new AiProviderUnavailableException($"وصل رد فارغ من مزود {provider}.");
                    }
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

        private async Task LogAsync(string question, string? answer, List<string> toolsCalled,
            string? provider, string? model, bool success, string? error)
        {
            var parameters = new
            {
                UserID = _userSession.UserID,
                Question = question.Length > 2000 ? question[..2000] : question,
                // الإجابة كاملة عند النجاح، ونص الخطأ عند الفشل حتى تراه الإدارة في السجل.
                AnswerText = success ? answer : error,
                ToolsCalled = toolsCalled.Count == 0 ? null : string.Join(",", toolsCalled.Distinct()),
                ProviderUsed = provider,
                ModelUsed = model,
                Success = success,
                ErrorMessage = error is { Length: > 500 } ? error[..500] : error
            };
            try
            {
                using var connection = CreateConnection();
                await connection.ExecuteAsync(@"
INSERT INTO dbo.AiQuestionLog (UserID, Question, AnswerText, ToolsCalled, ProviderUsed, ModelUsed, Success, ErrorMessage, CreatedDate)
VALUES (@UserID, @Question, @AnswerText, @ToolsCalled, @ProviderUsed, @ModelUsed, @Success, @ErrorMessage, GETDATE())",
                    parameters);
            }
            catch
            {
                // قبل تشغيل سكربت الإعداد المحدث قد لا يوجد عمودا الإجابة والنموذج؛
                // يُحفظ السجل بالصيغة القديمة حتى لا يضيع، ولا يعطل السجل الإجابة أبدًا.
                try
                {
                    using var connection = CreateConnection();
                    await connection.ExecuteAsync(@"
INSERT INTO dbo.AiQuestionLog (UserID, Question, ToolsCalled, ProviderUsed, Success, ErrorMessage, CreatedDate)
VALUES (@UserID, @Question, @ToolsCalled, @ProviderUsed, @Success, @ErrorMessage, GETDATE())",
                        parameters);
                }
                catch { }
            }
        }

        // ===== سجل الأسئلة (للإدارة) =====

        public async Task<List<AiLogUserDto>> GetLogUsersAsync()
        {
            await _authorization.RequireCurrentUserPermissionAsync(
                LogModuleCode, p => p.CanView, "ليس لديك صلاحية عرض سجل أسئلة المساعد.");
            using var connection = CreateConnection();
            var rows = await connection.QueryAsync<AiLogUserDto>(@"
SELECT DISTINCT u.UserID, u.FullName
FROM dbo.AiQuestionLog l
JOIN dbo.SystemUsers u ON u.UserID = l.UserID
ORDER BY u.FullName");
            return rows.ToList();
        }

        public async Task<AiQuestionLogResultDto> GetQuestionLogAsync(AiQuestionLogFilterDto filter)
        {
            await _authorization.RequireCurrentUserPermissionAsync(
                LogModuleCode, p => p.CanView, "ليس لديك صلاحية عرض سجل أسئلة المساعد.");
            var page = Math.Max(1, filter.Page);
            var pageSize = Math.Clamp(filter.PageSize, 5, 100);
            var search = string.IsNullOrWhiteSpace(filter.Search)
                ? null : "%" + filter.Search.Trim()
                    .Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%";
            var parameters = new
            {
                filter.UserID,
                DateFrom = filter.DateFrom?.Date,
                DateTo = filter.DateTo?.Date.AddDays(1),
                Search = search,
                filter.Success,
                Offset = (page - 1) * pageSize,
                PageSize = pageSize
            };
            const string where = @"
WHERE (@UserID IS NULL OR l.UserID = @UserID)
  AND (@DateFrom IS NULL OR l.CreatedDate >= @DateFrom)
  AND (@DateTo IS NULL OR l.CreatedDate < @DateTo)
  AND (@Success IS NULL OR l.Success = @Success)
  AND (@Search IS NULL OR l.Question LIKE @Search OR l.AnswerText LIKE @Search)";
            using var connection = CreateConnection();
            var total = await connection.ExecuteScalarAsync<int>(
                $"SELECT COUNT(*) FROM dbo.AiQuestionLog l {where}", parameters);
            var rows = await connection.QueryAsync<AiQuestionLogRowDto>($@"
SELECT l.LogID, l.CreatedDate, l.UserID,
       ISNULL(u.FullName, N'مستخدم محذوف') AS UserName,
       l.Question, l.AnswerText, l.ToolsCalled, l.ProviderUsed, l.ModelUsed,
       l.Success, l.ErrorMessage
FROM dbo.AiQuestionLog l
LEFT JOIN dbo.SystemUsers u ON u.UserID = l.UserID
{where}
ORDER BY l.CreatedDate DESC, l.LogID DESC
OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", parameters);
            return new AiQuestionLogResultDto { Rows = rows.ToList(), TotalCount = total };
        }
    }
}
