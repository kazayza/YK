-- ============================================================
-- إعداد المساعد الذكي (قراءة فقط، Cloudflare أساسي وهو المجاني)
-- ============================================================
-- يزرع إعدادات المساعد بمفاتيح فارغة (المساعد معطل حتى يدخل المالك
-- المفاتيح من شاشة الإعدادات ويفعّله)، ويسجل وحدة «المساعد الذكي»
-- (SCR_AI) ويمنح «عرض» للأدوار النظامية فقط، وينشئ جدول سجل الأسئلة.
--
-- ترتيب التشغيل: مرة واحدة على قاعدة البيانات قبل أول استخدام
-- للمساعد (قبل تطبيق الباتش أو بعده لا فرق، لكن زر المساعد لن يظهر
-- ولن تُمنح صلاحيته قبل تشغيله). آمن لإعادة التشغيل: لا يكرر صفًا
-- ولا يمس قيمة قائمة، فلا يمحو مفتاحًا أدخله المالك.
--
-- Cloudflare مجاني. Mistral يحتاج خطة مدفوعة.
-- ============================================================

SET XACT_ABORT ON;
BEGIN TRANSACTION;

-- 1) إعدادات المساعد (مفاتيح فارغة عمدًا)
DECLARE @Settings TABLE (SettingKey NVARCHAR(100), SettingValue NVARCHAR(MAX), SettingDescription NVARCHAR(200));
INSERT INTO @Settings VALUES
    (N'AiEnabled',             N'0',       N'تفعيل المساعد الذكي (0 معطل، 1 مفعل)'),
    (N'AiPrimaryProvider',     N'Cloudflare', N'المزود الأساسي للمساعد: Cloudflare أو Mistral أو OpenAI'),
    (N'AiFallbackEnabled',     N'0',       N'التحويل التلقائي للمزود الاحتياطي عند تعذر الأساسي'),
    (N'AiMistralApiKey',       N'',        N'مفتاح واجهة Mistral (سري — يدخل من شاشة الإعدادات فقط)'),
    (N'AiMistralModel',        N'mistral-small-latest', N'نموذج Mistral المستخدم'),
    (N'AiCloudflareApiKey',    N'',        N'مفتاح واجهة Cloudflare (سري — يدخل من شاشة الإعدادات فقط)'),
    (N'AiCloudflareAccountId', N'',        N'معرف حساب Cloudflare'),
    (N'AiCloudflareModel',     N'@cf/qwen/qwen3.8-27b', N'نموذج Cloudflare Workers AI المستخدم'),
    (N'AiOpenAiApiKey',        N'',        N'مفتاح واجهة OpenAI (سري — يدخل من شاشة الإعدادات فقط)'),
    (N'AiOpenAiModel',         N'gpt-4o-mini', N'نموذج OpenAI المستخدم');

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

-- تفعيل الوحدة إن وجدت غير نشطة، حتى تظهر في مصفوفة صلاحيات الأدوار
-- وصلاحيات المستخدمين (المصفوفتان تُبنيان من SystemModules النشطة).
UPDATE dbo.SystemModules SET IsActive = 1 WHERE ModuleCode = 'SCR_AI' AND IsActive = 0;

-- منح «عرض» للأدوار النظامية (كمدير النظام) حتى يظهر زر المساعد للمدير
-- مباشرة؛ بقية الأدوار تُمنح يدويًا من: المستخدمون ← الأدوار.
INSERT INTO dbo.RolePermissions (RoleID, ModuleID, CanView, CanAdd, CanEdit, CanDelete, CanPrint, CanExport, CanApprove, CanPost, CanCancel, CreatedDate)
SELECT r.RoleID, m.ModuleID, 1, 0, 0, 0, 0, 0, 0, 0, 0, GETDATE()
FROM dbo.UserRoles r
CROSS JOIN dbo.SystemModules m
WHERE r.IsSystemRole = 1 AND m.ModuleCode = 'SCR_AI'
  AND NOT EXISTS (SELECT 1 FROM dbo.RolePermissions rp WHERE rp.RoleID = r.RoleID AND rp.ModuleID = m.ModuleID);

