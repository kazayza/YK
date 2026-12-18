-- ============================================================
-- إعداد المساعد الذكي (قراءة فقط، Mistral أساسي وCloudflare احتياطي)
-- ============================================================
-- يزرع إعدادات المساعد بمفاتيح فارغة (المساعد معطل حتى يدخل المالك
-- المفاتيح من شاشة الإعدادات ويفعّله)، ويسجل وحدة «المساعد الذكي»
-- (SCR_AI) بلا أي منح صلاحيات تلقائي، وينشئ جدول سجل الأسئلة.
--
-- ترتيب التشغيل: مرة واحدة على قاعدة البيانات قبل أول استخدام
-- للمساعد (قبل تطبيق الباتش أو بعده لا فرق، لكن زر المساعد لن يظهر
-- ولن تُمنح صلاحيته قبل تشغيله). آمن لإعادة التشغيل: لا يكرر صفًا
-- ولا يمس قيمة قائمة، فلا يمحو مفتاحًا أدخله المالك.
--
-- تنبيه Mistral: في الخطة المجانية أوقف استخدام البيانات في التدريب
-- من لوحة تحكم Mistral (قسم الخصوصية) قبل أول استخدام حقيقي.
-- ============================================================

SET XACT_ABORT ON;
BEGIN TRANSACTION;

-- 1) إعدادات المساعد (مفاتيح فارغة عمدًا)
DECLARE @Settings TABLE (SettingKey NVARCHAR(100), SettingValue NVARCHAR(MAX), SettingDescription NVARCHAR(200));
INSERT INTO @Settings VALUES
    (N'AiEnabled',             N'0',       N'تفعيل المساعد الذكي (0 معطل، 1 مفعل)'),
    (N'AiPrimaryProvider',     N'Mistral', N'المزود الأساسي للمساعد: Mistral أو Cloudflare'),
    (N'AiFallbackEnabled',     N'1',       N'التحويل التلقائي للمزود الاحتياطي عند تعذر الأساسي'),
    (N'AiMistralApiKey',       N'',        N'مفتاح واجهة Mistral (سري — يدخل من شاشة الإعدادات فقط)'),
    (N'AiMistralModel',        N'mistral-small-latest', N'نموذج Mistral المستخدم'),
    (N'AiCloudflareApiKey',    N'',        N'مفتاح واجهة Cloudflare (سري — يدخل من شاشة الإعدادات فقط)'),
    (N'AiCloudflareAccountId', N'',        N'معرف حساب Cloudflare'),
    (N'AiCloudflareModel',     N'@cf/meta/llama-3.3-70b-instruct-fp8-fast', N'نموذج Cloudflare Workers AI المستخدم');

INSERT INTO dbo.SystemSettings (SettingKey, SettingValue, SettingDescription, SettingGroup, CreatedDate)
SELECT s.SettingKey, s.SettingValue, s.SettingDescription, N'Ai', GETDATE()
FROM @Settings s
WHERE NOT EXISTS (SELECT 1 FROM dbo.SystemSettings x WHERE x.SettingKey = s.SettingKey);

-- 2) وحدة المساعد الذكي (بلا منح تلقائي)
IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_AI')
BEGIN
    DECLARE @Sort INT;
    SELECT @Sort = ISNULL(MAX(SortOrder), 0) + 10 FROM dbo.SystemModules WHERE ParentModuleID IS NULL;
    INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
    VALUES (NULL, 'SCR_AI', N'المساعد الذكي', 'message-circle', 2, @Sort, 1);
END

-- 3) سجل أسئلة المساعد (بلا أي مفاتيح)
IF OBJECT_ID(N'dbo.AiQuestionLog', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AiQuestionLog (
        LogID       INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AiQuestionLog PRIMARY KEY,
        UserID      INT NOT NULL,
        Question    NVARCHAR(2000) NOT NULL,
        ToolsCalled NVARCHAR(500) NULL,
        ProviderUsed NVARCHAR(50) NULL,
        Success     BIT NOT NULL CONSTRAINT DF_AiQuestionLog_Success DEFAULT (0),
        ErrorMessage NVARCHAR(500) NULL,
        CreatedDate DATETIME2(7) NOT NULL CONSTRAINT DF_AiQuestionLog_Created DEFAULT (GETDATE())
    );
    CREATE INDEX IX_AiQuestionLog_CreatedDate ON dbo.AiQuestionLog (CreatedDate);
    CREATE INDEX IX_AiQuestionLog_UserID ON dbo.AiQuestionLog (UserID);
END

COMMIT TRANSACTION;
