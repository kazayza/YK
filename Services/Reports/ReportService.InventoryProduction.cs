using YKCoatings.Models;

namespace YKCoatings.Services
{
    /// <summary>
    /// المرحلة الثالثة: تقارير المخزون والإنتاج.
    /// الحالات موثقة من الكود القائم:
    /// الجرد: 1 مسودة، 2 قيد الجرد، 3 مكتمل، 4 معتمد، 5 ملغي (InventoryService.GetCountStatusName).
    /// أمر الإنتاج: 1 مسودة، 2 معتمد، 3 جاري التجهيز، 4 قيد التصنيع، 5 فحص الجودة، 6 مكتمل، 7 ملغي
    /// (ProductionOrderService، قائمة الأوامر).
    /// التشغيلة: 1 مسودة، 2 قيد التصنيع، 3 اكتمل التصنيع، 4 في فحص الجودة، 5 مقبول، 6 مرفوض
    /// (ProductionBatchService.GetBatchStatusName) — لا توجد حالة إلغاء للتشغيلات.
    /// إذن الصرف: 1 مسودة، 2 معتمد، 3 ملغي (MaterialIssueService، قائمة الأذون).
    /// </summary>
    public sealed partial class ReportService
    {
        private static string P3CountStatusName(int s) => s switch
        {
            1 => "مسودة", 2 => "قيد الجرد", 3 => "مكتمل", 4 => "معتمد", 5 => "ملغي",
            _ => "غير محدد"
        };

        private static string P3OrderStatusName(int s) => s switch
        {
            1 => "مسودة", 2 => "معتمد", 3 => "جاري التجهيز", 4 => "قيد التصنيع",
            5 => "فحص الجودة", 6 => "مكتمل", 7 => "ملغي", _ => "غير محدد"
        };

        private static string P3BatchStatusName(int s) => s switch
        {
            1 => "مسودة", 2 => "قيد التصنيع", 3 => "اكتمل التصنيع", 4 => "في فحص الجودة",
            5 => "مقبول", 6 => "مرفوض", _ => "غير محدد"
        };

        private static string P3TransactionTypeName(int? t) => t switch
        {
            1 => "استلام مشتريات", 2 => "صرف للإنتاج", 3 => "استلام من الإنتاج",
            4 => "صرف للبيع", 5 => "مرتجع مشتريات", 6 => "مرتجع مبيعات",
            7 => "تحويل صادر", 8 => "تحويل وارد", 9 => "تسوية زيادة",
            10 => "تسوية نقص", 11 => "هالك/تالف", null => "لا حركة مسجلة",
            _ => "حركة أخرى"
        };

        private static decimal P3Percent(decimal part, decimal whole) =>
            whole == 0 ? 0 : part / whole * 100m;

        // ============================================================
        // تحت حد الطلب
        // ============================================================
        private sealed class P3ReorderRow
        {
            public string? ItemCode { get; set; }
            public string? ItemName { get; set; }
            public string? CategoryName { get; set; }
            public string? UnitName { get; set; }
            public decimal CurrentQty { get; set; }
            public decimal ReservedQty { get; set; }
            public decimal AvailableQty { get; set; }
            public decimal MinStockLevel { get; set; }
            public decimal ReorderLevel { get; set; }
            public decimal MaxStockLevel { get; set; }
            public decimal Threshold { get; set; }
            public decimal AverageCost { get; set; }
        }

        public async Task<ReportTable> GetReorderAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_REORDER", "تحت حد الطلب");
            filter.ValidatePeriod();

            // بلا اختيار مخزن: إجمالي الصنف عبر كل المخازن.
            // باختيار مخزن: رصيد ذلك المخزن وحده مقابل حدود الصنف نفسها.
            var rows = await QueryAsync<P3ReorderRow>(@"
SELECT i.ItemCode, i.ItemNameAr AS ItemName, c.CategoryNameAr AS CategoryName,
       u.UnitNameAr AS UnitName,
       ISNULL(b.CurrentQty, 0) AS CurrentQty,
       ISNULL(b.ReservedQty, 0) AS ReservedQty,
       ISNULL(b.CurrentQty, 0) - ISNULL(b.ReservedQty, 0) AS AvailableQty,
       ISNULL(i.MinStockLevel, 0) AS MinStockLevel,
       ISNULL(i.ReorderLevel, 0) AS ReorderLevel,
       ISNULL(i.MaxStockLevel, 0) AS MaxStockLevel,
       CASE WHEN ISNULL(i.ReorderLevel,0) > ISNULL(i.MinStockLevel,0)
            THEN ISNULL(i.ReorderLevel,0) ELSE ISNULL(i.MinStockLevel,0) END AS Threshold,
       CASE WHEN ISNULL(b.CurrentQty,0) > 0 AND b.WeightedCost IS NOT NULL
            THEN b.WeightedCost / b.CurrentQty
            ELSE ISNULL(i.AverageCost, 0) END AS AverageCost
FROM dbo.Items i
LEFT JOIN dbo.ItemCategories c ON c.CategoryID = i.CategoryID
LEFT JOIN dbo.Units u ON u.UnitID = i.PrimaryUnitID
LEFT JOIN (
    SELECT ItemID,
           SUM(ISNULL(CurrentQty,0)) AS CurrentQty,
           SUM(ISNULL(ReservedQty,0)) AS ReservedQty,
           SUM(ISNULL(CurrentQty,0) * ISNULL(AverageCost,0)) AS WeightedCost
    FROM dbo.InventoryBalance
    WHERE (@WarehouseId IS NULL OR WarehouseID = @WarehouseId)
    GROUP BY ItemID
) b ON b.ItemID = i.ItemID
WHERE i.IsActive = 1
  AND (ISNULL(i.ReorderLevel,0) > 0 OR ISNULL(i.MinStockLevel,0) > 0)
  AND ISNULL(b.CurrentQty,0) - ISNULL(b.ReservedQty,0) <=
      CASE WHEN ISNULL(i.ReorderLevel,0) > ISNULL(i.MinStockLevel,0)
           THEN ISNULL(i.ReorderLevel,0) ELSE ISNULL(i.MinStockLevel,0) END
ORDER BY (CASE WHEN ISNULL(i.ReorderLevel,0) > ISNULL(i.MinStockLevel,0)
               THEN ISNULL(i.ReorderLevel,0) ELSE ISNULL(i.MinStockLevel,0) END)
         - (ISNULL(b.CurrentQty,0) - ISNULL(b.ReservedQty,0)) DESC, i.ItemNameAr",
                new { filter.WarehouseId });

