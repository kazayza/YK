using YKCoatings.Models;

namespace YKCoatings.Services
{
    /// <summary>
    /// لوحة المؤشرات التنفيذية: تجميع من مصادر التقارير نفسها بفترة موحدة
    /// ومقارنة بالفترة السابقة المساوية. كل مؤشر يظهر فقط لمن يملك صلاحية
    /// تقريره المصدر، فلا تتسرب أرقام لمن لا يملكها.
    /// </summary>
    public sealed partial class ReportService
    {
        private sealed class KpiScalars
        {
            public decimal NetSales { get; set; }
            public decimal NetSalesPrev { get; set; }
            public decimal NetPurchases { get; set; }
            public decimal NetPurchasesPrev { get; set; }
            public decimal GoodQty { get; set; }
            public decimal GoodQtyPrev { get; set; }
            public decimal WasteQty { get; set; }
            public decimal CashAndBank { get; set; }
            public decimal Receivables { get; set; }
            public decimal ReceivablesOverdue { get; set; }
            public decimal Payables { get; set; }
            public decimal ChequesDueSoon { get; set; }
            public int BelowReorder { get; set; }
            public int PendingPurchaseDocs { get; set; }
        }

        public async Task<ReportTable> GetKpiDashboardAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_KPI", "لوحة المؤشرات التنفيذية");
            filter.ValidatePeriod();

            var to = (filter.To ?? DateTime.Today).Date;
            var from = (filter.From ?? new DateTime(to.Year, to.Month, 1)).Date;
            var days = (to - from).Days + 1;
            var prevTo = from.AddDays(-1);
            var prevFrom = prevTo.AddDays(-(days - 1));

