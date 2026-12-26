-- ============================================================
-- إعداد شاشتي كشف حساب العميل والمورد في التقارير
-- ============================================================
-- يسجل «كشف حساب عميل» (SCR_RPT_CUST_STATEMENT) و«كشف حساب
-- مورد» (SCR_RPT_SUP_STATEMENT) تحت وحدة التقارير، ويمنح
-- العرض والطباعة والتصدير للأدوار النظامية فقط.
-- بقية الأدوار تُمنح يدويًا من: المستخدمون ← الأدوار.
--
-- ترتيب التشغيل: مرة واحدة على قاعدة البيانات قبل أول استخدام
-- للشاشتين (قبل تطبيق الباتش أو بعده لا فرق، لكن الشاشتين لن
-- تظهرا في القائمة ولن تُمنح صلاحيتهما قبل تشغيله).
-- آمن لإعادة التشغيل: لا يكرر صفًا ولا يمس منحًا قائمًا.
-- ============================================================

SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @ParentID INT, @Sort INT;

IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT')
BEGIN
    SELECT @Sort = ISNULL(MAX(SortOrder), 0) + 10
    FROM dbo.SystemModules WHERE ParentModuleID IS NULL;
    INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
    VALUES (NULL, 'SCR_RPT', N'التقارير', 'bar-chart', 1, @Sort, 1);
END

SELECT @ParentID = ModuleID FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT';

IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_CUST_STATEMENT')
BEGIN
    SELECT @Sort = ISNULL(MAX(SortOrder), 0) + 10
    FROM dbo.SystemModules WHERE ParentModuleID = @ParentID;
    INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
    VALUES (@ParentID, 'SCR_RPT_CUST_STATEMENT', N'كشف حساب عميل', 'file-text', 2, @Sort, 1);
END

IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_SUP_STATEMENT')
BEGIN
    SELECT @Sort = ISNULL(MAX(SortOrder), 0) + 10
    FROM dbo.SystemModules WHERE ParentModuleID = @ParentID;
    INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
    VALUES (@ParentID, 'SCR_RPT_SUP_STATEMENT', N'كشف حساب مورد', 'file-text', 2, @Sort, 1);
END

UPDATE dbo.SystemModules
SET IsActive = 1, ParentModuleID = @ParentID
WHERE ModuleCode IN ('SCR_RPT_CUST_STATEMENT', 'SCR_RPT_SUP_STATEMENT')
  AND (IsActive = 0 OR ParentModuleID IS NULL);

INSERT INTO dbo.RolePermissions (RoleID, ModuleID, CanView, CanAdd, CanEdit, CanDelete, CanPrint, CanExport, CanApprove, CanPost, CanCancel, CreatedDate)
SELECT r.RoleID, m.ModuleID, 1, 0, 0, 0, 1, 1, 0, 0, 0, GETDATE()
FROM dbo.UserRoles r
CROSS JOIN dbo.SystemModules m
WHERE r.IsSystemRole = 1
  AND m.ModuleCode IN ('SCR_RPT_CUST_STATEMENT', 'SCR_RPT_SUP_STATEMENT')
  AND NOT EXISTS (SELECT 1 FROM dbo.RolePermissions rp
                  WHERE rp.RoleID = r.RoleID AND rp.ModuleID = m.ModuleID);

UPDATE rp SET rp.CanView = 1, rp.CanPrint = 1, rp.CanExport = 1
FROM dbo.RolePermissions rp
JOIN dbo.UserRoles r ON r.RoleID = rp.RoleID AND r.IsSystemRole = 1
JOIN dbo.SystemModules m ON m.ModuleID = rp.ModuleID
WHERE m.ModuleCode IN ('SCR_RPT_CUST_STATEMENT', 'SCR_RPT_SUP_STATEMENT')
  AND (rp.CanView = 0 OR rp.CanPrint = 0 OR rp.CanExport = 0);

COMMIT TRANSACTION;
