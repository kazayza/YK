using YKCoatings.Models;

namespace YKCoatings.Services
{
    /// <summary>
    /// تقارير المبيعات والمشتريات وأعمار الذمم (المرحلة الثانية).
    /// قواعد الدقة المعتمدة في كل تقرير هنا:
    /// - المستندات المعتمدة فقط: فواتير المبيعات بحالة (3،4،5)، فواتير المشتريات
    ///   بحالة (3،4،5،6)، ومرتجعات البيع والشراء بحالة (3) — كما في
    ///   PartyStatementService.
    /// - تقارير القيمة بالفترة بالعملة المحلية: المبلغ × سعر الصرف المسجل على
    ///   المستند عند وجوده (اتفاقية رسم لوحة المتابعة في DashboardService).
    ///   المرتجعات لا تحمل سعر صرف مسجلًا فتُحتسب كما هي.
    /// - أعمار الذمم بالمتبقي الخام على الفاتورة (الإجمالي − المسدد) دون تحويل
    ///   عملة، مطابقةً لنموذج أرصدة النظام وكشوف الأطراف.
    /// </summary>
    public sealed partial class ReportService
    {
        // سعر الصرف الفعلي لمستند: المسجل إن كان موجبًا وإلا 1.
        private const string FxSi = "CASE WHEN ISNULL(si.ExchangeRate, 0) > 0 THEN si.ExchangeRate ELSE 1 END";
        private const string FxPi = "CASE WHEN ISNULL(pi.ExchangeRate, 0) > 0 THEN pi.ExchangeRate ELSE 1 END";
        private const string FxSq = "CASE WHEN ISNULL(sq.ExchangeRate, 0) > 0 THEN sq.ExchangeRate ELSE 1 END";
        private const string FxSo = "CASE WHEN ISNULL(so.ExchangeRate, 0) > 0 THEN so.ExchangeRate ELSE 1 END";
        private const string FxPo = "CASE WHEN ISNULL(po.ExchangeRate, 0) > 0 THEN po.ExchangeRate ELSE 1 END";

        private static string PeriodPredicate(string dateColumn) =>
            $"(@From IS NULL OR {dateColumn} >= @From) AND (@To IS NULL OR {dateColumn} < DATEADD(DAY, 1, @To))";

        private async Task<string?> WarehouseFilterTextAsync(int? warehouseId)
        {
            if (!warehouseId.HasValue) return null;
            var names = await QueryAsync<string?>(
                "SELECT WarehouseNameAr FROM dbo.Warehouses WHERE WarehouseID = @Id",
                new { Id = warehouseId.Value });
            var name = names.FirstOrDefault();
            return string.IsNullOrWhiteSpace(name) ? null : $"المخزن: {name}";
        }

        private async Task<string?> CategoryFilterTextAsync(int? categoryId)
        {
            if (!categoryId.HasValue) return null;
            var names = await QueryAsync<string?>(
                "SELECT CategoryNameAr FROM dbo.ItemCategories WHERE CategoryID = @Id",
                new { Id = categoryId.Value });
            var name = names.FirstOrDefault();
            return string.IsNullOrWhiteSpace(name) ? null : $"التصنيف: {name}";
        }

        private static string? JoinFilterText(params string?[] parts)
        {
            var present = parts.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
            return present.Count == 0 ? null : string.Join(" — ", present);
        }

        private static decimal? PercentOf(decimal part, decimal whole) =>
            whole == 0 ? null : part / whole * 100m;

        // ================================================================
        // المبيعات
        // ================================================================

        public async Task<ReportTable> GetSalesByCustomerAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_SALES_CUST", "مبيعات بالعميل");
            filter.ValidatePeriod();

            var rows = await QueryAsync<SpPartySalesRow>(
                $@"WITH Inv AS
                   (
                       SELECT si.CustomerID, COUNT(*) AS InvoiceCount,
                              SUM(ISNULL(si.TotalAmount, 0) * {FxSi}) AS Gross,
                              SUM(ISNULL(si.PaidAmount, 0) * {FxSi}) AS Paid,
                              SUM((ISNULL(si.TotalAmount, 0) - ISNULL(si.PaidAmount, 0)) * {FxSi}) AS Remaining
                       FROM dbo.SalesInvoices si
                       WHERE si.InvoiceStatus IN (3, 4, 5)
                         AND {PeriodPredicate("si.InvoiceDate")}
                         AND (@WarehouseId IS NULL OR si.WarehouseID = @WarehouseId)
                       GROUP BY si.CustomerID
                   ),
                   Ret AS
                   (
                       SELECT sr.CustomerID, SUM(ISNULL(sr.TotalAmount, 0)) AS Returns
                       FROM dbo.SalesReturns sr
                       WHERE sr.ReturnStatus = 3
                         AND {PeriodPredicate("sr.ReturnDate")}
                         AND (@WarehouseId IS NULL OR sr.WarehouseID = @WarehouseId)
                       GROUP BY sr.CustomerID
                   )
                   SELECT c.CustomerCode AS Code, c.CustomerNameAr AS Name,
                          ISNULL(i.InvoiceCount, 0) AS InvoiceCount,
                          ISNULL(i.Gross, 0) AS Gross, ISNULL(r.Returns, 0) AS Returns,
                          ISNULL(i.Paid, 0) AS Paid, ISNULL(i.Remaining, 0) AS Remaining
                   FROM dbo.Customers c
                   LEFT JOIN Inv i ON i.CustomerID = c.CustomerID
                   LEFT JOIN Ret r ON r.CustomerID = c.CustomerID
                   WHERE i.CustomerID IS NOT NULL OR r.CustomerID IS NOT NULL
                   ORDER BY ISNULL(i.Gross, 0) - ISNULL(r.Returns, 0) DESC, c.CustomerNameAr",
                new { From = filter.From?.Date, To = filter.To?.Date, WarehouseId = filter.WarehouseId });

            return Table("مبيعات بالعميل", filter,
                "فواتير المبيعات المعتمدة ومرتجعاتها المعتمدة في الفترة، بالعملة المحلية بسعر صرف الفاتورة المسجل. " +
                "المسدد والمتبقي يخصان فواتير الفترة وحدها لا رصيد العميل الكلي، والمرتجع لا يحمل سعر صرف مسجلًا فيُحتسب كما هو.",
                new List<ReportColumn>
                {
                    new("كود العميل"), new("العميل", width: 36),
                    new("عدد الفواتير", ReportColumnKind.Integer),
                    new("إجمالي المبيعات", ReportColumnKind.Money),
                    new("المرتجعات", ReportColumnKind.Money),
                    new("صافي المبيعات", ReportColumnKind.Money),
                    new("المسدد من فواتير الفترة", ReportColumnKind.Money),
                    new("المتبقي على فواتير الفترة", ReportColumnKind.Money)
                },
                rows.Select(r => new object?[]
                {
                    r.Code, r.Name, r.InvoiceCount, r.Gross, r.Returns, r.Net, r.Paid, r.Remaining
                }).ToList(),
                totals: new object?[]
                {
                    null, "الإجمالي", rows.Sum(r => r.InvoiceCount), rows.Sum(r => r.Gross),
                    rows.Sum(r => r.Returns), rows.Sum(r => r.Net), rows.Sum(r => r.Paid),
                    rows.Sum(r => r.Remaining)
                },
                summary: new List<ReportSummaryCard>
                {
                    new("صافي مبيعات الفترة", rows.Sum(r => r.Net)),
                    new("إجمالي المبيعات قبل المرتجعات", rows.Sum(r => r.Gross)),
                    new("مرتجعات الفترة", rows.Sum(r => r.Returns)),
                    new("المتبقي على فواتير الفترة", rows.Sum(r => r.Remaining))
                },
                filterText: await WarehouseFilterTextAsync(filter.WarehouseId));
        }

        public async Task<ReportTable> GetSalesByItemAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_SALES_ITEM", "مبيعات بالصنف والتصنيف");
            filter.ValidatePeriod();