            var sql = @"
                SELECT
                -- صافي المبيعات بالمحلي (معتمد فقط، بعد المرتجعات المعتمدة)
                (SELECT ISNULL(SUM(TotalAmount * CASE WHEN ISNULL(ExchangeRate,0)>0 THEN ExchangeRate ELSE 1 END),0)
                   FROM dbo.SalesInvoices WHERE InvoiceStatus IN (3,4,5) AND InvoiceDate>=@From AND InvoiceDate<DATEADD(DAY,1,@To))
                -(SELECT ISNULL(SUM(TotalAmount),0) FROM dbo.SalesReturns
                   WHERE ReturnStatus=3 AND ReturnDate>=@From AND ReturnDate<DATEADD(DAY,1,@To)) AS NetSales,
                (SELECT ISNULL(SUM(TotalAmount * CASE WHEN ISNULL(ExchangeRate,0)>0 THEN ExchangeRate ELSE 1 END),0)
                   FROM dbo.SalesInvoices WHERE InvoiceStatus IN (3,4,5) AND InvoiceDate>=@PrevFrom AND InvoiceDate<DATEADD(DAY,1,@PrevTo))
                -(SELECT ISNULL(SUM(TotalAmount),0) FROM dbo.SalesReturns
                   WHERE ReturnStatus=3 AND ReturnDate>=@PrevFrom AND ReturnDate<DATEADD(DAY,1,@PrevTo)) AS NetSalesPrev,
                -- صافي المشتريات بالمحلي
                (SELECT ISNULL(SUM(TotalAmount * CASE WHEN ISNULL(ExchangeRate,0)>0 THEN ExchangeRate ELSE 1 END),0)
                   FROM dbo.PurchaseInvoices WHERE InvoiceStatus IN (3,4,5,6) AND InvoiceDate>=@From AND InvoiceDate<DATEADD(DAY,1,@To))
                -(SELECT ISNULL(SUM(TotalAmount),0) FROM dbo.PurchaseReturns
                   WHERE ReturnStatus=3 AND ReturnDate>=@From AND ReturnDate<DATEADD(DAY,1,@To)) AS NetPurchases,
                (SELECT ISNULL(SUM(TotalAmount * CASE WHEN ISNULL(ExchangeRate,0)>0 THEN ExchangeRate ELSE 1 END),0)
                   FROM dbo.PurchaseInvoices WHERE InvoiceStatus IN (3,4,5,6) AND InvoiceDate>=@PrevFrom AND InvoiceDate<DATEADD(DAY,1,@PrevTo))
                -(SELECT ISNULL(SUM(TotalAmount),0) FROM dbo.PurchaseReturns
                   WHERE ReturnStatus=3 AND ReturnDate>=@PrevFrom AND ReturnDate<DATEADD(DAY,1,@PrevTo)) AS NetPurchasesPrev,
                -- الإنتاج الجيد والهالك
                (SELECT ISNULL(SUM(GoodQty),0) FROM dbo.ProductionBatches
                   WHERE BatchDate>=@From AND BatchDate<DATEADD(DAY,1,@To)) AS GoodQty,
                (SELECT ISNULL(SUM(GoodQty),0) FROM dbo.ProductionBatches
                   WHERE BatchDate>=@PrevFrom AND BatchDate<DATEADD(DAY,1,@PrevTo)) AS GoodQtyPrev,
                (SELECT ISNULL(SUM(WasteQty+RejectedQty),0) FROM dbo.ProductionBatches
                   WHERE BatchDate>=@From AND BatchDate<DATEADD(DAY,1,@To)) AS WasteQty,
                -- النقدية والبنوك الحالية
                (SELECT ISNULL(SUM(CurrentBalance),0) FROM dbo.CashBoxes WHERE IsActive=1)
                +(SELECT ISNULL(SUM(CurrentBalance),0) FROM dbo.BankAccounts WHERE IsActive=1) AS CashAndBank,
                -- الذمم كما في أرصدة النظام
                (SELECT ISNULL(SUM(CurrentBalance),0) FROM dbo.Customers WHERE CurrentBalance>0) AS Receivables,
                (SELECT ISNULL(SUM(TotalAmount-PaidAmount),0) FROM dbo.SalesInvoices
                   WHERE InvoiceStatus IN (3,4,5) AND TotalAmount>PaidAmount
                     AND ISNULL(DueDate,InvoiceDate) < CONVERT(date,GETDATE())) AS ReceivablesOverdue,
                (SELECT ISNULL(SUM(CurrentBalance),0) FROM dbo.Suppliers WHERE CurrentBalance>0) AS Payables,
                -- شيكات واردة مستحقة خلال سبعة أيام ولم تُحصَّل أو ترتد
                (SELECT ISNULL(SUM(Amount),0) FROM dbo.Cheques
                   WHERE CollectionDate IS NULL AND BounceDate IS NULL
                     AND DueDate>=CONVERT(date,GETDATE()) AND DueDate<=DATEADD(DAY,7,CONVERT(date,GETDATE()))) AS ChequesDueSoon,
                -- أصناف تحت حد إعادة الطلب
                (SELECT COUNT(*) FROM dbo.Items i
                   WHERE i.IsActive=1 AND i.ReorderLevel>0
                     AND ISNULL((SELECT SUM(CurrentQty) FROM dbo.InventoryBalance b WHERE b.ItemID=i.ItemID),0) <= i.ReorderLevel) AS BelowReorder,
                -- مستندات شراء معلقة: طلبات معتمدة لم تُنفذ + استلامات غير مفوترة
                (SELECT COUNT(*) FROM dbo.PurchaseRequests WHERE RequestStatus=3)
                +(SELECT COUNT(*) FROM dbo.GoodsReceiptNotes WHERE LinkedInvoiceID IS NULL) AS PendingPurchaseDocs";

            var rows = await QueryAsync<KpiScalars>(sql, new
            {
                From = from,
                To = to,
                PrevFrom = prevFrom,
                PrevTo = prevTo
            });
            var k = rows.FirstOrDefault() ?? new KpiScalars();

            var canSales = await HasViewAsync("SCR_RPT_SALES_CUST");
            var canPurchases = await HasViewAsync("SCR_RPT_PUR_SUP");
            var canProduction = await HasViewAsync("SCR_RPT_PROD_OUTPUT");
            var canCash = await HasViewAsync("SCR_RPT_CASHFLOW");
            var canCustAging = await HasViewAsync("SCR_RPT_CUST_AGING");
            var canSupAging = await HasViewAsync("SCR_RPT_SUP_AGING");
            var canCheques = await HasViewAsync("SCR_RPT_CHEQUES");
            var canReorder = await HasViewAsync("SCR_RPT_REORDER");
            var canPurchaseOpen = await HasViewAsync("SCR_RPT_PO_OPEN");
            var canPendingDeliveries = await HasViewAsync(PendingDeliveryCode);

            static decimal? Change(decimal current, decimal previous) =>
                previous == 0 ? null : (current - previous) / Math.Abs(previous) * 100m;

            var tableRows = new List<object?[]>();
            var summary = new List<ReportSummaryCard>();

