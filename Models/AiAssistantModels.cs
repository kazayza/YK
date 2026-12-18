namespace YKCoatings.Models
{
    /// <summary>إعدادات المساعد الذكي كما تُقرأ خادميًا. المفاتيح لا تغادر الخادم أبدًا.</summary>
    public sealed class AiSettingsDto
    {
        public bool Enabled { get; set; }
        public string PrimaryProvider { get; set; } = "Mistral";
        public bool FallbackEnabled { get; set; } = true;
        public string MistralApiKey { get; set; } = string.Empty;
        public string MistralModel { get; set; } = "mistral-small-latest";
        public string CloudflareApiKey { get; set; } = string.Empty;
        public string CloudflareAccountId { get; set; } = string.Empty;
        public string CloudflareModel { get; set; } = "@cf/meta/llama-3.3-70b-instruct-fp8-fast";

        public bool MistralConfigured => !string.IsNullOrWhiteSpace(MistralApiKey);
        public bool CloudflareConfigured =>
            !string.IsNullOrWhiteSpace(CloudflareApiKey) && !string.IsNullOrWhiteSpace(CloudflareAccountId);
    }

    /// <summary>عرض آمن للإعدادات لشاشة الإدارة: لا يحتوي أي مفتاح، فقط حالة وجوده وآخر أربعة أحرف.</summary>
    public sealed class AiSettingsViewDto
    {
        public bool Enabled { get; set; }
        public string PrimaryProvider { get; set; } = "Mistral";
        public bool FallbackEnabled { get; set; } = true;
        public string MistralModel { get; set; } = "mistral-small-latest";
        public bool MistralKeySet { get; set; }
        public string MistralKeySuffix { get; set; } = string.Empty;
        public string CloudflareModel { get; set; } = "@cf/meta/llama-3.3-70b-instruct-fp8-fast";
        public string CloudflareAccountId { get; set; } = string.Empty;
        public bool CloudflareKeySet { get; set; }
        public string CloudflareKeySuffix { get; set; } = string.Empty;
    }

    /// <summary>حفظ إعدادات المساعد. قيمة المفتاح الفارغة تعني الإبقاء على الحالي.</summary>
    public sealed class AiSettingsSaveDto
    {
        public bool Enabled { get; set; }
        public string PrimaryProvider { get; set; } = "Mistral";
        public bool FallbackEnabled { get; set; } = true;
        public string MistralModel { get; set; } = "mistral-small-latest";
        public string? NewMistralApiKey { get; set; }
        public bool ClearMistralApiKey { get; set; }
        public string CloudflareModel { get; set; } = "@cf/meta/llama-3.3-70b-instruct-fp8-fast";
        public string CloudflareAccountId { get; set; } = string.Empty;
        public string? NewCloudflareApiKey { get; set; }
        public bool ClearCloudflareApiKey { get; set; }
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
    }

    public sealed class AiAnswerDto
    {
        public bool Success { get; set; }
        public string Answer { get; set; } = string.Empty;
        public string? ErrorMessage { get; set; }
        public string? ProviderUsed { get; set; }
    }
}