            var rows = await QueryAsync<SpItemSalesRow>(
                $@"WITH Sold AS
                   (
                       SELECT sid.ItemID, SUM(sid.Quantity) AS SoldQty,
                              SUM(ISNULL(sid.LineTotal, 0) * {FxSi}) AS SoldValue,
                              SUM(sid.Quantity * ISNULL(sid.UnitCost, 0)) AS SoldCost
                       FROM dbo.SalesInvoiceDetails sid
                       INNER JOIN dbo.SalesInvoices si ON si.InvoiceID = sid.InvoiceID
                       WHERE si.InvoiceStatus IN (3, 4, 5)
                         AND {PeriodPredicate("si.InvoiceDate")}
                         AND (@WarehouseId IS NULL OR sid.WarehouseID = @WarehouseId)
                       GROUP BY sid.ItemID
                   ),
                   Ret AS
                   (
                       SELECT srd.ItemID, SUM(srd.Quantity) AS RetQty,
                              SUM(ISNULL(srd.LineTotal, 0)) AS RetValue
                       FROM dbo.SalesReturnDetails srd
                       INNER JOIN dbo.SalesReturns sr ON sr.ReturnID = srd.ReturnID
                       WHERE sr.ReturnStatus = 3
                         AND {PeriodPredicate("sr.ReturnDate")}
                         AND (@WarehouseId IS NULL OR sr.WarehouseID = @WarehouseId)
                       GROUP BY srd.ItemID
                   )
                   SELECT i.ItemCode AS Code, i.ItemNameAr AS Name,
                          cat.CategoryNameAr AS CategoryName, u.UnitNameAr AS UnitName,
                          ISNULL(s.SoldQty, 0) AS SoldQty, ISNULL(r.RetQty, 0) AS RetQty,
                          ISNULL(s.SoldValue, 0) AS SoldValue, ISNULL(r.RetValue, 0) AS RetValue,
                          ISNULL(s.SoldCost, 0) AS SoldCost
                   FROM dbo.Items i
                   LEFT JOIN dbo.ItemCategories cat ON cat.CategoryID = i.CategoryID
                   LEFT JOIN dbo.Units u ON u.UnitID = i.PrimaryUnitID
                   LEFT JOIN Sold s ON s.ItemID = i.ItemID
                   LEFT JOIN Ret r ON r.ItemID = i.ItemID
                   WHERE (s.ItemID IS NOT NULL OR r.ItemID IS NOT NULL)
                     AND (@CategoryId IS NULL OR i.CategoryID = @CategoryId)
                   ORDER BY ISNULL(s.SoldValue, 0) - ISNULL(r.RetValue, 0) DESC, i.ItemNameAr",
                new
                {
                    From = filter.From?.Date, To = filter.To?.Date,
                    WarehouseId = filter.WarehouseId, CategoryId = filter.CategoryId
                });

            var totalNetValue = rows.Sum(r => r.NetValue);
            var totalNetCost = rows.Sum(r => r.NetCost);
            var totalMargin = totalNetValue - totalNetCost;

