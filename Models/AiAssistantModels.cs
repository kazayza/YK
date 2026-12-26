namespace YKCoatings.Models
{
    /// <summary>إعدادات المساعد الذكي كما تُقرأ خادميًا. المفاتيح لا تغادر الخادم أبدًا.</summary>
    public sealed class AiSettingsDto
    {
        public bool Enabled { get; set; }
        public string PrimaryProvider { get; set; } = "Cloudflare";
        public bool FallbackEnabled { get; set; } = true;
        public string MistralApiKey { get; set; } = string.Empty;
        public string MistralModel { get; set; } = "mistral-small-latest";
        public string CloudflareApiKey { get; set; } = string.Empty;
        public string CloudflareAccountId { get; set; } = string.Empty;
        public string CloudflareModel { get; set; } = "@cf/qwen/qwen3.8-27b";
        public string OpenAiApiKey { get; set; } = string.Empty;
        public string OpenAiModel { get; set; } = "gpt-4o-mini";

        public bool MistralConfigured => !string.IsNullOrWhiteSpace(MistralApiKey);
        public bool OpenAiConfigured => !string.IsNullOrWhiteSpace(OpenAiApiKey);
        public bool CloudflareConfigured =>
            !string.IsNullOrWhiteSpace(CloudflareApiKey) && !string.IsNullOrWhiteSpace(CloudflareAccountId);
    }

    /// <summary>عرض آمن للإعدادات لشاشة الإدارة: لا يحتوي أي مفتاح، فقط حالة وجوده وآخر أربعة أحرف.</summary>
    public sealed class AiSettingsViewDto
    {
        public bool Enabled { get; set; }
        public string PrimaryProvider { get; set; } = "Cloudflare";
        public bool FallbackEnabled { get; set; } = true;
        public string MistralModel { get; set; } = "mistral-small-latest";
        public bool MistralKeySet { get; set; }
        public string MistralKeySuffix { get; set; } = string.Empty;
        public string CloudflareModel { get; set; } = "@cf/qwen/qwen3.8-27b";
        // معرف الحساب مقنع كالمفتاح: حالة وجوده وآخر أربعة أحرف فقط.
        public bool CloudflareAccountIdSet { get; set; }
        public string CloudflareAccountIdSuffix { get; set; } = string.Empty;
        public bool CloudflareKeySet { get; set; }
        public string CloudflareKeySuffix { get; set; } = string.Empty;
        public string OpenAiModel { get; set; } = "gpt-4o-mini";
        public bool OpenAiKeySet { get; set; }
        public string OpenAiKeySuffix { get; set; } = string.Empty;
    }

    /// <summary>حفظ إعدادات المساعد. قيمة المفتاح الفارغة تعني الإبقاء على الحالي.</summary>
    public sealed class AiSettingsSaveDto
    {
        public bool Enabled { get; set; }
        public string PrimaryProvider { get; set; } = "Cloudflare";
        public bool FallbackEnabled { get; set; } = true;
        public string MistralModel { get; set; } = "mistral-small-latest";
        public string? NewMistralApiKey { get; set; }
        public bool ClearMistralApiKey { get; set; }
        public string CloudflareModel { get; set; } = "@cf/qwen/qwen3.8-27b";
        public string? NewCloudflareAccountId { get; set; }
        public bool ClearCloudflareAccountId { get; set; }
        public string? NewCloudflareApiKey { get; set; }
        public bool ClearCloudflareApiKey { get; set; }
        public string OpenAiModel { get; set; } = "gpt-4o-mini";
        public string? NewOpenAiApiKey { get; set; }
        public bool ClearOpenAiApiKey { get; set; }
    }

    /// <summary>خيارات النماذج لقائمة الاختيار: حية من المزود أو احتياطية مع سبب واضح.</summary>
    public sealed class AiModelOptionsDto
    {
        public List<string> Models { get; set; } = new();
        public bool FromProvider { get; set; }
        public string? Note { get; set; }
    }

    public sealed class AiChatTurn
    {
        public string Role { get; set; } = "user"; // user | assistant
        public string Content { get; set; } = string.Empty;
        // أزرار فتح شاشات رافقت هذه الإجابة (مسارات من سجل خادمي مبيّض فقط).
        public List<AiNavigationAction> Actions { get; set; } = new();
    }

    /// <summary>زر تنقل يقترحه المساعد: مسار داخلي من سجل شاشات خادمي، لا رابط حر من النموذج.</summary>
    public sealed class AiNavigationAction
    {
        public string Label { get; set; } = string.Empty;
        public string Route { get; set; } = string.Empty;
    }

    public sealed class AiAnswerDto
    {
        public bool Success { get; set; }
        public string Answer { get; set; } = string.Empty;
        public string? ErrorMessage { get; set; }
        public string? ProviderUsed { get; set; }
        public List<AiNavigationAction> Actions { get; set; } = new();
    }

    /// <summary>صف في سجل أسئلة المساعد كما يظهر للإدارة.</summary>
    public sealed class AiQuestionLogRowDto
    {
        public int LogID { get; set; }
        public DateTime CreatedDate { get; set; }
        public int UserID { get; set; }
        public string UserName { get; set; } = string.Empty;
        public string Question { get; set; } = string.Empty;
        public string? AnswerText { get; set; }
        public string? ToolsCalled { get; set; }
        public string? ProviderUsed { get; set; }
        public string? ModelUsed { get; set; }
        public bool Success { get; set; }
        public string? ErrorMessage { get; set; }
    }

    public sealed class AiQuestionLogFilterDto
    {
        public int? UserID { get; set; }
        public DateTime? DateFrom { get; set; }
        public DateTime? DateTo { get; set; }
        public string? Search { get; set; }
        public bool? Success { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 20;
    }

    public sealed class AiQuestionLogResultDto
    {
        public List<AiQuestionLogRowDto> Rows { get; set; } = new();
        public int TotalCount { get; set; }
    }

    public sealed class AiLogUserDto
    {
        public int UserID { get; set; }
        public string FullName { get; set; } = string.Empty;
    }
}