            var noLimits = (await QueryAsync<int>(@"
SELECT COUNT(*) FROM dbo.Items
WHERE IsActive = 1 AND ISNULL(ReorderLevel,0) <= 0 AND ISNULL(MinStockLevel,0) <= 0",
                new { })).FirstOrDefault();

            decimal Shortage(P3ReorderRow r) => r.Threshold - r.AvailableQty;

            return Table("تحت حد الطلب", filter,
                "يظهر الصنف النشط الذي حُدد له حد إعادة طلب أو حد أدنى أكبر من صفر، وبلغ رصيده المتاح (الحالي ناقص المحجوز) الحد الأكبر منهما أو نزل عنه. " +
                "العجز = ذلك الحد ناقص المتاح، وقيمته بمتوسط تكلفة الرصيد. " +
                $"الأصناف النشطة التي لم تُحدد لها حدود أصلًا ({noLimits}) مستبعدة من التقرير، فيلزم تحديد حدودها من شاشة الأصناف لتشملها المتابعة. " +
                (filter.WarehouseId.HasValue
                    ? "الرصيد المعروض لمخزن واحد مختار، والحدود حدود الصنف نفسها لا حدود المخزن."
                    : "الرصيد المعروض إجمالي الصنف عبر كل المخازن."),
                new List<ReportColumn>
                {
                    new("كود الصنف"), new("الصنف", width: 36), new("التصنيف"), new("الوحدة"),
                    new("الرصيد الحالي", ReportColumnKind.Quantity),
                    new("المحجوز", ReportColumnKind.Quantity),
                    new("المتاح", ReportColumnKind.Quantity),
                    new("الحد الأدنى", ReportColumnKind.Quantity),
                    new("حد إعادة الطلب", ReportColumnKind.Quantity),
                    new("الحد الأقصى", ReportColumnKind.Quantity),
                    new("العجز حتى الحد", ReportColumnKind.Quantity),
                    new("متوسط التكلفة", ReportColumnKind.Money),
                    new("قيمة العجز", ReportColumnKind.Money)
                },
                rows.Select(r => new object?[]
                {
                    r.ItemCode, r.ItemName, r.CategoryName, r.UnitName,
                    r.CurrentQty, r.ReservedQty, r.AvailableQty,
                    r.MinStockLevel, r.ReorderLevel, r.MaxStockLevel,
                    Shortage(r), r.AverageCost, Shortage(r) * r.AverageCost
                }).ToList(),
                totals: new object?[]
                {
                    null, "الإجمالي", null, null,
                    rows.Sum(r => r.CurrentQty), rows.Sum(r => r.ReservedQty),
                    rows.Sum(r => r.AvailableQty), null, null, null,
                    rows.Sum(Shortage), null, rows.Sum(r => Shortage(r) * r.AverageCost)
                },
                summary: new List<ReportSummaryCard>
                {
                    new("أصناف تحت الحد", rows.Count, ReportColumnKind.Integer),
                    new("إجمالي قيمة العجز", rows.Sum(r => Shortage(r) * r.AverageCost),
                        hint: "بمتوسط التكلفة الحالي"),
                    new("أصناف نشطة بلا حدود", noLimits, ReportColumnKind.Integer,
                        hint: "مستبعدة من التقرير حتى تُحدد حدودها")
                },
                filterText: filter.WarehouseId.HasValue ? "مخزن واحد مختار" : "كل المخازن");
        }

        // ============================================================
        // راكد الحركة
        // ============================================================
        private sealed class P3SlowRow
        {
            public string? ItemCode { get; set; }
            public string? ItemName { get; set; }
            public string? CategoryName { get; set; }
            public string? WarehouseName { get; set; }
            public string? UnitName { get; set; }
            public decimal CurrentQty { get; set; }
            public decimal AverageCost { get; set; }
            public decimal StockValue { get; set; }
            public DateTime? LastMovementDate { get; set; }
            public int? LastTransactionType { get; set; }
            public int? DaysSince { get; set; }
        }

        public async Task<ReportTable> GetSlowMovingAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_SLOW", "راكد الحركة");
            filter.ValidatePeriod();

            var rows = await QueryAsync<P3SlowRow>(@"
SELECT i.ItemCode, i.ItemNameAr AS ItemName, c.CategoryNameAr AS CategoryName,
       w.WarehouseNameAr AS WarehouseName, u.UnitNameAr AS UnitName,
       b.CurrentQty, ISNULL(b.AverageCost,0) AS AverageCost,
       ISNULL(b.TotalValue, b.CurrentQty * ISNULL(b.AverageCost,0)) AS StockValue,
       eff.LastMovementDate, lt.TransactionType AS LastTransactionType,
       CASE WHEN eff.LastMovementDate IS NULL THEN NULL
            ELSE DATEDIFF(DAY, CAST(eff.LastMovementDate AS DATE), CAST(GETDATE() AS DATE)) END AS DaysSince
FROM dbo.InventoryBalance b
INNER JOIN dbo.Items i ON i.ItemID = b.ItemID AND i.IsActive = 1
INNER JOIN dbo.Warehouses w ON w.WarehouseID = b.WarehouseID
LEFT JOIN dbo.ItemCategories c ON c.CategoryID = i.CategoryID
LEFT JOIN dbo.Units u ON u.UnitID = i.PrimaryUnitID
OUTER APPLY (
    SELECT TOP 1 t.TransactionDate, t.TransactionType
    FROM dbo.InventoryTransactions t
    WHERE t.ItemID = b.ItemID AND t.WarehouseID = b.WarehouseID
    ORDER BY t.TransactionDate DESC, t.TransactionID DESC
) lt
CROSS APPLY (
    SELECT CASE
        WHEN b.LastMovementDate IS NULL THEN lt.TransactionDate
        WHEN lt.TransactionDate IS NULL THEN b.LastMovementDate
        WHEN b.LastMovementDate > lt.TransactionDate THEN b.LastMovementDate
        ELSE lt.TransactionDate END AS LastMovementDate
) eff
WHERE b.CurrentQty > 0
  AND (@WarehouseId IS NULL OR b.WarehouseID = @WarehouseId)
  AND (eff.LastMovementDate IS NULL
       OR CAST(eff.LastMovementDate AS DATE) < DATEADD(DAY, -90, CAST(GETDATE() AS DATE)))
ORDER BY ISNULL(b.TotalValue, b.CurrentQty * ISNULL(b.AverageCost,0)) DESC, i.ItemNameAr",
                new { filter.WarehouseId });