            return Table("مبيعات بالصنف والتصنيف", filter,
                "من سطور فواتير المبيعات المعتمدة في الفترة صافيةً بعد سطور المرتجعات المعتمدة. القيمة قبل الضريبة " +
                "وقبل خصم رأس الفاتورة والشحن، والتكلفة من تكلفة الوحدة المسجلة على سطر الفاتورة عند الاعتماد؛ " +
                "وتكلفة الكمية المرتجعة مقدّرة بمتوسط تكلفة الوحدة المباعة في الفترة لأن سطر المرتجع لا يحمل تكلفة مسجلة. " +
                "سطر بلا تكلفة مسجلة يظهر هامشه بكامل قيمته.",
                new List<ReportColumn>
                {
                    new("كود الصنف"), new("الصنف", width: 36), new("التصنيف"), new("الوحدة"),
                    new("الكمية المباعة", ReportColumnKind.Quantity),
                    new("الكمية المرتجعة", ReportColumnKind.Quantity),
                    new("صافي الكمية", ReportColumnKind.Quantity),
                    new("صافي قيمة المبيعات", ReportColumnKind.Money),
                    new("التكلفة", ReportColumnKind.Money),
                    new("الهامش", ReportColumnKind.Money),
                    new("الهامش %", ReportColumnKind.Percent)
                },
                rows.Select(r => new object?[]
                {
                    r.Code, r.Name, r.CategoryName, r.UnitName, r.SoldQty, r.RetQty, r.NetQty,
                    r.NetValue, r.NetCost, r.Margin, PercentOf(r.Margin, r.NetValue)
                }).ToList(),
                totals: new object?[]
                {
                    null, "الإجمالي", null, null, rows.Sum(r => r.SoldQty), rows.Sum(r => r.RetQty),
                    rows.Sum(r => r.NetQty), totalNetValue, totalNetCost, totalMargin,
                    PercentOf(totalMargin, totalNetValue)
                },
                summary: new List<ReportSummaryCard>
                {
                    new("صافي قيمة المبيعات", totalNetValue, hint: "قبل الضريبة"),
                    new("التكلفة", totalNetCost),
                    new("الهامش", totalMargin),
                    new("الهامش الإجمالي %", PercentOf(totalMargin, totalNetValue) ?? 0,
                        ReportColumnKind.Percent)
                },
                filterText: JoinFilterText(
                    await WarehouseFilterTextAsync(filter.WarehouseId),
                    await CategoryFilterTextAsync(filter.CategoryId)));
        }

        public async Task<ReportTable> GetSalesByRepAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_SALES_REP", "مبيعات بمندوب المبيعات");
            filter.ValidatePeriod();

            var rows = await QueryAsync<SpRepSalesRow>(
                $@"WITH Inv AS
                   (
                       SELECT si.SalesRepID, COUNT(*) AS InvoiceCount,
                              SUM(ISNULL(si.TotalAmount, 0) * {FxSi}) AS Gross
                       FROM dbo.SalesInvoices si
                       WHERE si.InvoiceStatus IN (3, 4, 5)
                         AND {PeriodPredicate("si.InvoiceDate")}
                         AND (@WarehouseId IS NULL OR si.WarehouseID = @WarehouseId)
                       GROUP BY si.SalesRepID
                   ),
                   Ret AS
                   (
                       SELECT sr.SalesRepID, SUM(ISNULL(sr.TotalAmount, 0)) AS Returns
                       FROM dbo.SalesReturns sr
                       WHERE sr.ReturnStatus = 3
                         AND {PeriodPredicate("sr.ReturnDate")}
                         AND (@WarehouseId IS NULL OR sr.WarehouseID = @WarehouseId)
                       GROUP BY sr.SalesRepID
                   ),
                   Keys AS
                   (
                       SELECT SalesRepID FROM Inv
                       UNION
                       SELECT SalesRepID FROM Ret
                   )
                   SELECT k.SalesRepID, sr.RepCode, e.FullNameAr AS RepName,
                          ISNULL(sr.CommissionPercent, 0) AS CommissionPercent,
                          ISNULL(sr.MonthlyTarget, 0) AS MonthlyTarget,
                          ISNULL(i.InvoiceCount, 0) AS InvoiceCount,
                          ISNULL(i.Gross, 0) AS Gross, ISNULL(r.Returns, 0) AS Returns
                   FROM Keys k
                   LEFT JOIN dbo.SalesRepresentatives sr ON sr.SalesRepID = k.SalesRepID
                   LEFT JOIN dbo.Employees e ON e.EmployeeID = sr.EmployeeID
                   LEFT JOIN Inv i ON i.SalesRepID = k.SalesRepID
                        OR (i.SalesRepID IS NULL AND k.SalesRepID IS NULL)
                   LEFT JOIN Ret r ON r.SalesRepID = k.SalesRepID
                        OR (r.SalesRepID IS NULL AND k.SalesRepID IS NULL)",
                new { From = filter.From?.Date, To = filter.To?.Date, WarehouseId = filter.WarehouseId });

            // هدف الفترة تقديري: الهدف الشهري × (أيام الفترة ÷ 30) عند تحديد الفترة.
            var periodMonths = filter.From.HasValue && filter.To.HasValue
                ? Math.Max((filter.To.Value.Date - filter.From.Value.Date).Days + 1, 1) / 30m
                : (decimal?)null;

            var ordered = rows
                .OrderBy(r => r.SalesRepID is null)
                .ThenByDescending(r => r.Net)
                .ToList();
            var noRepNet = rows.Where(r => r.SalesRepID is null).Sum(r => r.Net);
            var totalCommission = ordered.Sum(r => r.CommissionEstimate);

            return Table("مبيعات بمندوب المبيعات", filter,
                "فواتير المبيعات المعتمدة ومرتجعاتها المعتمدة في الفترة بحسب مندوب المستند، بالعملة المحلية. " +
                "الفواتير والمرتجعات بلا مندوب مسجل تظهر في سطر «بدون مندوب». هدف الفترة تقديري من الهدف الشهري " +
                "بنسبة أيام الفترة إلى ثلاثين يومًا، والعمولة تقديرية من صافي المبيعات قبل أي قواعد استحقاق أو صرف.",
                new List<ReportColumn>
                {
                    new("كود المندوب"), new("المندوب", width: 32),
                    new("عدد الفواتير", ReportColumnKind.Integer),
                    new("إجمالي المبيعات", ReportColumnKind.Money),
                    new("المرتجعات", ReportColumnKind.Money),
                    new("صافي المبيعات", ReportColumnKind.Money),
                    new("الهدف الشهري", ReportColumnKind.Money),
                    new("هدف الفترة التقديري", ReportColumnKind.Money),
                    new("نسبة تحقيق الهدف %", ReportColumnKind.Percent),
                    new("نسبة العمولة %", ReportColumnKind.Percent),
                    new("العمولة التقديرية", ReportColumnKind.Money)
                },
                ordered.Select(r =>
                {
                    var periodTarget = periodMonths.HasValue && r.SalesRepID.HasValue
                        ? r.MonthlyTarget * periodMonths.Value
                        : (decimal?)null;
                    return new object?[]
                    {
                        r.SalesRepID.HasValue ? r.RepCode : null,
                        r.DisplayName, r.InvoiceCount, r.Gross, r.Returns, r.Net,
                        r.SalesRepID.HasValue ? r.MonthlyTarget : null,
                        periodTarget,
                        periodTarget.HasValue ? PercentOf(r.Net, periodTarget.Value) : null,
                        r.SalesRepID.HasValue ? r.CommissionPercent : null,
                        r.SalesRepID.HasValue ? r.CommissionEstimate : null
                    };
                }).ToList(),
                totals: new object?[]
                {
                    null, "الإجمالي", ordered.Sum(r => r.InvoiceCount), ordered.Sum(r => r.Gross),
                    ordered.Sum(r => r.Returns), ordered.Sum(r => r.Net), null, null, null, null,
                    totalCommission
                },
                summary: new List<ReportSummaryCard>
                {
                    new("صافي مبيعات الفترة", ordered.Sum(r => r.Net)),
                    new("مبيعات بدون مندوب", noRepNet, hint: "بلا مندوب مسجل على المستند"),
                    new("العمولات التقديرية", totalCommission),
                    new("عدد المندوبين", ordered.Count(r => r.SalesRepID.HasValue),
                        ReportColumnKind.Integer, "لهم حركة في الفترة")
                },
                filterText: await WarehouseFilterTextAsync(filter.WarehouseId));
        }

        public async Task<ReportTable> GetCustomerAgingAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_CUST_AGING", "أعمار ذمم العملاء");
            var today = DateTime.Today;

            var rows = await QueryAsync<SpAgingRow>(
                @"WITH Inv AS
                  (
                      SELECT x.CustomerID,
                             SUM(CASE WHEN x.OverdueDays <= 0 THEN x.Remaining ELSE 0 END) AS NotDue,
                             SUM(CASE WHEN x.OverdueDays BETWEEN 1 AND 30 THEN x.Remaining ELSE 0 END) AS Days1To30,
                             SUM(CASE WHEN x.OverdueDays BETWEEN 31 AND 60 THEN x.Remaining ELSE 0 END) AS Days31To60,
                             SUM(CASE WHEN x.OverdueDays BETWEEN 61 AND 90 THEN x.Remaining ELSE 0 END) AS Days61To90,
                             SUM(CASE WHEN x.OverdueDays > 90 THEN x.Remaining ELSE 0 END) AS Over90,
                             SUM(x.Remaining) AS TotalRemaining
                      FROM
                      (
                          SELECT si.CustomerID,
                                 ISNULL(si.TotalAmount, 0) - ISNULL(si.PaidAmount, 0) AS Remaining,
                                 DATEDIFF(DAY, ISNULL(si.DueDate, si.InvoiceDate), @Today) AS OverdueDays
                          FROM dbo.SalesInvoices si
                          WHERE si.InvoiceStatus IN (3, 4, 5)
                            AND ISNULL(si.TotalAmount, 0) - ISNULL(si.PaidAmount, 0) <> 0
                      ) x
                      GROUP BY x.CustomerID
                  ),
                  Ret AS
                  (
                      SELECT sr.CustomerID, SUM(ISNULL(sr.TotalAmount, 0)) AS Returns
                      FROM dbo.SalesReturns sr
                      WHERE sr.ReturnStatus = 3
                      GROUP BY sr.CustomerID
                  )
                  SELECT c.CustomerCode AS Code, c.CustomerNameAr AS Name,
                         ISNULL(c.OpeningBalance, 0) AS OpeningBalance,
                         ISNULL(i.NotDue, 0) AS NotDue, ISNULL(i.Days1To30, 0) AS Days1To30,
                         ISNULL(i.Days31To60, 0) AS Days31To60, ISNULL(i.Days61To90, 0) AS Days61To90,
                         ISNULL(i.Over90, 0) AS Over90, ISNULL(i.TotalRemaining, 0) AS TotalRemaining,
                         ISNULL(r.Returns, 0) AS Returns,
                         ISNULL(c.CurrentBalance, 0) AS SystemBalance,
                         ISNULL(c.CreditLimit, 0) AS CreditLimit
                  FROM dbo.Customers c
                  LEFT JOIN Inv i ON i.CustomerID = c.CustomerID
                  LEFT JOIN Ret r ON r.CustomerID = c.CustomerID
                  WHERE ISNULL(c.OpeningBalance, 0) <> 0 OR i.CustomerID IS NOT NULL
                     OR ISNULL(r.Returns, 0) <> 0 OR ISNULL(c.CurrentBalance, 0) <> 0",
                new { Today = today });

            var ordered = rows.OrderByDescending(r => r.Overdue).ThenByDescending(r => r.Net).ToList();
            var table = Table("أعمار ذمم العملاء", filter,
                "المتبقي الخام على فواتير المبيعات المعتمدة غير المسددة بالكامل (الإجمالي − المسدد، دون تحويل عملة)، " +
                "موزعًا بحسب تأخره عن تاريخ الاستحقاق، وعند غياب تاريخ الاستحقاق يُستخدم تاريخ الفاتورة. " +
                "الرصيد الافتتاحي المسجل يظهر في عمود مستقل بلا تاريخ استحقاق، والمرتجعات المعتمدة تُخصم في عمودها " +
                "لأن اعتمادها يخفض رصيد العميل دون أن يغير متبقي الفاتورة. قد يختلف صافي هذا التقرير عن رصيد النظام " +
                "الحالي بمقدار الدفعات المقدمة وسندات القبض غير المخصصة على فواتير أو الجزء غير المخصص منها، " +
                "والمبالغ المردودة إلى العميل بسندات صرف، وارتجاع شيك بعد تخصيص سنده؛ فهذه لا تظهر في متبقي الفواتير. " +
                "الفاتورة المسددة بأكثر من قيمتها تظهر بقيمة سالبة في فئتها.",
                AgingColumns("العميل"),
                ordered.Select(AgingRowCells).ToList(),
                totals: AgingTotals(ordered),
                summary: AgingSummary(ordered, "مستحقات العملاء"),
                subtitle: $"كما في {today:yyyy-MM-dd}");
            table.PeriodText = $"كما في {today:yyyy-MM-dd}";
            return table;
        }

        public async Task<ReportTable> GetSalesReturnsAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_SALES_RET", "مرتجعات المبيعات");
            filter.ValidatePeriod();

            var rows = await QueryAsync<SpSalesReturnRow>(
                $@"WITH Ret AS
                   (
                       SELECT sr.CustomerID, COUNT(*) AS ReturnCount,
                              SUM(ISNULL(sr.TotalAmount, 0)) AS Returns
                       FROM dbo.SalesReturns sr
                       WHERE sr.ReturnStatus = 3
                         AND {PeriodPredicate("sr.ReturnDate")}
                         AND (@WarehouseId IS NULL OR sr.WarehouseID = @WarehouseId)
                       GROUP BY sr.CustomerID
                   ),
                   Inv AS
                   (
                       SELECT si.CustomerID, SUM(ISNULL(si.TotalAmount, 0) * {FxSi}) AS Gross
                       FROM dbo.SalesInvoices si
                       WHERE si.InvoiceStatus IN (3, 4, 5)
                         AND {PeriodPredicate("si.InvoiceDate")}
                         AND (@WarehouseId IS NULL OR si.WarehouseID = @WarehouseId)
                       GROUP BY si.CustomerID
                   ),
                   Reasons AS
                   (
                       SELECT d.CustomerID,
                              STRING_AGG(CAST(d.Reason AS nvarchar(max)), N'؛ ')
                                  WITHIN GROUP (ORDER BY d.Reason) AS Reasons
                       FROM
                       (
                           SELECT DISTINCT sr.CustomerID, LTRIM(RTRIM(sr.ReturnReason)) AS Reason
                           FROM dbo.SalesReturns sr
                           WHERE sr.ReturnStatus = 3
                             AND {PeriodPredicate("sr.ReturnDate")}
                             AND (@WarehouseId IS NULL OR sr.WarehouseID = @WarehouseId)
                             AND sr.ReturnReason IS NOT NULL
                             AND LTRIM(RTRIM(sr.ReturnReason)) <> N''
                       ) d
                       GROUP BY d.CustomerID
                   )
                   SELECT c.CustomerCode AS Code, c.CustomerNameAr AS Name,
                          r.ReturnCount, r.Returns, ISNULL(i.Gross, 0) AS Gross, rs.Reasons
                   FROM Ret r
                   INNER JOIN dbo.Customers c ON c.CustomerID = r.CustomerID
                   LEFT JOIN Inv i ON i.CustomerID = r.CustomerID
                   LEFT JOIN Reasons rs ON rs.CustomerID = r.CustomerID
                   ORDER BY r.Returns DESC, c.CustomerNameAr",
                new { From = filter.From?.Date, To = filter.To?.Date, WarehouseId = filter.WarehouseId });

            var totalReturns = rows.Sum(r => r.Returns);
            var totalGross = rows.Sum(r => r.Gross);

            return Table("مرتجعات المبيعات", filter,
                "مرتجعات المبيعات المعتمدة في الفترة بالعميل، ونسبتها إلى إجمالي مبيعات الفترة للعميل نفسه. " +
                "سبب المرتجع نص حر كما سُجل على المستند؛ ولا يوجد في النظام تصنيف موثق لأنواع مرتجع المبيعات " +
                "فلم تُصنف المرتجعات بحسب النوع.",
                new List<ReportColumn>
                {
                    new("كود العميل"), new("العميل", width: 32),
                    new("عدد المرتجعات", ReportColumnKind.Integer),
                    new("قيمة المرتجعات", ReportColumnKind.Money),
                    new("مبيعات الفترة", ReportColumnKind.Money),
                    new("نسبة المرتجعات %", ReportColumnKind.Percent),
                    new("الأسباب المسجلة", width: 44)
                },
                rows.Select(r => new object?[]
                {
                    r.Code, r.Name, r.ReturnCount, r.Returns, r.Gross,
                    PercentOf(r.Returns, r.Gross), r.Reasons
                }).ToList(),
                totals: new object?[]
                {
                    null, "الإجمالي", rows.Sum(r => r.ReturnCount), totalReturns, totalGross,
                    PercentOf(totalReturns, totalGross), null
                },
                summary: new List<ReportSummaryCard>
                {
                    new("قيمة مرتجعات الفترة", totalReturns),
                    new("عدد المرتجعات", rows.Sum(r => r.ReturnCount), ReportColumnKind.Integer),
                    new("نسبة المرتجعات إلى المبيعات %",
                        PercentOf(totalReturns, totalGross) ?? 0, ReportColumnKind.Percent),
                    new("عملاء لهم مرتجعات", rows.Count, ReportColumnKind.Integer)
                },
                filterText: await WarehouseFilterTextAsync(filter.WarehouseId));
        }

        public async Task<ReportTable> GetSalesOpenAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_SALES_OPEN", "عروض وأوامر بيع مفتوحة");
            var today = DateTime.Today;

            var rows = await QueryAsync<SpSalesOpenRow>(
                $@"SELECT 1 AS DocTypeCode, sq.QuotationNumber AS DocNumber,
                          c.CustomerNameAr AS CustomerName, sq.QuotationDate AS DocDate,
                          sq.ValidUntil AS DueDate, sq.QuotationStatus AS StatusCode,
                          ISNULL(sq.TotalAmount, 0) * {FxSq} AS TotalValue,
                          ISNULL(sq.TotalAmount, 0) * {FxSq} AS RemainingValue
                   FROM dbo.SalesQuotations sq
                   INNER JOIN dbo.Customers c ON c.CustomerID = sq.CustomerID
                   WHERE sq.QuotationStatus IN (2, 3, 5)
                     AND NOT EXISTS (SELECT 1 FROM dbo.SalesOrders so
                                     WHERE so.QuotationID = sq.QuotationID AND so.SOStatus <> 7)
                     AND (@DocType IS NULL OR @DocType = 1)
                   UNION ALL
                   SELECT 2, so.SONumber, c.CustomerNameAr, so.SODate, so.RequiredDate, so.SOStatus,
                          ISNULL(so.TotalAmount, 0) * {FxSo},
                          ISNULL(rem.RemainingValue, 0) * {FxSo}
                   FROM dbo.SalesOrders so
                   INNER JOIN dbo.Customers c ON c.CustomerID = so.CustomerID
                   OUTER APPLY
                   (
                       SELECT SUM(CASE WHEN sod.OrderedQty > 0
                                       THEN ISNULL(sod.LineTotal, 0) * ISNULL(sod.RemainingQty, 0) / sod.OrderedQty
                                       ELSE 0 END) AS RemainingValue
                       FROM dbo.SalesOrderDetails sod
                       WHERE sod.SalesOrderID = so.SalesOrderID
                   ) rem
                   WHERE so.SOStatus IN (2, 3, 5, 6)
                     AND (@DocType IS NULL OR @DocType = 2)",
                new { DocType = filter.Status });

            var ordered = rows
                .OrderBy(r => r.DueDate is null)
                .ThenBy(r => r.DueDate)
                .ThenBy(r => r.DocDate)
                .ToList();
            var quotations = ordered.Where(r => r.DocTypeCode == 1).ToList();
            var orders = ordered.Where(r => r.DocTypeCode == 2).ToList();
            var expiredOrOverdue = ordered.Count(r => r.DueDate.HasValue && r.DueDate.Value.Date < today);

            var table = Table("عروض وأوامر بيع مفتوحة", filter,
                "عروض الأسعار المقدمة للاعتماد أو المعتمدة أو المرسلة للعميل التي لم تتحول إلى أمر بيع، " +
                "وأوامر البيع المقدمة للاعتماد أو المعتمدة أو قيد التجهيز أو المسلمة جزئيًا؛ المسودات والمرفوضة " +
                "والملغية والمغلقة لا تظهر. القيمة المتبقية لأمر البيع من كميات سطوره غير المسلمة قبل الضريبة، " +
                "ولعرض السعر هي قيمته الإجمالية. العرض المنتهي الصلاحية والأمر المتأخر عن تاريخ الاحتياج يظهران " +
                "بتنبيه صريح ولا يُستبعدان.",
                new List<ReportColumn>
                {
                    new("النوع"), new("الرقم"), new("العميل", width: 32),
                    new("التاريخ", ReportColumnKind.Date),
                    new("صالح حتى / تاريخ الاحتياج", ReportColumnKind.Date),
                    new("الحالة"),
                    new("القيمة الإجمالية", ReportColumnKind.Money),
                    new("القيمة المتبقية", ReportColumnKind.Money),
                    new("الأيام المتبقية", ReportColumnKind.Integer),
                    new("تنبيه")
                },
                ordered.Select(r => new object?[]
                {
                    r.DocTypeCode == 1 ? "عرض سعر" : "أمر بيع",
                    r.DocNumber, r.CustomerName, r.DocDate, r.DueDate,
                    SalesOpenStatusName(r.DocTypeCode, r.StatusCode),
                    r.TotalValue, r.RemainingValue,
                    r.DueDate.HasValue ? (r.DueDate.Value.Date - today).Days : null,
                    SalesOpenAlert(r, today)
                }).ToList(),
                totals: new object?[]
                {
                    null, null, "الإجمالي", null, null, null,
                    ordered.Sum(r => r.TotalValue), ordered.Sum(r => r.RemainingValue), null, null
                },
                summary: new List<ReportSummaryCard>
                {
                    new("قيمة عروض الأسعار المفتوحة", quotations.Sum(r => r.RemainingValue),
                        hint: $"{quotations.Count} عرضًا"),
                    new("القيمة المتبقية لأوامر البيع", orders.Sum(r => r.RemainingValue),
                        hint: $"{orders.Count} أمرًا"),
                    new("منتهية الصلاحية أو متأخرة", expiredOrOverdue,
                        ReportColumnKind.Integer, "مستندات تجاوزت تاريخها"),
                    new("إجمالي المستندات المفتوحة", ordered.Count, ReportColumnKind.Integer)
                },
                subtitle: $"كما في {today:yyyy-MM-dd}",
                filterText: filter.Status switch
                {
                    1 => "عروض الأسعار فقط",
                    2 => "أوامر البيع فقط",
                    _ => null
                });
            table.PeriodText = $"كما في {today:yyyy-MM-dd}";
            return table;
        }

        private static string SalesOpenStatusName(int docTypeCode, int status) =>
            docTypeCode == 1
                ? status switch
                {
                    2 => "بانتظار الاعتماد", 3 => "معتمد", 5 => "مُرسل للعميل",
                    _ => "غير محدد"
                }
                : status switch
                {
                    2 => "بانتظار الاعتماد", 3 => "معتمد", 5 => "قيد التجهيز",
                    6 => "تم التسليم جزئيًا", _ => "غير محدد"
                };

        private static string? SalesOpenAlert(SpSalesOpenRow row, DateTime today)
        {
            if (!row.DueDate.HasValue) return null;
            if (row.DueDate.Value.Date < today)
                return row.DocTypeCode == 1 ? "منتهي الصلاحية" : "متأخر عن تاريخ الاحتياج";
            if ((row.DueDate.Value.Date - today).Days <= 7) return "يستحق قريبًا";
            return null;
        }

        // ================================================================
        // المشتريات
        // ================================================================

        public async Task<ReportTable> GetPurchasesBySupplierAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_PUR_SUP", "مشتريات بالمورد");
            filter.ValidatePeriod();

            var rows = await QueryAsync<SpPartySalesRow>(
                $@"WITH Inv AS
                   (
                       SELECT pi.SupplierID, COUNT(*) AS InvoiceCount,
                              SUM(ISNULL(pi.TotalAmount, 0) * {FxPi}) AS Gross,
                              SUM(ISNULL(pi.PaidAmount, 0) * {FxPi}) AS Paid,
                              SUM((ISNULL(pi.TotalAmount, 0) - ISNULL(pi.PaidAmount, 0)) * {FxPi}) AS Remaining
                       FROM dbo.PurchaseInvoices pi
                       WHERE pi.InvoiceStatus IN (3, 4, 5, 6)
                         AND {PeriodPredicate("pi.InvoiceDate")}
                       GROUP BY pi.SupplierID
                   ),
                   Ret AS
                   (
                       SELECT pr.SupplierID, SUM(ISNULL(pr.TotalAmount, 0)) AS Returns
                       FROM dbo.PurchaseReturns pr
                       WHERE pr.ReturnStatus = 3
                         AND {PeriodPredicate("pr.ReturnDate")}
                       GROUP BY pr.SupplierID
                   )
                   SELECT s.SupplierCode AS Code, s.SupplierNameAr AS Name,
                          ISNULL(i.InvoiceCount, 0) AS InvoiceCount,
                          ISNULL(i.Gross, 0) AS Gross, ISNULL(r.Returns, 0) AS Returns,
                          ISNULL(i.Paid, 0) AS Paid, ISNULL(i.Remaining, 0) AS Remaining
                   FROM dbo.Suppliers s
                   LEFT JOIN Inv i ON i.SupplierID = s.SupplierID
                   LEFT JOIN Ret r ON r.SupplierID = s.SupplierID
                   WHERE i.SupplierID IS NOT NULL OR r.SupplierID IS NOT NULL
                   ORDER BY ISNULL(i.Gross, 0) - ISNULL(r.Returns, 0) DESC, s.SupplierNameAr",
                new { From = filter.From?.Date, To = filter.To?.Date });

            return Table("مشتريات بالمورد", filter,
                "فواتير المشتريات المعتمدة والمدفوعة جزئيًا أو بالكامل والمتأخرة ومرتجعات الشراء المعتمدة في الفترة، " +
                "بالعملة المحلية بسعر صرف الفاتورة المسجل. المسدد والمتبقي يخصان فواتير الفترة وحدها لا رصيد المورد " +
                "الكلي، والمرتجع لا يحمل سعر صرف مسجلًا فيُحتسب كما هو. فاتورة المشتريات لا تحمل مخزنًا على رأسها " +
                "فلا يُصفّى هذا التقرير بمخزن.",
                new List<ReportColumn>
                {
                    new("كود المورد"), new("المورد", width: 36),
                    new("عدد الفواتير", ReportColumnKind.Integer),
                    new("إجمالي المشتريات", ReportColumnKind.Money),
                    new("مرتجعات الشراء", ReportColumnKind.Money),
                    new("صافي المشتريات", ReportColumnKind.Money),
                    new("المسدد من فواتير الفترة", ReportColumnKind.Money),
                    new("المتبقي على فواتير الفترة", ReportColumnKind.Money)
                },
                rows.Select(r => new object?[]
                {
                    r.Code, r.Name, r.InvoiceCount, r.Gross, r.Returns, r.Net, r.Paid, r.Remaining
                }).ToList(),
                totals: new object?[]
                {
                    null, "الإجمالي", rows.Sum(r => r.InvoiceCount), rows.Sum(r => r.Gross),
                    rows.Sum(r => r.Returns), rows.Sum(r => r.Net), rows.Sum(r => r.Paid),
                    rows.Sum(r => r.Remaining)
                },
                summary: new List<ReportSummaryCard>
                {
                    new("صافي مشتريات الفترة", rows.Sum(r => r.Net)),
                    new("إجمالي المشتريات قبل المرتجعات", rows.Sum(r => r.Gross)),
                    new("مرتجعات شراء الفترة", rows.Sum(r => r.Returns)),
                    new("المتبقي على فواتير الفترة", rows.Sum(r => r.Remaining))
                });
        }

        public async Task<ReportTable> GetPurchasesByItemAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_PUR_ITEM", "مشتريات بالصنف وآخر سعر");
            filter.ValidatePeriod();

            var rows = await QueryAsync<SpItemPurchaseRow>(
                $@"WITH Bought AS
                   (
                       SELECT pid.ItemID, SUM(pid.Quantity) AS BoughtQty,
                              SUM(ISNULL(pid.LineTotal, 0) * {FxPi}) AS BoughtValue
                       FROM dbo.PurchaseInvoiceDetails pid
                       INNER JOIN dbo.PurchaseInvoices pi ON pi.InvoiceID = pid.InvoiceID
                       WHERE pi.InvoiceStatus IN (3, 4, 5, 6)
                         AND {PeriodPredicate("pi.InvoiceDate")}
                         AND (@WarehouseId IS NULL OR pid.WarehouseID = @WarehouseId)
                       GROUP BY pid.ItemID
                   ),
                   Ret AS
                   (
                       SELECT prd.ItemID, SUM(prd.Quantity) AS RetQty,
                              SUM(ISNULL(prd.LineTotal, 0)) AS RetValue
                       FROM dbo.PurchaseReturnDetails prd
                       INNER JOIN dbo.PurchaseReturns pr ON pr.ReturnID = prd.ReturnID
                       WHERE pr.ReturnStatus = 3
                         AND {PeriodPredicate("pr.ReturnDate")}
                         AND (@WarehouseId IS NULL OR pr.WarehouseID = @WarehouseId)
                       GROUP BY prd.ItemID
                   )
                   SELECT i.ItemCode AS Code, i.ItemNameAr AS Name,
                          cat.CategoryNameAr AS CategoryName, u.UnitNameAr AS UnitName,
                          ISNULL(b.BoughtQty, 0) AS BoughtQty, ISNULL(r.RetQty, 0) AS RetQty,
                          ISNULL(b.BoughtValue, 0) AS BoughtValue, ISNULL(r.RetValue, 0) AS RetValue,
                          lastp.LastPrice, lastp.LastDate, lastp.LastSupplier
                   FROM dbo.Items i
                   LEFT JOIN dbo.ItemCategories cat ON cat.CategoryID = i.CategoryID
                   LEFT JOIN dbo.Units u ON u.UnitID = i.PrimaryUnitID
                   LEFT JOIN Bought b ON b.ItemID = i.ItemID
                   LEFT JOIN Ret r ON r.ItemID = i.ItemID
                   OUTER APPLY
                   (
                       SELECT TOP 1 pid.UnitPrice * {FxPi} AS LastPrice,
                              pi.InvoiceDate AS LastDate, s.SupplierNameAr AS LastSupplier
                       FROM dbo.PurchaseInvoiceDetails pid
                       INNER JOIN dbo.PurchaseInvoices pi ON pi.InvoiceID = pid.InvoiceID
                       INNER JOIN dbo.Suppliers s ON s.SupplierID = pi.SupplierID
                       WHERE pid.ItemID = i.ItemID
                         AND pi.InvoiceStatus IN (3, 4, 5, 6)
                         AND (@To IS NULL OR pi.InvoiceDate < DATEADD(DAY, 1, @To))
                         AND (@WarehouseId IS NULL OR pid.WarehouseID = @WarehouseId)
                       ORDER BY pi.InvoiceDate DESC, pi.InvoiceID DESC
                   ) lastp
                   WHERE (b.ItemID IS NOT NULL OR r.ItemID IS NOT NULL)
                     AND (@CategoryId IS NULL OR i.CategoryID = @CategoryId)
                   ORDER BY ISNULL(b.BoughtValue, 0) - ISNULL(r.RetValue, 0) DESC, i.ItemNameAr",
                new
                {
                    From = filter.From?.Date, To = filter.To?.Date,
                    WarehouseId = filter.WarehouseId, CategoryId = filter.CategoryId
                });

            return Table("مشتريات بالصنف وآخر سعر", filter,
                "من سطور فواتير المشتريات المعتمدة في الفترة صافيةً بعد سطور مرتجعات الشراء المعتمدة. القيمة قبل " +
                "الضريبة وقبل مصروفات رأس الفاتورة، ومتوسط السعر هو صافي القيمة على صافي الكمية. آخر سعر شراء من " +
                "آخر سطر فاتورة معتمدة حتى نهاية الفترة بالعملة المحلية، مع تاريخه ومورده.",
                new List<ReportColumn>
                {
                    new("كود الصنف"), new("الصنف", width: 36), new("التصنيف"), new("الوحدة"),
                    new("الكمية المشتراة", ReportColumnKind.Quantity),
                    new("الكمية المرتجعة", ReportColumnKind.Quantity),
                    new("صافي الكمية", ReportColumnKind.Quantity),
                    new("صافي قيمة الشراء", ReportColumnKind.Money),
                    new("متوسط سعر الشراء", ReportColumnKind.Money),
                    new("آخر سعر شراء", ReportColumnKind.Money),
                    new("تاريخ آخر شراء", ReportColumnKind.Date),
                    new("آخر مورد", width: 28)
                },
                rows.Select(r => new object?[]
                {
                    r.Code, r.Name, r.CategoryName, r.UnitName, r.BoughtQty, r.RetQty, r.NetQty,
                    r.NetValue, r.NetQty > 0 ? r.NetValue / r.NetQty : null,
                    r.LastPrice, r.LastDate, r.LastSupplier
                }).ToList(),
                totals: new object?[]
                {
                    null, "الإجمالي", null, null, rows.Sum(r => r.BoughtQty), rows.Sum(r => r.RetQty),
                    rows.Sum(r => r.NetQty), rows.Sum(r => r.NetValue), null, null, null, null
                },
                summary: new List<ReportSummaryCard>
                {
                    new("صافي قيمة مشتريات الفترة", rows.Sum(r => r.NetValue), hint: "قبل الضريبة"),
                    new("إجمالي الشراء قبل المرتجعات", rows.Sum(r => r.BoughtValue)),
                    new("مرتجعات الشراء", rows.Sum(r => r.RetValue)),
                    new("أصناف لها حركة شراء", rows.Count, ReportColumnKind.Integer)
                },
                filterText: JoinFilterText(
                    await WarehouseFilterTextAsync(filter.WarehouseId),
                    await CategoryFilterTextAsync(filter.CategoryId)));
        }

        public async Task<ReportTable> GetSupplierAgingAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_SUP_AGING", "أعمار ذمم الموردين");
            var today = DateTime.Today;

            var rows = await QueryAsync<SpAgingRow>(
                @"WITH Inv AS
                  (
                      SELECT x.SupplierID,
                             SUM(CASE WHEN x.OverdueDays <= 0 THEN x.Remaining ELSE 0 END) AS NotDue,
                             SUM(CASE WHEN x.OverdueDays BETWEEN 1 AND 30 THEN x.Remaining ELSE 0 END) AS Days1To30,
                             SUM(CASE WHEN x.OverdueDays BETWEEN 31 AND 60 THEN x.Remaining ELSE 0 END) AS Days31To60,
                             SUM(CASE WHEN x.OverdueDays BETWEEN 61 AND 90 THEN x.Remaining ELSE 0 END) AS Days61To90,
                             SUM(CASE WHEN x.OverdueDays > 90 THEN x.Remaining ELSE 0 END) AS Over90,
                             SUM(x.Remaining) AS TotalRemaining
                      FROM
                      (
                          SELECT pi.SupplierID,
                                 ISNULL(pi.TotalAmount, 0) - ISNULL(pi.PaidAmount, 0) AS Remaining,
                                 DATEDIFF(DAY, ISNULL(pi.DueDate, pi.InvoiceDate), @Today) AS OverdueDays
                          FROM dbo.PurchaseInvoices pi
                          WHERE pi.InvoiceStatus IN (3, 4, 5, 6)
                            AND ISNULL(pi.TotalAmount, 0) - ISNULL(pi.PaidAmount, 0) <> 0
                      ) x
                      GROUP BY x.SupplierID
                  ),
                  Ret AS
                  (
                      SELECT pr.SupplierID, SUM(ISNULL(pr.TotalAmount, 0)) AS Returns
                      FROM dbo.PurchaseReturns pr
                      WHERE pr.ReturnStatus = 3
                      GROUP BY pr.SupplierID
                  )
                  SELECT s.SupplierCode AS Code, s.SupplierNameAr AS Name,
                         ISNULL(s.OpeningBalance, 0) AS OpeningBalance,
                         ISNULL(i.NotDue, 0) AS NotDue, ISNULL(i.Days1To30, 0) AS Days1To30,
                         ISNULL(i.Days31To60, 0) AS Days31To60, ISNULL(i.Days61To90, 0) AS Days61To90,
                         ISNULL(i.Over90, 0) AS Over90, ISNULL(i.TotalRemaining, 0) AS TotalRemaining,
                         ISNULL(r.Returns, 0) AS Returns,
                         ISNULL(s.CurrentBalance, 0) AS SystemBalance,
                         ISNULL(s.CreditLimit, 0) AS CreditLimit
                  FROM dbo.Suppliers s
                  LEFT JOIN Inv i ON i.SupplierID = s.SupplierID
                  LEFT JOIN Ret r ON r.SupplierID = s.SupplierID
                  WHERE ISNULL(s.OpeningBalance, 0) <> 0 OR i.SupplierID IS NOT NULL
                     OR ISNULL(r.Returns, 0) <> 0 OR ISNULL(s.CurrentBalance, 0) <> 0",
                new { Today = today });

            var ordered = rows.OrderByDescending(r => r.Overdue).ThenByDescending(r => r.Net).ToList();
            var table = Table("أعمار ذمم الموردين", filter,
                "المتبقي الخام على فواتير المشتريات المعتمدة والمدفوعة جزئيًا والمتأخرة غير المسددة بالكامل " +
                "(الإجمالي − المسدد، دون تحويل عملة)، موزعًا بحسب تأخره عن تاريخ الاستحقاق، وعند غياب تاريخ " +
                "الاستحقاق يُستخدم تاريخ الفاتورة. الرصيد الافتتاحي المسجل يظهر في عمود مستقل بلا تاريخ استحقاق، " +
                "ومرتجعات الشراء المعتمدة تُخصم في عمودها. تنبيه: رصيد النظام الحالي للمورد يحتسب الفواتير غير " +
                "الملغية والمرتجعات غير المرفوضة، فيشمل مسودات ومستندات مقدمة للاعتماد لا تظهر في هذا التقرير، " +
                "ولا يشمل الرصيد الافتتاحي المسجل؛ لذا قد يختلف صافي هذا التقرير عنه، ويظهر الفرق في عموده. " +
                "كذلك لا تظهر هنا الدفعات المقدمة وسندات الصرف غير المخصصة على فواتير أو الجزء غير المخصص منها، " +
                "والمبالغ المستردة من المورد، وارتجاع شيك صادر بعد تخصيص سنده.",
                AgingColumns("المورد"),
                ordered.Select(AgingRowCells).ToList(),
                totals: AgingTotals(ordered),
                summary: AgingSummary(ordered, "مستحقات الموردين"),
                subtitle: $"كما في {today:yyyy-MM-dd}");
            table.PeriodText = $"كما في {today:yyyy-MM-dd}";
            return table;
        }

        public async Task<ReportTable> GetPurchaseOpenAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_PO_OPEN", "أوامر شراء واستلامات معلقة");
            var today = DateTime.Today;

            var rows = await QueryAsync<SpPurchaseOpenRow>(
                $@"SELECT 1 AS DocTypeCode, po.PONumber AS DocNumber,
                          s.SupplierNameAr AS SupplierName, po.PODate AS DocDate,
                          po.ExpectedDeliveryDate AS DueDate, po.POStatus AS StatusCode,
                          ISNULL(lines.OrderedQty, 0) AS TotalQty,
                          ISNULL(lines.RemainingQty, 0) AS RemainingQty,
                          ISNULL(lines.RemainingValue, 0) * {FxPo} AS RemainingValue
                   FROM dbo.PurchaseOrders po
                   INNER JOIN dbo.Suppliers s ON s.SupplierID = po.SupplierID
                   OUTER APPLY
                   (
                       SELECT SUM(pod.OrderedQty) AS OrderedQty,
                              SUM(ISNULL(pod.RemainingQty, 0)) AS RemainingQty,
                              SUM(CASE WHEN pod.OrderedQty > 0
                                       THEN ISNULL(pod.LineTotal, 0) * ISNULL(pod.RemainingQty, 0) / pod.OrderedQty
                                       ELSE 0 END) AS RemainingValue
                       FROM dbo.PurchaseOrderDetails pod
                       WHERE pod.PurchaseOrderID = po.PurchaseOrderID
                         AND ISNULL(pod.LineStatus, 0) <> 4
                   ) lines
                   WHERE po.POStatus IN (2, 3, 5, 6)
                     AND ISNULL(lines.RemainingQty, 0) > 0
                     AND (@WarehouseId IS NULL OR po.WarehouseID = @WarehouseId)
                   UNION ALL
                   SELECT 2, grn.GRNNumber, s.SupplierNameAr, grn.GRNDate, NULL, grn.GRNStatus,
                          ISNULL(lines.ReceivedQty, 0), ISNULL(lines.AcceptedQty, 0),
                          ISNULL(lines.AcceptedValue, 0)
                   FROM dbo.GoodsReceiptNotes grn
                   INNER JOIN dbo.Suppliers s ON s.SupplierID = grn.SupplierID
                   OUTER APPLY
                   (
                       SELECT SUM(gd.ReceivedQty) AS ReceivedQty,
                              SUM(ISNULL(gd.AcceptedQty, 0)) AS AcceptedQty,
                              SUM(ISNULL(gd.AcceptedQty, 0) * ISNULL(gd.UnitCost, 0)) AS AcceptedValue
                       FROM dbo.GoodsReceiptDetails gd
                       WHERE gd.GRNID = grn.GRNID
                   ) lines
                   WHERE grn.GRNStatus = 2
                     AND grn.LinkedInvoiceID IS NULL
                     AND NOT EXISTS (SELECT 1 FROM dbo.PurchaseInvoices pi
                                     WHERE pi.GRNID = grn.GRNID AND pi.InvoiceStatus <> 7)
                     AND (@WarehouseId IS NULL OR grn.WarehouseID = @WarehouseId)",
                new { WarehouseId = filter.WarehouseId });

            var ordered = rows
                .OrderBy(r => r.DocTypeCode)
                .ThenBy(r => r.DueDate is null)
                .ThenBy(r => r.DueDate)
                .ThenBy(r => r.DocDate)
                .ToList();
            var orders = ordered.Where(r => r.DocTypeCode == 1).ToList();
            var receipts = ordered.Where(r => r.DocTypeCode == 2).ToList();
            var overdueOrders = orders.Count(r => r.DueDate.HasValue && r.DueDate.Value.Date < today);

            var table = Table("أوامر شراء واستلامات معلقة", filter,
                "أوامر الشراء المقدمة للاعتماد أو المعتمدة أو المرسلة للمورد أو المستلمة جزئيًا التي ما زالت لها " +
                "كمية متبقية على سطورها غير الملغية، وقيمتها المتبقية قبل الضريبة بالعملة المحلية. والاستلامات " +
                "المعتمدة غير المرتبطة بفاتورة شراء، بكمية مقبولة وقيمتها بتكلفة سطر الاستلام. المسودات والمرفوضة " +
                "والملغية والمغلقة والمستلمة بالكامل لا تظهر.",
                new List<ReportColumn>
                {
                    new("النوع"), new("الرقم"), new("المورد", width: 32),
                    new("التاريخ", ReportColumnKind.Date),
                    new("التوريد المتوقع", ReportColumnKind.Date),
                    new("الحالة"),
                    new("الكمية الكلية", ReportColumnKind.Quantity),
                    new("الكمية المتبقية / غير المفوترة", ReportColumnKind.Quantity),
                    new("القيمة المتبقية", ReportColumnKind.Money),
                    new("الأيام المتبقية", ReportColumnKind.Integer),
                    new("تنبيه")
                },
                ordered.Select(r => new object?[]
                {
                    r.DocTypeCode == 1 ? "أمر شراء" : "استلام غير مفوتر",
                    r.DocNumber, r.SupplierName, r.DocDate, r.DueDate,
                    PurchaseOpenStatusName(r.DocTypeCode, r.StatusCode),
                    r.TotalQty, r.RemainingQty, r.RemainingValue,
                    r.DueDate.HasValue ? (r.DueDate.Value.Date - today).Days : null,
                    PurchaseOpenAlert(r, today)
                }).ToList(),
                totals: new object?[]
                {
                    null, null, "الإجمالي", null, null, null,
                    ordered.Sum(r => r.TotalQty), ordered.Sum(r => r.RemainingQty),
                    ordered.Sum(r => r.RemainingValue), null, null
                },
                summary: new List<ReportSummaryCard>
                {
                    new("القيمة المتبقية لأوامر الشراء", orders.Sum(r => r.RemainingValue),
                        hint: $"{orders.Count} أمرًا"),
                    new("قيمة الاستلامات غير المفوترة", receipts.Sum(r => r.RemainingValue),
                        hint: $"{receipts.Count} استلامًا"),
                    new("أوامر متأخرة التوريد", overdueOrders, ReportColumnKind.Integer),
                    new("إجمالي المستندات المعلقة", ordered.Count, ReportColumnKind.Integer)
                },
                subtitle: $"كما في {today:yyyy-MM-dd}",
                filterText: await WarehouseFilterTextAsync(filter.WarehouseId));
            table.PeriodText = $"كما في {today:yyyy-MM-dd}";
            return table;
        }

        private static string PurchaseOpenStatusName(int docTypeCode, int status) =>
            docTypeCode == 1
                ? status switch
                {
                    2 => "مقدم للاعتماد", 3 => "معتمد", 5 => "مرسل للمورد",
                    6 => "استلام جزئي", _ => "غير محدد"
                }
                : status switch
                {
                    2 => "معتمد", _ => "غير محدد"
                };

        private static string? PurchaseOpenAlert(SpPurchaseOpenRow row, DateTime today)
        {
            if (row.DocTypeCode == 2)
            {
                var days = (today - row.DocDate.Date).Days;
                return days > 0 ? $"غير مفوتر منذ {days} يومًا" : "غير مفوتر";
            }
            if (!row.DueDate.HasValue) return null;
            if (row.DueDate.Value.Date < today) return "متأخر التوريد";
            if ((row.DueDate.Value.Date - today).Days <= 7) return "يستحق التوريد قريبًا";
            return null;
        }

        public async Task<ReportTable> GetPurchaseRequestsOpenAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_PR_OPEN", "طلبات شراء معلقة");
            var today = DateTime.Today;

            var rows = await QueryAsync<SpPurchaseRequestRow>(
                @"WITH Ordered AS
                  (
                      SELECT pod.RequestDetailID, SUM(pod.OrderedQty) AS OrderedQty
                      FROM dbo.PurchaseOrderDetails pod
                      INNER JOIN dbo.PurchaseOrders po ON po.PurchaseOrderID = pod.PurchaseOrderID
                      WHERE po.POStatus IN (3, 5, 6, 7, 8)
                        AND ISNULL(pod.LineStatus, 0) <> 4
                        AND pod.RequestDetailID IS NOT NULL
                      GROUP BY pod.RequestDetailID
                  )
                  SELECT pr.RequestID, pr.RequestNumber, pr.RequestDate, pr.RequiredDate,
                         d.DepartmentNameAr, pr.RequestStatus,
                         i.ItemCode, i.ItemNameAr, u.UnitNameAr,
                         prd.RequestedQty, prd.ApprovedQty,
                         ISNULL(o.OrderedQty, 0) AS OrderedQty,
                         ISNULL(prd.EstimatedPrice, 0) AS EstimatedPrice
                  FROM dbo.PurchaseRequests pr
                  INNER JOIN dbo.PurchaseRequestDetails prd ON prd.RequestID = pr.RequestID
                  INNER JOIN dbo.Items i ON i.ItemID = prd.ItemID
                  LEFT JOIN dbo.Units u ON u.UnitID = prd.UnitID
                  LEFT JOIN dbo.Departments d ON d.DepartmentID = pr.DepartmentID
                  LEFT JOIN Ordered o ON o.RequestDetailID = prd.RequestDetailID
                  WHERE pr.RequestStatus IN (2, 3)
                    AND (@Status IS NULL OR pr.RequestStatus = @Status)
                    AND ISNULL(prd.ApprovedQty, prd.RequestedQty) - ISNULL(o.OrderedQty, 0) > 0
                  ORDER BY CASE WHEN pr.RequiredDate IS NULL THEN 1 ELSE 0 END,
                           pr.RequiredDate, pr.RequestDate, pr.RequestNumber, prd.LineNumber",
                new { Status = filter.Status });

            var overdueLines = rows.Count(r => r.RequiredDate.HasValue && r.RequiredDate.Value.Date < today);

            var table = Table("طلبات شراء معلقة", filter,
                "سطور طلبات الشراء المقدمة للاعتماد أو المعتمدة التي لم تدخل أوامر شراء بالكامل. الكمية المتبقية هي " +
                "المعتمدة (أو المطلوبة عند غياب الاعتماد) ناقص ما دخل أوامر شراء معتمدة فأعلى على سطور غير ملغية " +
                "مرتبطة بسطر الطلب، والقيمة تقديرية بسعر الطلب التقديري. المسودات والمرفوضة والمنفذة بالكامل لا تظهر.",
                new List<ReportColumn>
                {
                    new("رقم الطلب"), new("تاريخ الطلب", ReportColumnKind.Date),
                    new("مطلوب بتاريخ", ReportColumnKind.Date), new("القسم"), new("الحالة"),
                    new("كود الصنف"), new("الصنف", width: 32), new("الوحدة"),
                    new("الكمية المطلوبة", ReportColumnKind.Quantity),
                    new("الكمية المعتمدة", ReportColumnKind.Quantity),
                    new("دخلت أوامر شراء", ReportColumnKind.Quantity),
                    new("الكمية المتبقية", ReportColumnKind.Quantity),
                    new("السعر التقديري", ReportColumnKind.Money),
                    new("القيمة التقديرية للمتبقي", ReportColumnKind.Money),
                    new("الأيام المتبقية", ReportColumnKind.Integer)
                },
                rows.Select(r => new object?[]
                {
                    r.RequestNumber, r.RequestDate, r.RequiredDate, r.DepartmentNameAr,
                    r.RequestStatus switch { 2 => "مقدم للاعتماد", 3 => "معتمد", _ => "غير محدد" },
                    r.ItemCode, r.ItemNameAr, r.UnitNameAr, r.RequestedQty, r.ApprovedQty,
                    r.OrderedQty, r.RemainingQty, r.EstimatedPrice, r.RemainingValue,
                    r.RequiredDate.HasValue ? (r.RequiredDate.Value.Date - today).Days : null
                }).ToList(),
                totals: new object?[]
                {
                    null, null, null, null, null, null, "الإجمالي", null,
                    rows.Sum(r => r.RequestedQty), rows.Sum(r => r.ApprovedQty ?? 0),
                    rows.Sum(r => r.OrderedQty), rows.Sum(r => r.RemainingQty), null,
                    rows.Sum(r => r.RemainingValue), null
                },
                summary: new List<ReportSummaryCard>
                {
                    new("القيمة التقديرية للمتبقي", rows.Sum(r => r.RemainingValue)),
                    new("طلبات لها سطور متبقية", rows.Select(r => r.RequestID).Distinct().Count(),
                        ReportColumnKind.Integer),
                    new("سطور متبقية", rows.Count, ReportColumnKind.Integer),
                    new("سطور تجاوزت تاريخ الاحتياج", overdueLines, ReportColumnKind.Integer)
                },
                subtitle: $"كما في {today:yyyy-MM-dd}",
                filterText: filter.Status switch
                {
                    2 => "المقدمة للاعتماد فقط",
                    3 => "المعتمدة فقط",
                    _ => null
                });
            table.PeriodText = $"كما في {today:yyyy-MM-dd}";
            return table;
        }

        // ================================================================
        // أعمار الذمم — أعمدة وصفوف مشتركة بين العملاء والموردين
        // ================================================================

        private static List<ReportColumn> AgingColumns(string partyTitle) => new()
        {
            new("الكود"), new(partyTitle, width: 32),
            new("رصيد افتتاحي", ReportColumnKind.Money),
            new("غير مستحق", ReportColumnKind.Money),
            new("متأخر 1–30 يومًا", ReportColumnKind.Money),
            new("متأخر 31–60 يومًا", ReportColumnKind.Money),
            new("متأخر 61–90 يومًا", ReportColumnKind.Money),
            new("متأخر أكثر من 90 يومًا", ReportColumnKind.Money),
            new("إجمالي الفواتير غير المسددة", ReportColumnKind.Money),
            new("مرتجعات معتمدة تُخصم", ReportColumnKind.Money),
            new("الإجمالي الصافي", ReportColumnKind.Money),
            new("رصيد النظام الحالي", ReportColumnKind.Money),
            new("الفرق عن رصيد النظام", ReportColumnKind.Money),
            new("حد الائتمان", ReportColumnKind.Money)
        };

        private static object?[] AgingRowCells(SpAgingRow r) => new object?[]
        {
            r.Code, r.Name, r.OpeningBalance, r.NotDue, r.Days1To30, r.Days31To60,
            r.Days61To90, r.Over90, r.TotalRemaining, r.Returns, r.Net, r.SystemBalance,
            r.Net - r.SystemBalance, r.CreditLimit
        };

        private static object?[] AgingTotals(List<SpAgingRow> rows) => new object?[]
        {
            null, "الإجمالي", rows.Sum(r => r.OpeningBalance), rows.Sum(r => r.NotDue),
            rows.Sum(r => r.Days1To30), rows.Sum(r => r.Days31To60), rows.Sum(r => r.Days61To90),
            rows.Sum(r => r.Over90), rows.Sum(r => r.TotalRemaining), rows.Sum(r => r.Returns),
            rows.Sum(r => r.Net), rows.Sum(r => r.SystemBalance),
            rows.Sum(r => r.Net - r.SystemBalance), null
        };

        private static List<ReportSummaryCard> AgingSummary(List<SpAgingRow> rows, string label) => new()
        {
            new($"صافي {label}", rows.Sum(r => r.Net)),
            new("غير مستحق بعد", rows.Sum(r => r.NotDue)),
            new("متأخر حتى 90 يومًا", rows.Sum(r => r.Days1To30 + r.Days31To60 + r.Days61To90)),
            new("متأخر أكثر من 90 يومًا", rows.Sum(r => r.Over90))
        };

        // ================================================================
        // صفوف الاستعلامات الداخلية
        // ================================================================

        private sealed class SpPartySalesRow
        {
            public string? Code { get; set; }
            public string? Name { get; set; }
            public int InvoiceCount { get; set; }
            public decimal Gross { get; set; }
            public decimal Returns { get; set; }
            public decimal Paid { get; set; }
            public decimal Remaining { get; set; }
            public decimal Net => Gross - Returns;
        }

        private sealed class SpItemSalesRow
        {
            public string? Code { get; set; }
            public string? Name { get; set; }
            public string? CategoryName { get; set; }
            public string? UnitName { get; set; }
            public decimal SoldQty { get; set; }
            public decimal RetQty { get; set; }
            public decimal SoldValue { get; set; }
            public decimal RetValue { get; set; }
            public decimal SoldCost { get; set; }
            public decimal NetQty => SoldQty - RetQty;
            public decimal NetValue => SoldValue - RetValue;
            // تكلفة المرتجع بمتوسط تكلفة الوحدة المباعة في الفترة.
            public decimal NetCost => SoldQty > 0
                ? SoldCost - RetQty * (SoldCost / SoldQty)
                : 0m;
            public decimal Margin => NetValue - NetCost;
        }

        private sealed class SpRepSalesRow
        {
            public int? SalesRepID { get; set; }
            public string? RepCode { get; set; }
            public string? RepName { get; set; }
            public decimal CommissionPercent { get; set; }
            public decimal MonthlyTarget { get; set; }
            public int InvoiceCount { get; set; }
            public decimal Gross { get; set; }
            public decimal Returns { get; set; }
            public decimal Net => Gross - Returns;
            public decimal CommissionEstimate => Net * CommissionPercent / 100m;
            public string DisplayName => !SalesRepID.HasValue
                ? "بدون مندوب"
                : !string.IsNullOrWhiteSpace(RepName) ? RepName
                : !string.IsNullOrWhiteSpace(RepCode) ? RepCode
                : $"مندوب {SalesRepID}";
        }

        private sealed class SpAgingRow
        {
            public string? Code { get; set; }
            public string? Name { get; set; }
            public decimal OpeningBalance { get; set; }
            public decimal NotDue { get; set; }
            public decimal Days1To30 { get; set; }
            public decimal Days31To60 { get; set; }
            public decimal Days61To90 { get; set; }
            public decimal Over90 { get; set; }
            public decimal TotalRemaining { get; set; }
            public decimal Returns { get; set; }
            public decimal SystemBalance { get; set; }
            public decimal CreditLimit { get; set; }
            public decimal Overdue => Days1To30 + Days31To60 + Days61To90 + Over90;
            public decimal Net => OpeningBalance + TotalRemaining - Returns;
        }

        private sealed class SpSalesReturnRow
        {
            public string? Code { get; set; }
            public string? Name { get; set; }
            public int ReturnCount { get; set; }
            public decimal Returns { get; set; }
            public decimal Gross { get; set; }
            public string? Reasons { get; set; }
        }

        private sealed class SpSalesOpenRow
        {
            public int DocTypeCode { get; set; }
            public string? DocNumber { get; set; }
            public string? CustomerName { get; set; }
            public DateTime DocDate { get; set; }
            public DateTime? DueDate { get; set; }
            public int StatusCode { get; set; }
            public decimal TotalValue { get; set; }
            public decimal RemainingValue { get; set; }
        }

        private sealed class SpItemPurchaseRow
        {
            public string? Code { get; set; }
            public string? Name { get; set; }
            public string? CategoryName { get; set; }
            public string? UnitName { get; set; }
            public decimal BoughtQty { get; set; }
            public decimal RetQty { get; set; }
            public decimal BoughtValue { get; set; }
            public decimal RetValue { get; set; }
            public decimal? LastPrice { get; set; }
            public DateTime? LastDate { get; set; }
            public string? LastSupplier { get; set; }
            public decimal NetQty => BoughtQty - RetQty;
            public decimal NetValue => BoughtValue - RetValue;
        }

        private sealed class SpPurchaseOpenRow
        {
            public int DocTypeCode { get; set; }
            public string? DocNumber { get; set; }
            public string? SupplierName { get; set; }
            public DateTime DocDate { get; set; }
            public DateTime? DueDate { get; set; }
            public int StatusCode { get; set; }
            public decimal TotalQty { get; set; }
            public decimal RemainingQty { get; set; }
            public decimal RemainingValue { get; set; }
        }

        private sealed class SpPurchaseRequestRow
        {
            public int RequestID { get; set; }
            public string? RequestNumber { get; set; }
            public DateTime RequestDate { get; set; }
            public DateTime? RequiredDate { get; set; }
            public string? DepartmentNameAr { get; set; }
            public int RequestStatus { get; set; }
            public string? ItemCode { get; set; }
            public string? ItemNameAr { get; set; }
            public string? UnitNameAr { get; set; }
            public decimal RequestedQty { get; set; }
            public decimal? ApprovedQty { get; set; }
            public decimal OrderedQty { get; set; }
            public decimal EstimatedPrice { get; set; }
            public decimal RemainingQty => (ApprovedQty ?? RequestedQty) - OrderedQty;
            public decimal RemainingValue => RemainingQty * EstimatedPrice;
        }
    }
}
