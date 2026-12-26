namespace YKCoatings.Models
{
    /// <summary>نوع عمود التقرير — يحدد التنسيق في الشاشة والطباعة وExcel من تعريف واحد.</summary>
    public enum ReportColumnKind
    {
        Text,
        Money,
        Quantity,
        Percent,
        Integer,
        Date
    }

    public sealed class ReportColumn
    {
        public ReportColumn(string title, ReportColumnKind kind = ReportColumnKind.Text, double width = 0)
        {
            Title = title;
            Kind = kind;
            Width = width;
        }

        public string Title { get; }
        public ReportColumnKind Kind { get; }
        /// <summary>عرض تقريبي لعمود Excel (0 = تلقائي بحسب النوع).</summary>
        public double Width { get; }
        public bool IsNumeric => Kind != ReportColumnKind.Text && Kind != ReportColumnKind.Date;
    }

    public sealed class ReportSummaryCard
    {
        public ReportSummaryCard(string label, decimal value, ReportColumnKind kind = ReportColumnKind.Money, string? hint = null)
        {
            Label = label;
            Value = value;
            Kind = kind;
            Hint = hint;
        }

        public string Label { get; }
        public decimal Value { get; }
        public ReportColumnKind Kind { get; }
        public string? Hint { get; }
    }

    /// <summary>
    /// نتيجة تقرير جدولي واحدة تخدم الشاشة والطباعة وExcel معًا،
    /// فلا تتباعد الأرقام بين العروض الثلاثة.
    /// </summary>
    public sealed class ReportTable
    {
        public string Title { get; set; } = "";
        public string? Subtitle { get; set; }
        public string? PeriodText { get; set; }
        public string? FilterText { get; set; }
        /// <summary>ملحوظة منهجية تظهر أسفل التقرير شاشةً وطباعةً وExcel.</summary>
        public string? Note { get; set; }
        public List<ReportColumn> Columns { get; set; } = new();
        public List<object?[]> Rows { get; set; } = new();
        /// <summary>صف الإجماليات (بنفس ترتيب الأعمدة) أو null عند عدم الحاجة.</summary>
        public object?[]? Totals { get; set; }
        public List<ReportSummaryCard> Summary { get; set; } = new();
    }

    /// <summary>فلتر موحد تمرره غلافة التقرير إلى خدمة التقرير.</summary>
    public sealed class ReportFilter
    {
        public DateTime? From { get; set; }
        public DateTime? To { get; set; }
        public int? WarehouseId { get; set; }
        public int? PartyId { get; set; }
        public int? ItemId { get; set; }
        public int? CategoryId { get; set; }
        public int? DepartmentId { get; set; }
        public int? CostCenterId { get; set; }
        public int? EmployeeId { get; set; }
        public int? Status { get; set; }
        public string? Search { get; set; }

        public void ValidatePeriod()
        {
            if (From.HasValue && To.HasValue && From.Value.Date > To.Value.Date)
                throw new ArgumentException("تاريخ بداية الفترة يجب ألا يتجاوز تاريخ نهايتها.");
        }

        public string PeriodText =>
            From.HasValue && To.HasValue ? $"الفترة: من {From.Value:yyyy-MM-dd} إلى {To.Value:yyyy-MM-dd}"
            : From.HasValue ? $"من {From.Value:yyyy-MM-dd}"
            : To.HasValue ? $"حتى {To.Value:yyyy-MM-dd}"
            : "كل الفترة";
    }

    public sealed class ReportCatalogEntry
    {
        public required string Code { get; init; }
        /// <summary>كود الصلاحية الفعلي؛ للتقارير المرتبطة بشاشة قائمة هو كود تلك الشاشة.</summary>
        public required string PermissionCode { get; init; }
        public required string Title { get; init; }
        public required string Description { get; init; }
        public required string Group { get; init; }
        public required string Route { get; init; }
        /// <summary>true لتقرير جديد له كود SCR_RPT_* يُسجَّل في SystemModules.</summary>
        public bool IsNewModule { get; init; } = true;
        /// <summary>تقرير تكلفة/هامش/رواتب — صلاحيته مستقلة ولا تُمنح إلا بقرار المالك.</summary>
        public bool IsRestricted { get; init; }
    }

    /// <summary>كتالوج وحدة التقارير — مصدر واحد لمركز التقارير والمسارات وسكربت التسجيل.</summary>
    public static class ReportCatalog
    {
        public const string ParentCode = "SCR_RPT";

        private static ReportCatalogEntry New(string code, string title, string description, string group, string slug, bool restricted = false) =>
            new() { Code = code, PermissionCode = code, Title = title, Description = description, Group = group, Route = $"/reports/{slug}", IsRestricted = restricted };

        private static ReportCatalogEntry Linked(string permissionCode, string title, string description, string group, string route) =>
            new() { Code = permissionCode, PermissionCode = permissionCode, Title = title, Description = description, Group = group, Route = route, IsNewModule = false };

        public static readonly IReadOnlyList<ReportCatalogEntry> All = new List<ReportCatalogEntry>
        {
            // المبيعات
            New("SCR_RPT_SALES_CUST", "مبيعات بالعميل", "مبيعات الفترة لكل عميل صافية بعد المرتجعات مع المسدد والمتبقي", "المبيعات", "sales-by-customer"),
            New("SCR_RPT_SALES_ITEM", "مبيعات بالصنف والتصنيف", "كمية وقيمة مبيعات كل صنف مع التكلفة والهامش الفعلي", "المبيعات", "sales-by-item", restricted: true),
            New("SCR_RPT_SALES_REP", "مبيعات بمندوب المبيعات", "مبيعات كل مندوب مقابل هدفه الشهري وعمولته التقديرية", "المبيعات", "sales-by-rep"),
            New("SCR_RPT_CUST_AGING", "أعمار ذمم العملاء", "المستحقات غير المسددة موزعة بحسب تأخرها عن الاستحقاق", "المبيعات", "customer-aging"),
            New("SCR_RPT_SALES_RET", "مرتجعات المبيعات", "مرتجعات الفترة بالعميل والسبب ونسبتها إلى المبيعات", "المبيعات", "sales-returns"),
            New("SCR_RPT_SALES_OPEN", "عروض وأوامر بيع مفتوحة", "عروض الأسعار السارية وأوامر البيع غير المكتملة", "المبيعات", "sales-open"),
            New("SCR_RPT_PENDING_DELIVERY", "تسليمات متبقية", "سطور أوامر البيع المتبقية للعملاء والمتاح منها الآن وجاهزيتها للتسليم", "المبيعات", "pending-deliveries"),

            // المشتريات
            New("SCR_RPT_PUR_SUP", "مشتريات بالمورد", "مشتريات الفترة لكل مورد صافية بعد مرتجعات الشراء مع المسدد والمتبقي", "المشتريات", "purchases-by-supplier"),
            New("SCR_RPT_PUR_ITEM", "مشتريات بالصنف وآخر سعر", "كمية وقيمة ومتوسط سعر شراء كل صنف وآخر سعر شراء له", "المشتريات", "purchases-by-item"),
            New("SCR_RPT_SUP_AGING", "أعمار ذمم الموردين", "المستحقات غير المسددة للموردين موزعة بحسب تأخرها عن الاستحقاق", "المشتريات", "supplier-aging"),
            New("SCR_RPT_PO_OPEN", "أوامر شراء واستلامات معلقة", "الكميات المتبقية على أوامر الشراء والاستلامات غير المفوترة", "المشتريات", "purchase-open"),
            New("SCR_RPT_PR_OPEN", "طلبات شراء معلقة", "طلبات الشراء غير المكتملة وكمياتها المتبقية", "المشتريات", "purchase-requests-open"),

            // المخزون
            Linked("SCR_STOCK", "أرصدة المخزون وقيمتها", "رصيد كل صنف بكل مخزن وقيمته بتنبيهات الحد الأدنى", "المخزون", "/stock"),
            Linked("SCR_TRANS", "بطاقة حركة صنف", "حركات صنف واحد ورصيده الجاري من شاشة حركات المخزون", "المخزون", "/stock-movements"),
            New("SCR_RPT_REORDER", "تحت حد الطلب", "الأصناف التي بلغ رصيدها حد إعادة الطلب أو الحد الأدنى", "المخزون", "reorder"),
            New("SCR_RPT_SLOW", "راكد الحركة", "أصناف لها رصيد ولم تتحرك منذ تسعين يومًا أو أكثر", "المخزون", "slow-moving"),
            New("SCR_RPT_EXPIRY", "قريب الانتهاء", "تشغيلات تنتهي صلاحيتها خلال ثلاثين يومًا أو انتهت", "المخزون", "near-expiry"),
            New("SCR_RPT_COUNT_VAR", "فروق الجرد", "فروق الجرد بالكمية والقيمة لكل عملية جرد", "المخزون", "count-variance"),

            // الإنتاج
            New("SCR_RPT_PROD_ORDERS", "أوامر الإنتاج", "أوامر الإنتاج بالحالة والمخطط والفعلي والتكلفة", "الإنتاج", "production-orders"),
            New("SCR_RPT_CONSUMPTION_VAR", "انحراف استهلاك الخامات", "المطلوب معياريًا مقابل المنصرف فعليًا وقيمة الانحراف", "الإنتاج", "consumption-variance", restricted: true),
            New("SCR_RPT_BATCH_COST", "تكلفة التشغيلة والمنتج", "تكلفة خامات وعمالة ومصروفات كل تشغيلة وتكلفة الوحدة الجيدة", "الإنتاج", "batch-cost", restricted: true),
            New("SCR_RPT_PROD_OUTPUT", "الإنتاج التام والهالك", "الإنتاج الجيد والمرفوض والهالك بالفترة والمنتج", "الإنتاج", "production-output"),
            New("SCR_RPT_MAT_ISSUE", "صرف الخامات", "أذون صرف الخامات بالفترة شاملة الصرف المستقل", "الإنتاج", "material-issues"),

            // الحسابات والخزينة
            Linked("SCR_TRIAL", "ميزان المراجعة", "أرصدة الحسابات وحركاتها في الفترة", "الحسابات والخزينة", "/trial-balance"),
            Linked("SCR_INCOME", "قائمة الدخل", "إيرادات وتكلفة ومصروفات السنة المالية وصافي النتيجة", "الحسابات والخزينة", "/income-statement"),
            Linked("SCR_BS", "الميزانية العمومية", "الأصول والالتزامات وحقوق الملكية بتاريخ محدد", "الحسابات والخزينة", "/balance-sheet"),
            Linked("SCR_LEDGER", "كشف حساب أستاذ", "حركات حساب واحد ورصيده الجاري", "الحسابات والخزينة", "/account-ledger"),
            New("SCR_RPT_CUST_STATEMENT", "كشف حساب عميل", "حركات عميل واحد المعتمدة ورصيده الجاري وأعمار ذمته مع الطباعة وExcel", "الحسابات والخزينة", "customer-statement"),
            New("SCR_RPT_SUP_STATEMENT", "كشف حساب مورد", "حركات مورد واحد المعتمدة ورصيده الجاري وأعمار ذمته مع الطباعة وExcel", "الحسابات والخزينة", "supplier-statement"),
            New("SCR_RPT_CUST_BAL", "أرصدة العملاء", "رصيد كل عميل وحد ائتمانه وتنبيه التجاوز", "الحسابات والخزينة", "customer-balances"),
            New("SCR_RPT_SUP_BAL", "أرصدة الموردين", "رصيد كل مورد وحد ائتمانه", "الحسابات والخزينة", "supplier-balances"),
            New("SCR_RPT_CASHFLOW", "حركة النقدية والبنوك", "الدخول والخروج والصافي لكل خزينة وحساب بنكي في الفترة", "الحسابات والخزينة", "cash-flow"),
            New("SCR_RPT_CHEQUES", "الشيكات", "الشيكات المستحقة والمرتدة والمحصلة بالحالة والاستحقاق", "الحسابات والخزينة", "cheques"),
            New("SCR_RPT_EXPENSES", "المصروفات بمركز التكلفة", "مصروفات الفترة موزعة على بنودها ومراكز تكلفتها", "الحسابات والخزينة", "expenses"),

            // الموارد البشرية
            New("SCR_RPT_PAYROLL", "ملخص الرواتب", "إجماليات الرواتب واستقطاعاتها وصافيها بالفترة والقسم", "الموارد البشرية", "payroll-summary", restricted: true),
            New("SCR_RPT_LOANS", "السلف والقروض القائمة", "قروض الموظفين القائمة وأقساطها المتأخرة", "الموارد البشرية", "loans"),
            New("SCR_RPT_ATTENDANCE", "الحضور الشهري", "أيام الحضور والغياب والتأخير والإضافي لكل موظف", "الموارد البشرية", "attendance"),
            New("SCR_RPT_LEAVES", "الإجازات وأرصدتها", "طلبات الإجازة بالفترة وأرصدة الإجازات المتبقية", "الموارد البشرية", "leaves"),
            New("SCR_RPT_PENALTIES", "الجزاءات والمكافآت", "جزاءات ومكافآت الفترة بالموظف والنوع", "الموارد البشرية", "penalties"),

            // تنفيذي
            New("SCR_RPT_EXEC", "لوحة القيادة التنفيذية", "مؤشرات ورسوم تنفيذية حية: مبيعات ومشتريات وسيولة وذمم وتنبيهات", "تنفيذي", "executive"),
            New("SCR_RPT_KPI", "لوحة المؤشرات التنفيذية", "مؤشرات الفترة ومقارنتها بالفترة السابقة في صفحة واحدة", "تنفيذي", "kpi"),
        };

        public static ReportCatalogEntry? Find(string code) =>
            All.FirstOrDefault(e => e.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>تنسيق قيم التقرير بحسب نوع العمود — موحد بين الشاشة والطباعة.</summary>
    public static class ReportFormat
    {
        public static string Value(object? value, ReportColumnKind kind)
        {
            if (value is null) return "—";
            // الأعداد (int/long) تظهر بلا كسور حتى في أعمدة المبالغ، كأصناف تحت الحد.
            if ((value is int || value is long) && kind is ReportColumnKind.Money or ReportColumnKind.Quantity)
                return Convert.ToInt64(value).ToString("#,##0");
            return kind switch
            {
                ReportColumnKind.Money => Convert.ToDecimal(value).ToString("#,##0.00"),
                ReportColumnKind.Quantity => Convert.ToDecimal(value).ToString("#,##0.###"),
                ReportColumnKind.Percent => Convert.ToDecimal(value).ToString("0.0") + "%",
                ReportColumnKind.Integer => Convert.ToInt64(value).ToString("#,##0"),
                ReportColumnKind.Date => value is DateTime dt ? dt.ToString("yyyy-MM-dd") : value.ToString() ?? "—",
                _ => value.ToString() ?? "—"
            };
        }

        public static bool IsNegative(object? value, ReportColumnKind kind) =>
            kind != ReportColumnKind.Text && kind != ReportColumnKind.Date
            && value is not null && Convert.ToDecimal(value) < 0;
    }
}