            return Table("راكد الحركة", filter,
                "التعريف المعتمد: رصيد قائم أكبر من صفر في مخزن، ولم تُسجل له حركة منذ تسعين يومًا أو أكثر، أو لا حركة مسجلة له أصلًا. " +
                "تاريخ آخر حركة هو الأحدث بين تاريخ آخر حركة في رصيد المخزون وآخر حركة مسجلة في حركات المخزون لذلك الصنف في ذلك المخزن، ونوعها من تلك الحركة الأخيرة. " +
                "القيمة بمتوسط تكلفة الرصيد في المخزن. الصف لكل صنف في كل مخزن على حدة.",
                new List<ReportColumn>
                {
                    new("كود الصنف"), new("الصنف", width: 36), new("التصنيف"), new("المخزن"),
                    new("الوحدة"), new("الكمية", ReportColumnKind.Quantity),
                    new("متوسط التكلفة", ReportColumnKind.Money),
                    new("قيمة الرصيد", ReportColumnKind.Money),
                    new("آخر حركة", ReportColumnKind.Date), new("نوع آخر حركة"),
                    new("أيام بلا حركة", ReportColumnKind.Integer)
                },
                rows.Select(r => new object?[]
                {
                    r.ItemCode, r.ItemName, r.CategoryName, r.WarehouseName, r.UnitName,
                    r.CurrentQty, r.AverageCost, r.StockValue,
                    r.LastMovementDate, P3TransactionTypeName(r.LastTransactionType), r.DaysSince
                }).ToList(),
                totals: new object?[]
                {
                    null, "الإجمالي", null, null, null,
                    rows.Sum(r => r.CurrentQty), null, rows.Sum(r => r.StockValue),
                    null, null, null
                },
                summary: new List<ReportSummaryCard>
                {
                    new("أرصدة راكدة", rows.Count, ReportColumnKind.Integer,
                        hint: "صنف في مخزن"),
                    new("قيمة الراكد", rows.Sum(r => r.StockValue)),
                    new("بلا أي حركة مسجلة", rows.Count(r => r.LastMovementDate is null),
                        ReportColumnKind.Integer)
                },
                filterText: filter.WarehouseId.HasValue ? "مخزن واحد مختار" : "كل المخازن");
        }

        // ============================================================
        // قريب الانتهاء
        // ============================================================
        private sealed class P3ExpiryRow
        {
            public string? ItemCode { get; set; }
            public string? ItemName { get; set; }
            public string? WarehouseName { get; set; }
            public string? BatchNumber { get; set; }
            public DateTime ExpiryDate { get; set; }
            public int DaysLeft { get; set; }
            public decimal CurrentQty { get; set; }
            public string? UnitName { get; set; }
            public decimal UnitCost { get; set; }
        }

        public async Task<ReportTable> GetNearExpiryAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_EXPIRY", "قريب الانتهاء");
            filter.ValidatePeriod();

            var rows = await QueryAsync<P3ExpiryRow>(@"
SELECT i.ItemCode, i.ItemNameAr AS ItemName, w.WarehouseNameAr AS WarehouseName,
       bb.BatchNumber, bb.ExpiryDate,
       DATEDIFF(DAY, CAST(GETDATE() AS DATE), bb.ExpiryDate) AS DaysLeft,
       bb.CurrentQty, u.UnitNameAr AS UnitName, ISNULL(bb.UnitCost,0) AS UnitCost
FROM dbo.InventoryBatchBalance bb
INNER JOIN dbo.Items i ON i.ItemID = bb.ItemID
INNER JOIN dbo.Warehouses w ON w.WarehouseID = bb.WarehouseID
LEFT JOIN dbo.Units u ON u.UnitID = i.PrimaryUnitID
WHERE bb.CurrentQty > 0
  AND bb.ExpiryDate IS NOT NULL
  AND bb.ExpiryDate <= DATEADD(DAY, 30, CAST(GETDATE() AS DATE))
  AND (@WarehouseId IS NULL OR bb.WarehouseID = @WarehouseId)
ORDER BY bb.ExpiryDate, i.ItemNameAr",
                new { filter.WarehouseId });

            var expired = rows.Where(r => r.DaysLeft < 0).ToList();
            var expiring = rows.Where(r => r.DaysLeft >= 0).ToList();

            return Table("قريب الانتهاء", filter,
                "تشغيلات لها رصيد قائم وتاريخ انتهاء مسجل، تنتهي خلال ثلاثين يومًا من اليوم أو انتهت بالفعل. " +
                "الأيام المتبقية سالبة للمنتهي. التشغيلات التي لم يُسجل لها تاريخ انتهاء لا تظهر، فيلزم تسجيله عند الاستلام لتشملها المتابعة. القيمة بتكلفة وحدة التشغيلة.",
                new List<ReportColumn>
                {
                    new("كود الصنف"), new("الصنف", width: 36), new("المخزن"), new("التشغيلة"),
                    new("تاريخ الانتهاء", ReportColumnKind.Date),
                    new("الأيام المتبقية", ReportColumnKind.Integer),
                    new("الكمية", ReportColumnKind.Quantity), new("الوحدة"),
                    new("تكلفة الوحدة", ReportColumnKind.Money),
                    new("القيمة", ReportColumnKind.Money)
                },
                rows.Select(r => new object?[]
                {
                    r.ItemCode, r.ItemName, r.WarehouseName, r.BatchNumber, r.ExpiryDate,
                    r.DaysLeft, r.CurrentQty, r.UnitName, r.UnitCost,
                    r.CurrentQty * r.UnitCost
                }).ToList(),
                totals: new object?[]
                {
                    null, "الإجمالي", null, null, null, null,
                    rows.Sum(r => r.CurrentQty), null, null,
                    rows.Sum(r => r.CurrentQty * r.UnitCost)
                },
                summary: new List<ReportSummaryCard>
                {
                    new("تشغيلات منتهية", expired.Count, ReportColumnKind.Integer),
                    new("قيمة المنتهي", expired.Sum(r => r.CurrentQty * r.UnitCost)),
                    new("تنتهي خلال 30 يومًا", expiring.Count, ReportColumnKind.Integer),
                    new("قيمتها", expiring.Sum(r => r.CurrentQty * r.UnitCost))
                },
                filterText: filter.WarehouseId.HasValue ? "مخزن واحد مختار" : "كل المخازن");
        }

        // ============================================================
        // فروق الجرد
        // ============================================================
        private sealed class P3CountVarRow
        {
            public string? CountNumber { get; set; }
            public DateTime CountDate { get; set; }
            public string? WarehouseName { get; set; }
            public int CountStatus { get; set; }
            public int Lines { get; set; }
            public int CountedLines { get; set; }
            public decimal VarianceQty { get; set; }
            public decimal VarianceValue { get; set; }
            public decimal AbsVarianceValue { get; set; }
            public string? CountedByName { get; set; }
        }

        public async Task<ReportTable> GetCountVarianceAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_COUNT_VAR", "فروق الجرد");
            filter.ValidatePeriod();

            // الفرق يحسب فقط للسطور التي أُدخلت كميتها الفعلية؛
            // العمود المحسوب في الجدول يعامل الخلو كصفر فيشوه فرق السطور غير المجردة.
            var rows = await QueryAsync<P3CountVarRow>(@"
SELECT sc.CountNumber, sc.CountDate, w.WarehouseNameAr AS WarehouseName, sc.CountStatus,
       COUNT(d.CountDetailID) AS Lines,
       SUM(CASE WHEN d.CountedQty IS NOT NULL THEN 1 ELSE 0 END) AS CountedLines,
       ISNULL(SUM(CASE WHEN d.CountedQty IS NOT NULL THEN d.Variance END), 0) AS VarianceQty,
       ISNULL(SUM(CASE WHEN d.CountedQty IS NOT NULL THEN d.VarianceValue END), 0) AS VarianceValue,
       ISNULL(SUM(CASE WHEN d.CountedQty IS NOT NULL THEN ABS(d.VarianceValue) END), 0) AS AbsVarianceValue,
       e.FullNameAr AS CountedByName
FROM dbo.StockCounts sc
INNER JOIN dbo.Warehouses w ON w.WarehouseID = sc.WarehouseID
LEFT JOIN dbo.Employees e ON e.EmployeeID = sc.CountedBy
LEFT JOIN dbo.StockCountDetails d ON d.CountID = sc.CountID
WHERE (@From IS NULL OR sc.CountDate >= @From)
  AND (@To IS NULL OR sc.CountDate < DATEADD(DAY, 1, @To))
  AND (@WarehouseId IS NULL OR sc.WarehouseID = @WarehouseId)
  AND (@Status IS NULL OR sc.CountStatus = @Status)
GROUP BY sc.CountID, sc.CountNumber, sc.CountDate, w.WarehouseNameAr,
         sc.CountStatus, e.FullNameAr
ORDER BY sc.CountDate DESC, sc.CountID DESC",
                new { filter.From, filter.To, filter.WarehouseId, filter.Status });

            var settled = rows.Where(r => r.CountStatus is 3 or 4).ToList();

            return Table("فروق الجرد", filter,
                "كل عمليات الجرد في الفترة بحالاتها، وفرق الكمية والقيمة من سطورها التي أُدخلت كميتها الفعلية فقط (الفرق = الفعلي ناقص الدفتري، موجب زيادة وسالب عجز). " +
                "الإجماليات وبطاقات الفروق للمكتمل والمعتمد فقط، لأن فروق المسودة وقيد الجرد والملغي لم تستقر بعد.",
                new List<ReportColumn>
                {
                    new("رقم الجرد"), new("التاريخ", ReportColumnKind.Date), new("المخزن"),
                    new("الحالة"), new("السطور", ReportColumnKind.Integer),
                    new("سطور مجردة", ReportColumnKind.Integer),
                    new("فرق الكمية", ReportColumnKind.Quantity),
                    new("قيمة الفرق", ReportColumnKind.Money),
                    new("القيمة المطلقة للفروق", ReportColumnKind.Money),
                    new("القائم بالجرد")
                },
                rows.Select(r => new object?[]
                {
                    r.CountNumber, r.CountDate, r.WarehouseName,
                    P3CountStatusName(r.CountStatus), r.Lines, r.CountedLines,
                    r.VarianceQty, r.VarianceValue, r.AbsVarianceValue, r.CountedByName
                }).ToList(),
                totals: new object?[]
                {
                    null, null, "إجمالي المكتمل والمعتمد", null,
                    settled.Sum(r => r.Lines), settled.Sum(r => r.CountedLines),
                    settled.Sum(r => r.VarianceQty), settled.Sum(r => r.VarianceValue),
                    settled.Sum(r => r.AbsVarianceValue), null
                },
                summary: new List<ReportSummaryCard>
                {
                    new("عمليات جرد في الفترة", rows.Count, ReportColumnKind.Integer),
                    new("مكتمل ومعتمد", settled.Count, ReportColumnKind.Integer),
                    new("صافي قيمة الفروق", settled.Sum(r => r.VarianceValue),
                        hint: "للمكتمل والمعتمد"),
                    new("القيمة المطلقة للفروق", settled.Sum(r => r.AbsVarianceValue),
                        hint: "حجم الفروق بلا مقاصة بين الزيادة والعجز")
                },
                filterText: filter.WarehouseId.HasValue ? "مخزن واحد مختار" : "كل المخازن");
        }

        // ============================================================
        // أوامر الإنتاج
        // ============================================================
        private sealed class P3ProdOrderRow
        {
            public string? OrderNumber { get; set; }
            public DateTime OrderDate { get; set; }
            public string? ItemCode { get; set; }
            public string? ItemName { get; set; }
            public int OrderStatus { get; set; }
            public decimal PlannedQty { get; set; }
            public decimal ActualQty { get; set; }
            public decimal WasteQty { get; set; }
            public string? UnitName { get; set; }
            public DateTime? PlannedStartDate { get; set; }
            public DateTime? PlannedEndDate { get; set; }
            public decimal EstimatedTotalCost { get; set; }
            public decimal ActualTotalCost { get; set; }
        }

        public async Task<ReportTable> GetProductionOrdersReportAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_PROD_ORDERS", "أوامر الإنتاج");
            filter.ValidatePeriod();

            var rows = await QueryAsync<P3ProdOrderRow>(@"
SELECT po.OrderNumber, po.OrderDate, i.ItemCode, i.ItemNameAr AS ItemName,
       po.OrderStatus, ISNULL(po.PlannedQty,0) AS PlannedQty,
       ISNULL(po.ActualQty,0) AS ActualQty, ISNULL(po.WasteQty,0) AS WasteQty,
       u.UnitNameAr AS UnitName, po.PlannedStartDate, po.PlannedEndDate,
       ISNULL(po.EstimatedTotalCost,0) AS EstimatedTotalCost,
       ISNULL(po.ActualTotalCost,0) AS ActualTotalCost
FROM dbo.ProductionOrders po
INNER JOIN dbo.Items i ON i.ItemID = po.ProductItemID
LEFT JOIN dbo.Units u ON u.UnitID = po.PlannedUnitID
WHERE (@From IS NULL OR po.OrderDate >= @From)
  AND (@To IS NULL OR po.OrderDate < DATEADD(DAY, 1, @To))
  AND (@Status IS NULL OR po.OrderStatus = @Status)
  AND (@WarehouseId IS NULL OR po.TargetWarehouseID = @WarehouseId)
ORDER BY po.OrderDate DESC, po.ProductionOrderID DESC",
                new { filter.From, filter.To, filter.Status, filter.WarehouseId });

            var active = rows.Where(r => r.OrderStatus != 7).ToList();

            return Table("أوامر الإنتاج", filter,
                "أوامر الإنتاج بتاريخ الأمر في الفترة وبحالاتها كلها. انحراف التكلفة = الفعلية ناقص المقدرة، ونسبته إلى المقدرة. " +
                "الإجماليات تستبعد الملغي. التكلفة الفعلية كما سُجلت على الأمر، وقد لا تكتمل إلا بإقفال تشغيلاته.",
                new List<ReportColumn>
                {
                    new("رقم الأمر"), new("تاريخ الأمر", ReportColumnKind.Date),
                    new("كود المنتج"), new("المنتج", width: 32), new("الحالة"),
                    new("الكمية المخططة", ReportColumnKind.Quantity),
                    new("الكمية الفعلية", ReportColumnKind.Quantity),
                    new("الهالك", ReportColumnKind.Quantity), new("الوحدة"),
                    new("بدء مخطط", ReportColumnKind.Date),
                    new("انتهاء مخطط", ReportColumnKind.Date),
                    new("التكلفة المقدرة", ReportColumnKind.Money),
                    new("التكلفة الفعلية", ReportColumnKind.Money),
                    new("انحراف التكلفة", ReportColumnKind.Money),
                    new("نسبة الانحراف", ReportColumnKind.Percent)
                },
                rows.Select(r => new object?[]
                {
                    r.OrderNumber, r.OrderDate, r.ItemCode, r.ItemName,
                    P3OrderStatusName(r.OrderStatus), r.PlannedQty, r.ActualQty,
                    r.WasteQty, r.UnitName, r.PlannedStartDate, r.PlannedEndDate,
                    r.EstimatedTotalCost, r.ActualTotalCost,
                    r.ActualTotalCost - r.EstimatedTotalCost,
                    P3Percent(r.ActualTotalCost - r.EstimatedTotalCost, r.EstimatedTotalCost)
                }).ToList(),
                totals: new object?[]
                {
                    null, null, null, "الإجمالي (دون الملغي)", null,
                    active.Sum(r => r.PlannedQty), active.Sum(r => r.ActualQty),
                    active.Sum(r => r.WasteQty), null, null, null,
                    active.Sum(r => r.EstimatedTotalCost), active.Sum(r => r.ActualTotalCost),
                    active.Sum(r => r.ActualTotalCost - r.EstimatedTotalCost),
                    P3Percent(active.Sum(r => r.ActualTotalCost - r.EstimatedTotalCost),
                              active.Sum(r => r.EstimatedTotalCost))
                },
                summary: new List<ReportSummaryCard>
                {
                    new("أوامر في الفترة", rows.Count, ReportColumnKind.Integer),
                    new("مكتمل", rows.Count(r => r.OrderStatus == 6), ReportColumnKind.Integer),
                    new("قيد التنفيذ", rows.Count(r => r.OrderStatus is 3 or 4 or 5),
                        ReportColumnKind.Integer, hint: "تجهيز أو تصنيع أو فحص جودة"),
                    new("ملغي", rows.Count(r => r.OrderStatus == 7), ReportColumnKind.Integer),
                    new("انحراف التكلفة", active.Sum(r => r.ActualTotalCost - r.EstimatedTotalCost),
                        hint: "دون الملغي")
                },
                filterText: filter.WarehouseId.HasValue ? "مخزن منتج تام واحد مختار" : null);
        }

        // ============================================================
        // انحراف استهلاك الخامات (مقيد)
        // ============================================================
        private sealed class P3ConsumptionRow
        {
            public string? ItemCode { get; set; }
            public string? ItemName { get; set; }
            public string? CategoryName { get; set; }
            public string? UnitName { get; set; }
            public int Orders { get; set; }
            public decimal RequiredQty { get; set; }
            public decimal IssuedQty { get; set; }
            public decimal ReturnedQty { get; set; }
            public decimal ConsumedQty { get; set; }
            public decimal VarianceValue { get; set; }
            public decimal WeightedUnitCost { get; set; }
        }

        public async Task<ReportTable> GetConsumptionVarianceAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_CONSUMPTION_VAR", "انحراف استهلاك الخامات");
            filter.ValidatePeriod();

            var rows = await QueryAsync<P3ConsumptionRow>(@"
SELECT i.ItemCode, i.ItemNameAr AS ItemName, c.CategoryNameAr AS CategoryName,
       u.UnitNameAr AS UnitName,
       COUNT(DISTINCT m.ProductionOrderID) AS Orders,
       SUM(ISNULL(m.RequiredQty,0)) AS RequiredQty,
       SUM(ISNULL(m.IssuedQty,0)) AS IssuedQty,
       SUM(ISNULL(m.ReturnedQty,0)) AS ReturnedQty,
       SUM(ISNULL(m.ConsumedQty,0)) AS ConsumedQty,
       SUM((ISNULL(m.ConsumedQty,0) - ISNULL(m.RequiredQty,0)) * ISNULL(m.UnitCost,0)) AS VarianceValue,
       CASE WHEN SUM(ISNULL(m.RequiredQty,0)) > 0
            THEN SUM(ISNULL(m.RequiredQty,0) * ISNULL(m.UnitCost,0)) / SUM(ISNULL(m.RequiredQty,0))
            ELSE AVG(ISNULL(m.UnitCost,0)) END AS WeightedUnitCost
FROM dbo.ProductionOrderMaterials m
INNER JOIN dbo.ProductionOrders po ON po.ProductionOrderID = m.ProductionOrderID
INNER JOIN dbo.Items i ON i.ItemID = m.ItemID
LEFT JOIN dbo.ItemCategories c ON c.CategoryID = i.CategoryID
LEFT JOIN dbo.Units u ON u.UnitID = m.UnitID
WHERE po.OrderStatus <> 7
  AND (@From IS NULL OR po.OrderDate >= @From)
  AND (@To IS NULL OR po.OrderDate < DATEADD(DAY, 1, @To))
GROUP BY i.ItemID, i.ItemCode, i.ItemNameAr, c.CategoryNameAr, u.UnitNameAr
ORDER BY ABS(SUM((ISNULL(m.ConsumedQty,0) - ISNULL(m.RequiredQty,0)) * ISNULL(m.UnitCost,0))) DESC",
                new { filter.From, filter.To });

            return Table("انحراف استهلاك الخامات", filter,
                "مجمع بالخامة عبر أوامر الإنتاج غير الملغية بتاريخ الأمر في الفترة. المستهلك = المنصرف ناقص المرتجع، والانحراف = المستهلك ناقص المطلوب معياريًا " +
                "(موجب استهلاك زائد وسالب وفر)، وقيمته محسوبة سطرًا سطرًا بتكلفة وحدة كل سطر، ومتوسط تكلفة الوحدة مرجح بالمطلوب. " +
                "جودة النتيجة رهينة اكتمال تسجيل الصرف والمرتجع على الأوامر؛ أمر لم يُصرف له بعد يظهر انحرافه سالبًا بكامل المطلوب.",
                new List<ReportColumn>
                {
                    new("كود الخامة"), new("الخامة", width: 36), new("التصنيف"), new("الوحدة"),
                    new("أوامر", ReportColumnKind.Integer),
                    new("المطلوب", ReportColumnKind.Quantity),
                    new("المنصرف", ReportColumnKind.Quantity),
                    new("المرتجع", ReportColumnKind.Quantity),
                    new("المستهلك", ReportColumnKind.Quantity),
                    new("انحراف الكمية", ReportColumnKind.Quantity),
                    new("نسبة الانحراف", ReportColumnKind.Percent),
                    new("متوسط تكلفة الوحدة", ReportColumnKind.Money),
                    new("قيمة الانحراف", ReportColumnKind.Money)
                },
                rows.Select(r => new object?[]
                {
                    r.ItemCode, r.ItemName, r.CategoryName, r.UnitName, r.Orders,
                    r.RequiredQty, r.IssuedQty, r.ReturnedQty, r.ConsumedQty,
                    r.ConsumedQty - r.RequiredQty,
                    P3Percent(r.ConsumedQty - r.RequiredQty, r.RequiredQty),
                    r.WeightedUnitCost, r.VarianceValue
                }).ToList(),
                totals: new object?[]
                {
                    null, "الإجمالي", null, null, null,
                    rows.Sum(r => r.RequiredQty), rows.Sum(r => r.IssuedQty),
                    rows.Sum(r => r.ReturnedQty), rows.Sum(r => r.ConsumedQty),
                    rows.Sum(r => r.ConsumedQty - r.RequiredQty), null, null,
                    rows.Sum(r => r.VarianceValue)
                },
                summary: new List<ReportSummaryCard>
                {
                    new("خامات", rows.Count, ReportColumnKind.Integer),
                    new("صافي قيمة الانحراف", rows.Sum(r => r.VarianceValue),
                        hint: "موجب زائد وسالب وفر"),
                    new("قيمة الاستهلاك الزائد",
                        rows.Where(r => r.VarianceValue > 0).Sum(r => r.VarianceValue)),
                    new("قيمة الوفر",
                        rows.Where(r => r.VarianceValue < 0).Sum(r => r.VarianceValue))
                });
        }

        // ============================================================
        // تكلفة التشغيلة والمنتج (مقيد)
        // ============================================================
        private sealed class P3BatchCostRow
        {
            public string? BatchNumber { get; set; }
            public DateTime BatchDate { get; set; }
            public string? OrderNumber { get; set; }
            public string? ItemCode { get; set; }
            public string? ItemName { get; set; }
            public int BatchStatus { get; set; }
            public decimal ProducedQty { get; set; }
            public decimal GoodQty { get; set; }
            public decimal RejectedQty { get; set; }
            public decimal WasteQty { get; set; }
            public decimal SampleQty { get; set; }
            public string? UnitName { get; set; }
            public decimal MaterialCost { get; set; }
            public decimal LaborCost { get; set; }
            public decimal OverheadCost { get; set; }
            public decimal TotalCost { get; set; }
        }

        public async Task<ReportTable> GetBatchCostAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_BATCH_COST", "تكلفة التشغيلة والمنتج");
            filter.ValidatePeriod();

            // لا حالة إلغاء للتشغيلات؛ الافتراضي يستبعد المسودة لأن تكلفتها لم تستقر،
            // واختيار حالة بعينها يعرضها وحدها ولو كانت مسودة.
            var rows = await QueryAsync<P3BatchCostRow>(@"
SELECT b.BatchNumber, b.BatchDate, po.OrderNumber, i.ItemCode,
       i.ItemNameAr AS ItemName, b.BatchStatus,
       ISNULL(b.ProducedQty,0) AS ProducedQty, ISNULL(b.GoodQty,0) AS GoodQty,
       ISNULL(b.RejectedQty,0) AS RejectedQty, ISNULL(b.WasteQty,0) AS WasteQty,
       ISNULL(b.SampleQty,0) AS SampleQty, u.UnitNameAr AS UnitName,
       ISNULL(b.MaterialCost,0) AS MaterialCost, ISNULL(b.LaborCost,0) AS LaborCost,
       ISNULL(b.OverheadCost,0) AS OverheadCost, ISNULL(b.TotalCost,0) AS TotalCost
FROM dbo.ProductionBatches b
INNER JOIN dbo.Items i ON i.ItemID = b.ProductItemID
LEFT JOIN dbo.ProductionOrders po ON po.ProductionOrderID = b.ProductionOrderID
LEFT JOIN dbo.Units u ON u.UnitID = b.UnitID
WHERE (@From IS NULL OR b.BatchDate >= @From)
  AND (@To IS NULL OR b.BatchDate < DATEADD(DAY, 1, @To))
  AND ((@Status IS NOT NULL AND b.BatchStatus = @Status)
       OR (@Status IS NULL AND b.BatchStatus <> 1))
  AND (@WarehouseId IS NULL OR b.TargetWarehouseID = @WarehouseId)
ORDER BY b.BatchDate DESC, b.BatchID DESC",
                new { filter.From, filter.To, filter.Status, filter.WarehouseId });

            var totalGood = rows.Sum(r => r.GoodQty);
            var totalCost = rows.Sum(r => r.TotalCost);

            return Table("تكلفة التشغيلة والمنتج", filter,
                "تشغيلات الإنتاج بتاريخ التشغيلة في الفترة. تكلفة الوحدة الجيدة = إجمالي تكلفة التشغيلة مقسومًا على الكمية الجيدة وحدها، " +
                "فتتحمل الجيدة تكلفة المرفوض والهالك. الافتراضي يستبعد التشغيلات المسودة لأن تكلفتها لم تستقر، واختيار حالة بعينها يعرضها وحدها. " +
                "لا توجد حالة إلغاء للتشغيلات في النظام.",
                new List<ReportColumn>
                {
                    new("رقم التشغيلة"), new("التاريخ", ReportColumnKind.Date),
                    new("أمر الإنتاج"), new("كود المنتج"), new("المنتج", width: 32),
                    new("الحالة"),
                    new("الكمية المنتجة", ReportColumnKind.Quantity),
                    new("الجيد", ReportColumnKind.Quantity),
                    new("المرفوض", ReportColumnKind.Quantity),
                    new("الهالك", ReportColumnKind.Quantity),
                    new("العينات", ReportColumnKind.Quantity), new("الوحدة"),
                    new("تكلفة الخامات", ReportColumnKind.Money),
                    new("تكلفة العمالة", ReportColumnKind.Money),
                    new("المصروفات غير المباشرة", ReportColumnKind.Money),
                    new("إجمالي التكلفة", ReportColumnKind.Money),
                    new("تكلفة الوحدة الجيدة", ReportColumnKind.Money)
                },
                rows.Select(r => new object?[]
                {
                    r.BatchNumber, r.BatchDate, r.OrderNumber, r.ItemCode, r.ItemName,
                    P3BatchStatusName(r.BatchStatus), r.ProducedQty, r.GoodQty,
                    r.RejectedQty, r.WasteQty, r.SampleQty, r.UnitName,
                    r.MaterialCost, r.LaborCost, r.OverheadCost, r.TotalCost,
                    r.GoodQty > 0 ? r.TotalCost / r.GoodQty : (decimal?)null
                }).ToList(),
                totals: new object?[]
                {
                    null, null, null, null, "الإجمالي", null,
                    rows.Sum(r => r.ProducedQty), totalGood,
                    rows.Sum(r => r.RejectedQty), rows.Sum(r => r.WasteQty),
                    rows.Sum(r => r.SampleQty), null,
                    rows.Sum(r => r.MaterialCost), rows.Sum(r => r.LaborCost),
                    rows.Sum(r => r.OverheadCost), totalCost,
                    totalGood > 0 ? totalCost / totalGood : (decimal?)null
                },
                summary: new List<ReportSummaryCard>
                {
                    new("تشغيلات", rows.Count, ReportColumnKind.Integer),
                    new("إجمالي التكلفة", totalCost),
                    new("الكمية الجيدة", totalGood, ReportColumnKind.Quantity),
                    new("متوسط تكلفة الوحدة الجيدة",
                        totalGood > 0 ? totalCost / totalGood : 0,
                        hint: "إجمالي التكلفة على إجمالي الجيد، عبر منتجات مختلفة")
                },
                filterText: filter.WarehouseId.HasValue ? "مخزن منتج تام واحد مختار" : null);
        }

        // ============================================================
        // الإنتاج التام والهالك
        // ============================================================
        private sealed class P3ProdOutputRow
        {
            public string? ItemCode { get; set; }
            public string? ItemName { get; set; }
            public string? CategoryName { get; set; }
            public string? UnitName { get; set; }
            public int Batches { get; set; }
            public decimal ProducedQty { get; set; }
            public decimal GoodQty { get; set; }
            public decimal RejectedQty { get; set; }
            public decimal WasteQty { get; set; }
            public decimal SampleQty { get; set; }
        }

        public async Task<ReportTable> GetProductionOutputAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_PROD_OUTPUT", "الإنتاج التام والهالك");
            filter.ValidatePeriod();

            var rows = await QueryAsync<P3ProdOutputRow>(@"
SELECT i.ItemCode, i.ItemNameAr AS ItemName, c.CategoryNameAr AS CategoryName,
       u.UnitNameAr AS UnitName, COUNT(*) AS Batches,
       SUM(ISNULL(b.ProducedQty,0)) AS ProducedQty,
       SUM(ISNULL(b.GoodQty,0)) AS GoodQty,
       SUM(ISNULL(b.RejectedQty,0)) AS RejectedQty,
       SUM(ISNULL(b.WasteQty,0)) AS WasteQty,
       SUM(ISNULL(b.SampleQty,0)) AS SampleQty
FROM dbo.ProductionBatches b
INNER JOIN dbo.Items i ON i.ItemID = b.ProductItemID
LEFT JOIN dbo.ItemCategories c ON c.CategoryID = i.CategoryID
LEFT JOIN dbo.Units u ON u.UnitID = b.UnitID
WHERE b.BatchStatus <> 1
  AND (@From IS NULL OR b.BatchDate >= @From)
  AND (@To IS NULL OR b.BatchDate < DATEADD(DAY, 1, @To))
  AND (@WarehouseId IS NULL OR b.TargetWarehouseID = @WarehouseId)
GROUP BY i.ItemID, i.ItemCode, i.ItemNameAr, c.CategoryNameAr, u.UnitNameAr
ORDER BY SUM(ISNULL(b.GoodQty,0)) DESC",
                new { filter.From, filter.To, filter.WarehouseId });

            var produced = rows.Sum(r => r.ProducedQty);

            return Table("الإنتاج التام والهالك", filter,
                "مجمع بالمنتج من تشغيلات الإنتاج بتاريخ التشغيلة في الفترة، دون التشغيلات المسودة. " +
                "نسبة الهالك ونسبة المرفوض إلى الكمية المنتجة كما سُجلت على التشغيلات.",
                new List<ReportColumn>
                {
                    new("كود المنتج"), new("المنتج", width: 36), new("التصنيف"), new("الوحدة"),
                    new("تشغيلات", ReportColumnKind.Integer),
                    new("الكمية المنتجة", ReportColumnKind.Quantity),
                    new("الجيد", ReportColumnKind.Quantity),
                    new("المرفوض", ReportColumnKind.Quantity),
                    new("الهالك", ReportColumnKind.Quantity),
                    new("العينات", ReportColumnKind.Quantity),
                    new("نسبة الهالك", ReportColumnKind.Percent),
                    new("نسبة المرفوض", ReportColumnKind.Percent)
                },
                rows.Select(r => new object?[]
                {
                    r.ItemCode, r.ItemName, r.CategoryName, r.UnitName, r.Batches,
                    r.ProducedQty, r.GoodQty, r.RejectedQty, r.WasteQty, r.SampleQty,
                    P3Percent(r.WasteQty, r.ProducedQty),
                    P3Percent(r.RejectedQty, r.ProducedQty)
                }).ToList(),
                totals: new object?[]
                {
                    null, "الإجمالي", null, null, rows.Sum(r => r.Batches),
                    produced, rows.Sum(r => r.GoodQty), rows.Sum(r => r.RejectedQty),
                    rows.Sum(r => r.WasteQty), rows.Sum(r => r.SampleQty),
                    P3Percent(rows.Sum(r => r.WasteQty), produced),
                    P3Percent(rows.Sum(r => r.RejectedQty), produced)
                },
                summary: new List<ReportSummaryCard>
                {
                    new("تشغيلات", rows.Sum(r => r.Batches), ReportColumnKind.Integer),
                    new("الكمية الجيدة", rows.Sum(r => r.GoodQty), ReportColumnKind.Quantity),
                    new("الهالك", rows.Sum(r => r.WasteQty), ReportColumnKind.Quantity),
                    new("نسبة الهالك العامة",
                        P3Percent(rows.Sum(r => r.WasteQty), produced),
                        ReportColumnKind.Percent, hint: "إلى إجمالي المنتج عبر منتجات مختلفة")
                },
                filterText: filter.WarehouseId.HasValue ? "مخزن منتج تام واحد مختار" : null);
        }

        // ============================================================
        // صرف الخامات
        // ============================================================
        private sealed class P3MatIssueRow
        {
            public string? IssueNumber { get; set; }
            public DateTime IssueDate { get; set; }
            public int? ProductionOrderID { get; set; }
            public string? OrderNumber { get; set; }
            public string? WarehouseName { get; set; }
            public int Lines { get; set; }
            public decimal TotalQty { get; set; }
            public decimal TotalCost { get; set; }
            public string? IssuedByName { get; set; }
        }

        public async Task<ReportTable> GetMaterialIssuesReportAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_MAT_ISSUE", "صرف الخامات");
            filter.ValidatePeriod();

            // استعلام مباشر على جدولي الأذون والسطور؛ لا يُستخدم عرض التقرير الجاهز
            // لأنه يسقط الصرف المستقل غير المرتبط بأمر إنتاج.
            // فلتر النوع يمرر في Status: 1 مرتبط بأمر إنتاج، 2 مستقل.
            var rows = await QueryAsync<P3MatIssueRow>(@"
SELECT n.IssueNumber, n.IssueDate, n.ProductionOrderID, po.OrderNumber,
       w.WarehouseNameAr AS WarehouseName,
       COUNT(d.IssueDetailID) AS Lines,
       ISNULL(SUM(ISNULL(d.IssuedQty,0)), 0) AS TotalQty,
       ISNULL(SUM(ISNULL(d.IssuedQty,0) * ISNULL(d.UnitCost,0)), 0) AS TotalCost,
       e.FullNameAr AS IssuedByName
FROM dbo.MaterialIssueNotes n
INNER JOIN dbo.Warehouses w ON w.WarehouseID = n.WarehouseID
LEFT JOIN dbo.ProductionOrders po ON po.ProductionOrderID = n.ProductionOrderID
LEFT JOIN dbo.Employees e ON e.EmployeeID = n.IssuedBy
LEFT JOIN dbo.MaterialIssueDetails d ON d.IssueID = n.IssueID
WHERE n.IssueStatus = 2
  AND (@From IS NULL OR n.IssueDate >= @From)
  AND (@To IS NULL OR n.IssueDate < DATEADD(DAY, 1, @To))
  AND (@WarehouseId IS NULL OR n.WarehouseID = @WarehouseId)
  AND (@Status IS NULL
       OR (@Status = 1 AND n.ProductionOrderID IS NOT NULL)
       OR (@Status = 2 AND n.ProductionOrderID IS NULL))
GROUP BY n.IssueID, n.IssueNumber, n.IssueDate, n.ProductionOrderID,
         po.OrderNumber, w.WarehouseNameAr, e.FullNameAr
ORDER BY n.IssueDate DESC, n.IssueID DESC",
                new { filter.From, filter.To, filter.WarehouseId, filter.Status });

            var standalone = rows.Where(r => r.ProductionOrderID is null).ToList();
            var linked = rows.Where(r => r.ProductionOrderID is not null).ToList();

            return Table("صرف الخامات", filter,
                "أذون صرف الخامات المعتمدة فقط بتاريخ الإذن في الفترة، شاملة الصرف المستقل غير المرتبط بأمر إنتاج. " +
                "تكلفة الإذن مجموع كمية كل سطر في تكلفة وحدته كما سُجلت عند الصرف. المسودة والملغي مستبعدان.",
                new List<ReportColumn>
                {
                    new("رقم الإذن"), new("التاريخ", ReportColumnKind.Date), new("النوع"),
                    new("أمر الإنتاج"), new("المخزن"),
                    new("السطور", ReportColumnKind.Integer),
                    new("إجمالي الكمية", ReportColumnKind.Quantity),
                    new("إجمالي التكلفة", ReportColumnKind.Money),
                    new("صرف بواسطة")
                },
                rows.Select(r => new object?[]
                {
                    r.IssueNumber, r.IssueDate,
                    r.ProductionOrderID is null ? "مستقل" : "مرتبط بأمر إنتاج",
                    r.OrderNumber, r.WarehouseName, r.Lines, r.TotalQty,
                    r.TotalCost, r.IssuedByName
                }).ToList(),
                totals: new object?[]
                {
                    null, null, null, null, "الإجمالي",
                    rows.Sum(r => r.Lines), rows.Sum(r => r.TotalQty),
                    rows.Sum(r => r.TotalCost), null
                },
                summary: new List<ReportSummaryCard>
                {
                    new("أذون معتمدة", rows.Count, ReportColumnKind.Integer),
                    new("إجمالي تكلفة الصرف", rows.Sum(r => r.TotalCost)),
                    new("صرف مرتبط بأوامر", linked.Sum(r => r.TotalCost),
                        hint: $"{linked.Count} إذن"),
                    new("صرف مستقل", standalone.Sum(r => r.TotalCost),
                        hint: $"{standalone.Count} إذن")
                },
                filterText: filter.WarehouseId.HasValue ? "مخزن واحد مختار" : "كل المخازن");
        }
    }
}
