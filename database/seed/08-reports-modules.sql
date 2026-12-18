-- ============================================================
-- تسجيل وحدة التقارير وشاشاتها في وحدات النظام (وحدة التقارير)
-- ============================================================
-- القائمة الجانبية مبنية من جدول SystemModules وصلاحياته؛ هذا الملف يضيف
-- الوحدة الأم «التقارير» (SCR_RPT) وشاشة لكل تقرير جديد تحتها.
-- لا يمنح أي صلاحيات تلقائيًا: المالك يمنح «عرض» و«طباعة» و«تصدير»
-- من شاشة إدارة الصلاحيات لمن يشاء، وتقارير التكلفة والهامش والرواتب
-- أكوادها مستقلة فلا تظهر إلا لمن مُنحها صراحة.
--
-- ترتيب التشغيل: شغّل هذا الملف مرة واحدة على قاعدة البيانات قبل أول
-- استخدام لمركز التقارير (قبل تطبيق الباتش أو بعده لا فرق، لكن التقارير
-- لن تظهر في القائمة ولن تُمنح صلاحياتها قبل تشغيله).
-- آمن لإعادة التشغيل: لا يكرر صفًا موجودًا ولا يعدّل صفًا قائمًا.
-- ============================================================

DECLARE @ParentID INT, @Sort INT;

IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT')
BEGIN
    SELECT @Sort = ISNULL(MAX(SortOrder), 0) + 10 FROM dbo.SystemModules WHERE ParentModuleID IS NULL;
    INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
    VALUES (NULL, 'SCR_RPT', N'التقارير', 'bar-chart', 1, @Sort, 1);
END

SELECT @ParentID = ModuleID FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT';

IF @ParentID IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_SALES_CUST')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_SALES_CUST', N'مبيعات بالعميل', 'bar-chart', 2, 10, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_SALES_ITEM')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_SALES_ITEM', N'مبيعات بالصنف والتصنيف', 'bar-chart', 2, 20, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_SALES_REP')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_SALES_REP', N'مبيعات بمندوب المبيعات', 'bar-chart', 2, 30, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_CUST_AGING')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_CUST_AGING', N'أعمار ذمم العملاء', 'bar-chart', 2, 40, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_SALES_RET')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_SALES_RET', N'مرتجعات المبيعات', 'bar-chart', 2, 50, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_SALES_OPEN')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_SALES_OPEN', N'عروض وأوامر بيع مفتوحة', 'bar-chart', 2, 60, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_PUR_SUP')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_PUR_SUP', N'مشتريات بالمورد', 'bar-chart', 2, 70, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_PUR_ITEM')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_PUR_ITEM', N'مشتريات بالصنف وآخر سعر', 'bar-chart', 2, 80, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_SUP_AGING')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_SUP_AGING', N'أعمار ذمم الموردين', 'bar-chart', 2, 90, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_PO_OPEN')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_PO_OPEN', N'أوامر شراء واستلامات معلقة', 'bar-chart', 2, 100, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_PR_OPEN')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_PR_OPEN', N'طلبات شراء معلقة', 'bar-chart', 2, 110, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_REORDER')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_REORDER', N'تحت حد الطلب', 'bar-chart', 2, 120, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_SLOW')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_SLOW', N'راكد الحركة', 'bar-chart', 2, 130, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_EXPIRY')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_EXPIRY', N'قريب الانتهاء', 'bar-chart', 2, 140, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_COUNT_VAR')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_COUNT_VAR', N'فروق الجرد', 'bar-chart', 2, 150, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_PROD_ORDERS')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_PROD_ORDERS', N'أوامر الإنتاج', 'bar-chart', 2, 160, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_CONSUMPTION_VAR')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_CONSUMPTION_VAR', N'انحراف استهلاك الخامات', 'bar-chart', 2, 170, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_BATCH_COST')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_BATCH_COST', N'تكلفة التشغيلة والمنتج', 'bar-chart', 2, 180, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_PROD_OUTPUT')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_PROD_OUTPUT', N'الإنتاج التام والهالك', 'bar-chart', 2, 190, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_MAT_ISSUE')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_MAT_ISSUE', N'صرف الخامات', 'bar-chart', 2, 200, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_CUST_BAL')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_CUST_BAL', N'أرصدة العملاء', 'bar-chart', 2, 210, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_SUP_BAL')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_SUP_BAL', N'أرصدة الموردين', 'bar-chart', 2, 220, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_CASHFLOW')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_CASHFLOW', N'حركة النقدية والبنوك', 'bar-chart', 2, 230, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_CHEQUES')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_CHEQUES', N'الشيكات', 'bar-chart', 2, 240, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_EXPENSES')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_EXPENSES', N'المصروفات بمركز التكلفة', 'bar-chart', 2, 250, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_PAYROLL')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_PAYROLL', N'ملخص الرواتب', 'bar-chart', 2, 260, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_LOANS')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_LOANS', N'السلف والقروض القائمة', 'bar-chart', 2, 270, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_ATTENDANCE')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_ATTENDANCE', N'الحضور الشهري', 'bar-chart', 2, 280, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_LEAVES')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_LEAVES', N'الإجازات وأرصدتها', 'bar-chart', 2, 290, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_PENALTIES')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_PENALTIES', N'الجزاءات والمكافآت', 'bar-chart', 2, 300, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.SystemModules WHERE ModuleCode = 'SCR_RPT_KPI')
        INSERT INTO dbo.SystemModules (ParentModuleID, ModuleCode, ModuleNameAr, IconName, ModuleType, SortOrder, IsActive)
        VALUES (@ParentID, 'SCR_RPT_KPI', N'لوحة المؤشرات التنفيذية', 'bar-chart', 2, 310, 1);
END
GO