            if (canSales)
            {
                tableRows.Add(new object?[] { "صافي المبيعات", k.NetSales, k.NetSalesPrev, Change(k.NetSales, k.NetSalesPrev), "معتمد فقط، بعد المرتجعات، بالعملة المحلية" });
                summary.Add(new ReportSummaryCard("صافي مبيعات الفترة (ج.م)", k.NetSales));
            }
            if (canPurchases)
            {
                tableRows.Add(new object?[] { "صافي المشتريات", k.NetPurchases, k.NetPurchasesPrev, Change(k.NetPurchases, k.NetPurchasesPrev), "معتمد فقط، بعد مرتجعات الشراء، بالعملة المحلية" });
                summary.Add(new ReportSummaryCard("صافي مشتريات الفترة (ج.م)", k.NetPurchases));
            }
            if (canProduction)
            {
                var wastePct = (k.GoodQty + k.WasteQty) == 0 ? 0 : k.WasteQty / (k.GoodQty + k.WasteQty) * 100m;
                tableRows.Add(new object?[] { "الإنتاج الجيد (كمية)", k.GoodQty, k.GoodQtyPrev, Change(k.GoodQty, k.GoodQtyPrev), $"هالك ومرفوض الفترة: {k.WasteQty:#,##0.###} ({wastePct:0.0}%)" });
            }
            if (canCash)
            {
                tableRows.Add(new object?[] { "النقدية والبنوك (حاليًا)", k.CashAndBank, null, null, "أرصدة الخزائن والحسابات البنكية النشطة الآن" });
                summary.Add(new ReportSummaryCard("النقدية والبنوك الآن (ج.م)", k.CashAndBank));
            }
            if (canCustAging)
            {
                tableRows.Add(new object?[] { "ذمم العملاء", k.Receivables, null, null, $"منها متأخر عن الاستحقاق: {k.ReceivablesOverdue:#,##0.00}" });
                summary.Add(new ReportSummaryCard("ذمم العملاء (ج.م)", k.Receivables, hint: $"متأخر: {k.ReceivablesOverdue:#,##0}"));
            }
            if (canSupAging)
                tableRows.Add(new object?[] { "ذمم الموردين", k.Payables, null, null, "كما في أرصدة النظام الحالية" });
            if (canCheques)
                tableRows.Add(new object?[] { "شيكات مستحقة خلال 7 أيام", k.ChequesDueSoon, null, null, "غير محصلة وغير مرتدة" });
            if (canReorder)
                tableRows.Add(new object?[] { "أصناف تحت حد إعادة الطلب (عدد)", k.BelowReorder, null, null, "من الأصناف المحدد لها حد إعادة طلب" });
            if (canPurchaseOpen)
                tableRows.Add(new object?[] { "مستندات شراء معلقة (عدد)", k.PendingPurchaseDocs, null, null, "طلبات معتمدة لم تُنفذ + استلامات غير مفوترة" });
            if (canPendingDeliveries)
            {
                var pendingDeliveries = await QueryPendingDeliveriesAsync();
                var ready = pendingDeliveries.Count(l => l.ReadinessKind == "ok");
                tableRows.Add(new object?[] { "تسليمات متبقية للعملاء (عدد)", pendingDeliveries.Count, null, null,
                    $"سطور أوامر بيع متبقية، منها {ready} جاهز للتسليم الآن" });
            }

            // عمود التغير يظهر فقط إن وجدت قيمة تغير حقيقية واحدة على الأقل.
            var showChange = tableRows.Any(r => r[3] is not null);
            var columns = new List<ReportColumn>
            {
                new("المؤشر", width: 34),
                new("الفترة الحالية (ج.م)", ReportColumnKind.Money),
                new("الفترة السابقة (ج.م)", ReportColumnKind.Money)
            };
            if (showChange) columns.Add(new("التغير", ReportColumnKind.Percent));
            columns.Add(new("ملحوظة", width: 44));
            var displayRows = showChange
                ? tableRows
                : tableRows.Select(r => new object?[] { r[0], r[1], r[2], r[4] }).ToList();

            var effectiveFilter = new ReportFilter { From = from, To = to };
            return Table("لوحة المؤشرات التنفيذية", effectiveFilter,
                "المقارنة بالفترة السابقة المساوية في عدد الأيام. كل مؤشر يظهر فقط لمن يملك صلاحية تقريره المصدر؛ "
                + "إن غاب مؤشر فسببه الصلاحية لا البيانات. الذمم والنقدية أرصدة حالية لا ترتبط بالفترة.",
                columns,
                displayRows,
                summary: summary,
                filterText: $"الفترة السابقة: من {prevFrom:yyyy-MM-dd} إلى {prevTo:yyyy-MM-dd}");
        }
    }
}
