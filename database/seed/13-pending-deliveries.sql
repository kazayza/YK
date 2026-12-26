-- ============================================================
-- إعداد شاشة «تسليمات متبقية» في التقارير
-- ============================================================
-- يسجل الشاشة (SCR_RPT_PENDING_DELIVERY) تحت وحدة التقارير،
-- ويمنح العرض للأدوار النظامية فقط. بقية الأدوار تُمنح يدويًا
-- من: المستخدمون ← الأدوار.
--
-- ترتيب التشغيل: مرة واحدة على قاعدة البيانات قبل أول استخدام
-- للشاشة (قبل تطبيق الباتش أو بعده لا فرق، لكن الشاشة لن تظهر
-- في القائمة ولن تُمنح صلاحيتها قبل تشغيله).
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

IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_PENDING_DELIVERY')
BEGIN
    SELECT @Sort = ISNULL(MAX(SortOrder), 0) + 10
    FROM dbo.SystemModules WHERE ParentModuleID = @ParentID;
    INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
    VALUES (@ParentID, 'SCR_RPT_PENDING_DELIVERY', N'تسليمات متبقية', 'truck', 2, @Sort, 1);
END

UPDATE dbo.SystemModules
SET IsActive = 1, ParentModuleID = @ParentID
WHERE ModuleCode = 'SCR_RPT_PENDING_DELIVERY'
  AND (IsActive = 0 OR ParentModuleID IS NULL);

INSERT INTO dbo.RolePermissions (RoleID, ModuleID, CanView, CanAdd, CanEdit, CanDelete, CanPrint, CanExport, CanApprove, CanPost, CanCancel, CreatedDate)
SELECT r.RoleID, m.ModuleID, 1, 0, 0, 0, 0, 0, 0, 0, 0, GETDATE()
FROM dbo.UserRoles r
CROSS JOIN dbo.SystemModules m
WHERE r.IsSystemRole = 1
  AND m.ModuleCode = 'SCR_RPT_PENDING_DELIVERY'
  AND NOT EXISTS (SELECT 1 FROM dbo.RolePermissions rp
                  WHERE rp.RoleID = r.RoleID AND rp.ModuleID = m.ModuleID);

UPDATE rp SET rp.CanView = 1
FROM dbo.RolePermissions rp
JOIN dbo.UserRoles r ON r.RoleID = rp.RoleID AND r.IsSystemRole = 1
JOIN dbo.SystemModules m ON m.ModuleID = rp.ModuleID
WHERE m.ModuleCode = 'SCR_RPT_PENDING_DELIVERY'
  AND rp.CanView = 0;

COMMIT TRANSACTION;
