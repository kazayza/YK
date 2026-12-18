-- ============================================================
-- إعداد لوحة القيادة التنفيذية
-- ============================================================
-- يسجل شاشة «لوحة القيادة التنفيذية» (SCR_RPT_EXEC) تحت وحدة
-- التقارير، ويمنح «عرض» للأدوار النظامية فقط، ويزرع إعداد هدف
-- المبيعات الشهري بصفر (يعدّله المالك من الإعدادات ← النظام).
-- بقية الأدوار تُمنح يدويًا من: المستخدمون ← الأدوار.
--
-- ترتيب التشغيل: مرة واحدة على قاعدة البيانات قبل أول استخدام
-- للوحة (قبل تطبيق الباتش أو بعده لا فرق، لكن اللوحة لن تظهر
-- في القائمة ولن تُمنح صلاحيتها قبل تشغيله).
-- آمن لإعادة التشغيل: لا يكرر صفًا ولا يمس قيمة قائمة.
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

IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_EXEC')
BEGIN
    SELECT @Sort = ISNULL(MAX(SortOrder), 0) + 10
    FROM dbo.SystemModules WHERE ParentModuleID = @ParentID;
    INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
    VALUES (@ParentID, 'SCR_RPT_EXEC', N'لوحة القيادة التنفيذية', 'bar-chart', 2, @Sort, 1);
END

UPDATE dbo.SystemModules
SET IsActive = 1, ParentModuleID = @ParentID
WHERE ModuleCode = 'SCR_RPT_EXEC' AND (IsActive = 0 OR ParentModuleID IS NULL);

INSERT INTO dbo.RolePermissions (RoleID, ModuleID, CanView, CanAdd, CanEdit, CanDelete, CanPrint, CanExport, CanApprove, CanPost, CanCancel, CreatedDate)
SELECT r.RoleID, m.ModuleID, 1, 0, 0, 0, 0, 0, 0, 0, 0, GETDATE()
FROM dbo.UserRoles r
CROSS JOIN dbo.SystemModules m
WHERE r.IsSystemRole = 1 AND m.ModuleCode = 'SCR_RPT_EXEC'
  AND NOT EXISTS (SELECT 1 FROM dbo.RolePermissions rp
                  WHERE rp.RoleID = r.RoleID AND rp.ModuleID = m.ModuleID);

UPDATE rp SET rp.CanView = 1
FROM dbo.RolePermissions rp
JOIN dbo.UserRoles r ON r.RoleID = rp.RoleID AND r.IsSystemRole = 1
JOIN dbo.SystemModules m ON m.ModuleID = rp.ModuleID AND m.ModuleCode = 'SCR_RPT_EXEC'
WHERE rp.CanView = 0;

IF NOT EXISTS (SELECT 1 FROM dbo.SystemSettings WHERE SettingKey = N'ExecSalesTargetMonthly')
BEGIN
    INSERT INTO dbo.SystemSettings (SettingKey, SettingValue, SettingDescription, SettingGroup, DataType, CreatedDate)
    VALUES (N'ExecSalesTargetMonthly', N'0',
            N'هدف المبيعات الشهري للوحة القيادة التنفيذية (ج.م)',
            N'System', N'Number', GETDATE());
END

COMMIT TRANSACTION;