UPDATE rp SET rp.CanView = 1
FROM dbo.RolePermissions rp
JOIN dbo.UserRoles r ON r.RoleID = rp.RoleID AND r.IsSystemRole = 1
JOIN dbo.SystemModules m ON m.ModuleID = rp.ModuleID AND m.ModuleCode = 'SCR_AI'
WHERE rp.CanView = 0;

-- 3) سجل أسئلة المساعد (بلا أي مفاتيح)
IF OBJECT_ID(N'dbo.AiQuestionLog', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AiQuestionLog (
        LogID       INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AiQuestionLog PRIMARY KEY,
        UserID      INT NOT NULL,
        Question    NVARCHAR(2000) NOT NULL,
        AnswerText  NVARCHAR(MAX) NULL,
        ToolsCalled NVARCHAR(500) NULL,
        ProviderUsed NVARCHAR(50) NULL,
        ModelUsed   NVARCHAR(100) NULL,
        Success     BIT NOT NULL CONSTRAINT DF_AiQuestionLog_Success DEFAULT (0),
        ErrorMessage NVARCHAR(500) NULL,
        CreatedDate DATETIME2(7) NOT NULL CONSTRAINT DF_AiQuestionLog_Created DEFAULT (GETDATE())
    );
    CREATE INDEX IX_AiQuestionLog_CreatedDate ON dbo.AiQuestionLog (CreatedDate);
    CREATE INDEX IX_AiQuestionLog_UserID ON dbo.AiQuestionLog (UserID);
END

-- أعمدة الإجابة والنموذج للجداول القائمة (آمن للتكرار)
IF COL_LENGTH(N'dbo.AiQuestionLog', N'AnswerText') IS NULL
    ALTER TABLE dbo.AiQuestionLog ADD AnswerText NVARCHAR(MAX) NULL;
IF COL_LENGTH(N'dbo.AiQuestionLog', N'ModelUsed') IS NULL
    ALTER TABLE dbo.AiQuestionLog ADD ModelUsed NVARCHAR(100) NULL;

-- 4) وحدة «سجل أسئلة المساعد» تحت إدارة النظام (والد سجل العمليات إن وجد)
IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_AI_LOG')
BEGIN
    DECLARE @AdminParent INT, @LogSort INT;
    SELECT @AdminParent = ParentModuleID FROM dbo.SystemModules WHERE ModuleCode = 'SCR_AUDIT';
    SELECT @LogSort = ISNULL(MAX(SortOrder), 0) + 10 FROM dbo.SystemModules
     WHERE (@AdminParent IS NULL AND ParentModuleID IS NULL) OR ParentModuleID = @AdminParent;
    INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
    VALUES (@AdminParent, 'SCR_AI_LOG', N'سجل أسئلة المساعد', 'messages-square', 2, @LogSort, 1);
END

UPDATE dbo.SystemModules SET IsActive = 1 WHERE ModuleCode = 'SCR_AI_LOG' AND IsActive = 0;

-- منح «عرض» للأدوار النظامية فقط؛ بقية الأدوار تُمنح يدويًا من: المستخدمون ← الأدوار.
INSERT INTO dbo.RolePermissions (RoleID, ModuleID, CanView, CanAdd, CanEdit, CanDelete, CanPrint, CanExport, CanApprove, CanPost, CanCancel, CreatedDate)
SELECT r.RoleID, m.ModuleID, 1, 0, 0, 0, 0, 0, 0, 0, 0, GETDATE()
FROM dbo.UserRoles r
CROSS JOIN dbo.SystemModules m
WHERE r.IsSystemRole = 1 AND m.ModuleCode = 'SCR_AI_LOG'
  AND NOT EXISTS (SELECT 1 FROM dbo.RolePermissions rp WHERE rp.RoleID = r.RoleID AND rp.ModuleID = m.ModuleID);

UPDATE rp SET rp.CanView = 1
FROM dbo.RolePermissions rp
JOIN dbo.UserRoles r ON r.RoleID = rp.RoleID AND r.IsSystemRole = 1
JOIN dbo.SystemModules m ON m.ModuleID = rp.ModuleID AND m.ModuleCode = 'SCR_AI_LOG'
WHERE rp.CanView = 0;

COMMIT TRANSACTION;
