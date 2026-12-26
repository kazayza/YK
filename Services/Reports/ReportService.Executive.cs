using System.Globalization;
using YKCoatings.Models;

namespace YKCoatings.Services
{
    /// <summary>
    /// لوحة القيادة التنفيذية: تجميع حي من مصادر التقارير نفسها.
    /// المستندات المعتمدة فقط في الأرقام، والمبالغ بالعملة المحلية،
    /// وكل عنصر محجوب خادميًا بصلاحية تقريره المصدر فلا يصل رقم
    /// إلى متصفح من لا يملك صلاحيته.
    /// </summary>
    public sealed partial class ReportService
    {
        private sealed class ExecScalars
        {
            public decimal NetSales { get; set; }
            public decimal NetSalesPrev { get; set; }
            public decimal NetPurchases { get; set; }
            public decimal NetPurchasesPrev { get; set; }
            public decimal CashAndBank { get; set; }
            public decimal ProductionQty { get; set; }
            public decimal ProductionQtyPrev { get; set; }
            public int ChequesDueCount { get; set; }
            public decimal ChequesDueAmount { get; set; }
        }

        private sealed class ExecMonthlyRow
        {
            public DateTime MonthStart { get; set; }
            public int Kind { get; set; } // 1 مبيعات، 2 مشتريات، 3 إنتاج
            public decimal Value { get; set; }
        }

        private sealed class ExecMarginRow
        {
            public int ItemID { get; set; }
            public int PeriodKey { get; set; } // 0 سابقة، 1 حالية
            public DateTime? MonthStart { get; set; }
            public decimal SoldQty { get; set; }
            public decimal SoldValue { get; set; }
            public decimal SoldCost { get; set; }
            public decimal RetQty { get; set; }
            public decimal RetValue { get; set; }
        }

        private sealed class ExecAgingRow
        {
            public decimal NotDue { get; set; }
            public decimal Days1To30 { get; set; }
            public decimal Days31To60 { get; set; }
            public decimal Days61To90 { get; set; }
            public decimal Over90 { get; set; }
            public int InvoiceCount { get; set; }
        }

        private sealed class ExecCashRow
        {
            public int Bucket { get; set; }
            public int Kind { get; set; } // 1 مقبوضات، 2 مدفوعات
            public decimal Value { get; set; }
        }

        private sealed class ExecNameValueRow
        {
            public string? Name { get; set; }
            public decimal Value { get; set; }
        }

        private sealed class ExecShortageRow
        {
            public string? ItemName { get; set; }
            public decimal Shortage { get; set; }
            public string? UnitName { get; set; }
            public int TotalCount { get; set; }
        }

        private sealed class ExecPendingRow
        {
            public string DocType { get; set; } = "";
            public int Count { get; set; }
        }

        private sealed class ExecLatestRow
        {
            public string DocType { get; set; } = "";
            public string Number { get; set; } = "";
            public string Party { get; set; } = "";
            public DateTime DocDate { get; set; }
            public decimal? Amount { get; set; }
            public string Status { get; set; } = "";
            public string StatusKind { get; set; } = "info";
        }

        private static readonly string[] ExecMonthNames =
        {
            "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
            "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"
        };

        public async Task<ExecutiveDashboardDto> GetExecutiveDashboardAsync(DateTime from, DateTime to)
        {
            await RequireViewAsync("SCR_RPT_EXEC", "لوحة القيادة التنفيذية");
            from = from.Date;
            to = to.Date;
            if (from > to)
                throw new ArgumentException("تاريخ بداية الفترة يجب ألا يتجاوز تاريخ نهايتها.");
            var days = (to - from).Days + 1;
            if (days > 1826)
                throw new ArgumentException("الفترة أطول من خمس سنوات؛ اختر فترة أقصر.");
            var prevTo = from.AddDays(-1);
            var prevFrom = prevTo.AddDays(-(days - 1));
            var today = DateTime.Today;
            var monthStart = new DateTime(today.Year, today.Month, 1);
            var seriesFrom = monthStart.AddMonths(-11);
            var cashFrom = today.AddDays(-83); // 12 أسبوعًا تنتهي اليوم

            var dto = new ExecutiveDashboardDto
            {
                From = from,
                To = to,
                PreviousFrom = prevFrom,
                PreviousTo = prevTo,
                UpdatedAt = DateTime.Now,
                CanSales = await HasViewAsync("SCR_RPT_SALES_CUST"),
                CanSalesItem = await HasViewAsync("SCR_RPT_SALES_ITEM"),
                CanPurchases = await HasViewAsync("SCR_RPT_PUR_SUP"),
                CanPurchaseItem = await HasViewAsync("SCR_RPT_PUR_ITEM"),
                CanCash = await HasViewAsync("SCR_RPT_CASHFLOW"),
                CanCustomerAging = await HasViewAsync("SCR_RPT_CUST_AGING"),
                CanSupplierAging = await HasViewAsync("SCR_RPT_SUP_AGING"),
                CanProduction = await HasViewAsync("SCR_RPT_PROD_OUTPUT"),
                CanReorder = await HasViewAsync("SCR_RPT_REORDER"),
                CanCheques = await HasViewAsync("SCR_RPT_CHEQUES")
            };
            var canSalesOpen = await HasViewAsync("SCR_RPT_SALES_OPEN");
            var canPoOpen = await HasViewAsync("SCR_RPT_PO_OPEN");
            var canPrOpen = await HasViewAsync("SCR_RPT_PR_OPEN");
            var canProdOrders = await HasViewAsync("SCR_RPT_PROD_ORDERS");
            var canMatIssue = await HasViewAsync("SCR_RPT_MAT_ISSUE");

            var parameters = new
            {
                From = from,
                To = to,
                PrevFrom = prevFrom,
                PrevTo = prevTo,
                Today = today,
                SeriesFrom = seriesFrom,
                CashFrom = cashFrom
            };

            // ---------- الأرقام الأساسية ----------
            string E(bool can, string sql) => can ? sql : "CAST(0 AS DECIMAL(18,2))";
            string NetSales(string f, string t) =>
                $@"(SELECT ISNULL(SUM(TotalAmount * CASE WHEN ISNULL(ExchangeRate,0)>0 THEN ExchangeRate ELSE 1 END),0)
                      FROM dbo.SalesInvoices WHERE InvoiceStatus IN (3,4,5)
                        AND InvoiceDate>={f} AND InvoiceDate<DATEADD(DAY,1,{t}))
                  -(SELECT ISNULL(SUM(TotalAmount),0) FROM dbo.SalesReturns
                      WHERE ReturnStatus=3 AND ReturnDate>={f} AND ReturnDate<DATEADD(DAY,1,{t}))";
            string NetPurchases(string f, string t) =>
                $@"(SELECT ISNULL(SUM(TotalAmount * CASE WHEN ISNULL(ExchangeRate,0)>0 THEN ExchangeRate ELSE 1 END),0)
                      FROM dbo.PurchaseInvoices WHERE InvoiceStatus IN (3,4,5,6)
                        AND InvoiceDate>={f} AND InvoiceDate<DATEADD(DAY,1,{t}))
                  -(SELECT ISNULL(SUM(TotalAmount),0) FROM dbo.PurchaseReturns
                      WHERE ReturnStatus=3 AND ReturnDate>={f} AND ReturnDate<DATEADD(DAY,1,{t}))";
            string Production(string f, string t) =>
                $@"(SELECT ISNULL(SUM(GoodQty),0) FROM dbo.ProductionBatches
                      WHERE BatchStatus<>1 AND BatchDate>={f} AND BatchDate<DATEADD(DAY,1,{t}))";

            var scalarRows = await QueryAsync<ExecScalars>($@"
                SELECT
                    {E(dto.CanSales, NetSales("@From", "@To"))} AS NetSales,
                    {E(dto.CanSales, NetSales("@PrevFrom", "@PrevTo"))} AS NetSalesPrev,
                    {E(dto.CanPurchases, NetPurchases("@From", "@To"))} AS NetPurchases,
                    {E(dto.CanPurchases, NetPurchases("@PrevFrom", "@PrevTo"))} AS NetPurchasesPrev,
                    {E(dto.CanCash, @"(SELECT ISNULL(SUM(CurrentBalance),0) FROM dbo.CashBoxes WHERE IsActive=1)
                                      +(SELECT ISNULL(SUM(CurrentBalance),0) FROM dbo.BankAccounts WHERE IsActive=1)")} AS CashAndBank,
                    {E(dto.CanProduction, Production("@From", "@To"))} AS ProductionQty,
                    {E(dto.CanProduction, Production("@PrevFrom", "@PrevTo"))} AS ProductionQtyPrev,
                    {(dto.CanCheques
                        ? @"(SELECT COUNT(*) FROM dbo.Cheques WHERE ChequeStatus IN (1,2)
                               AND DueDate>=@Today AND DueDate<=DATEADD(DAY,7,@Today))"
                        : "0")} AS ChequesDueCount,
                    {E(dto.CanCheques, @"(SELECT ISNULL(SUM(Amount),0) FROM dbo.Cheques
                                            WHERE ChequeStatus IN (1,2)
                                              AND DueDate>=@Today AND DueDate<=DATEADD(DAY,7,@Today))")} AS ChequesDueAmount",
                parameters);
            var k = scalarRows.FirstOrDefault() ?? new ExecScalars();
            dto.Alerts.ChequesDueCount = k.ChequesDueCount;
            dto.Alerts.ChequesDueAmount = k.ChequesDueAmount;

            // ---------- سلاسل 12 شهرًا ----------
            var months = Enumerable.Range(0, 12).Select(i => seriesFrom.AddMonths(i)).ToList();
            dto.MonthLabels = months.Select(m => ExecMonthNames[m.Month - 1]).ToList();
            var monthly = new List<ExecMonthlyRow>();
            if (dto.CanSales)
                monthly.AddRange(await QueryAsync<ExecMonthlyRow>(@"
                    SELECT DATEFROMPARTS(YEAR(InvoiceDate),MONTH(InvoiceDate),1) AS MonthStart, 1 AS Kind,
                           SUM(TotalAmount * CASE WHEN ISNULL(ExchangeRate,0)>0 THEN ExchangeRate ELSE 1 END) AS Value
                    FROM dbo.SalesInvoices
                    WHERE InvoiceStatus IN (3,4,5) AND InvoiceDate>=@SeriesFrom AND InvoiceDate<DATEADD(DAY,1,@Today)
                    GROUP BY DATEFROMPARTS(YEAR(InvoiceDate),MONTH(InvoiceDate),1)
                    UNION ALL
                    SELECT DATEFROMPARTS(YEAR(ReturnDate),MONTH(ReturnDate),1), 1, -SUM(TotalAmount)
                    FROM dbo.SalesReturns
                    WHERE ReturnStatus=3 AND ReturnDate>=@SeriesFrom AND ReturnDate<DATEADD(DAY,1,@Today)
                    GROUP BY DATEFROMPARTS(YEAR(ReturnDate),MONTH(ReturnDate),1)", parameters));
            if (dto.CanPurchases)
                monthly.AddRange(await QueryAsync<ExecMonthlyRow>(@"
                    SELECT DATEFROMPARTS(YEAR(InvoiceDate),MONTH(InvoiceDate),1) AS MonthStart, 2 AS Kind,
                           SUM(TotalAmount * CASE WHEN ISNULL(ExchangeRate,0)>0 THEN ExchangeRate ELSE 1 END) AS Value
                    FROM dbo.PurchaseInvoices
                    WHERE InvoiceStatus IN (3,4,5,6) AND InvoiceDate>=@SeriesFrom AND InvoiceDate<DATEADD(DAY,1,@Today)
                    GROUP BY DATEFROMPARTS(YEAR(InvoiceDate),MONTH(InvoiceDate),1)
                    UNION ALL
                    SELECT DATEFROMPARTS(YEAR(ReturnDate),MONTH(ReturnDate),1), 2, -SUM(TotalAmount)
                    FROM dbo.PurchaseReturns
                    WHERE ReturnStatus=3 AND ReturnDate>=@SeriesFrom AND ReturnDate<DATEADD(DAY,1,@Today)
                    GROUP BY DATEFROMPARTS(YEAR(ReturnDate),MONTH(ReturnDate),1)", parameters));
            if (dto.CanProduction)
                monthly.AddRange(await QueryAsync<ExecMonthlyRow>(@"
                    SELECT DATEFROMPARTS(YEAR(BatchDate),MONTH(BatchDate),1) AS MonthStart, 3 AS Kind,
                           SUM(ISNULL(GoodQty,0)) AS Value
                    FROM dbo.ProductionBatches
                    WHERE BatchStatus<>1 AND BatchDate>=@SeriesFrom AND BatchDate<DATEADD(DAY,1,@Today)
                    GROUP BY DATEFROMPARTS(YEAR(BatchDate),MONTH(BatchDate),1)", parameters));

            List<decimal> Series(int kind) => months
                .Select(m => monthly.Where(r => r.Kind == kind && r.MonthStart == m).Sum(r => r.Value))
                .ToList();
            dto.MonthlySales = Series(1);
            dto.MonthlyPurchases = Series(2);
            var monthlyProduction = Series(3);

            // ---------- الهامش (صلاحية مقيدة) ----------
            decimal? margin = null, marginPrev = null;
            var monthlyMargin = months.Select(_ => 0m).ToList();
            if (dto.CanSalesItem)
            {
                var marginRows = await QueryAsync<ExecMarginRow>(@$"
                    WITH Sold AS (
                        SELECT sid.ItemID,
                               CASE WHEN si.InvoiceDate>=@From THEN 1 ELSE 0 END AS PeriodKey,
                               SUM(sid.Quantity) AS SoldQty,
                               SUM(ISNULL(sid.LineTotal,0) * {FxSi}) AS SoldValue,
                               SUM(sid.Quantity * ISNULL(sid.UnitCost,0)) AS SoldCost
                        FROM dbo.SalesInvoiceDetails sid
                        INNER JOIN dbo.SalesInvoices si ON si.InvoiceID=sid.InvoiceID
                        WHERE si.InvoiceStatus IN (3,4,5)
                          AND si.InvoiceDate>=@PrevFrom AND si.InvoiceDate<DATEADD(DAY,1,@To)
                        GROUP BY sid.ItemID, CASE WHEN si.InvoiceDate>=@From THEN 1 ELSE 0 END
                    ), Ret AS (
                        SELECT srd.ItemID,
                               CASE WHEN sr.ReturnDate>=@From THEN 1 ELSE 0 END AS PeriodKey,
                               SUM(srd.Quantity) AS RetQty,
                               SUM(ISNULL(srd.LineTotal,0)) AS RetValue
                        FROM dbo.SalesReturnDetails srd
                        INNER JOIN dbo.SalesReturns sr ON sr.ReturnID=srd.ReturnID
                        WHERE sr.ReturnStatus=3
                          AND sr.ReturnDate>=@PrevFrom AND sr.ReturnDate<DATEADD(DAY,1,@To)
                        GROUP BY srd.ItemID, CASE WHEN sr.ReturnDate>=@From THEN 1 ELSE 0 END
                    ), Keys AS (
                        SELECT ItemID, PeriodKey FROM Sold UNION SELECT ItemID, PeriodKey FROM Ret
                    )
                    SELECT k.ItemID, k.PeriodKey,
                           ISNULL(s.SoldQty,0) AS SoldQty, ISNULL(s.SoldValue,0) AS SoldValue,
                           ISNULL(s.SoldCost,0) AS SoldCost,
                           ISNULL(r.RetQty,0) AS RetQty, ISNULL(r.RetValue,0) AS RetValue
                    FROM Keys k
                    LEFT JOIN Sold s ON s.ItemID=k.ItemID AND s.PeriodKey=k.PeriodKey
                    LEFT JOIN Ret r ON r.ItemID=k.ItemID AND r.PeriodKey=k.PeriodKey",
                    parameters);
                margin = ExecMarginPercent(marginRows.Where(r => r.PeriodKey == 1));
                marginPrev = ExecMarginPercent(marginRows.Where(r => r.PeriodKey == 0));

                var monthlyMarginRows = await QueryAsync<ExecMarginRow>(@$"
                    WITH Sold AS (
                        SELECT sid.ItemID,
                               DATEFROMPARTS(YEAR(si.InvoiceDate),MONTH(si.InvoiceDate),1) AS MonthStart,
                               SUM(sid.Quantity) AS SoldQty,
                               SUM(ISNULL(sid.LineTotal,0) * {FxSi}) AS SoldValue,
                               SUM(sid.Quantity * ISNULL(sid.UnitCost,0)) AS SoldCost
                        FROM dbo.SalesInvoiceDetails sid
                        INNER JOIN dbo.SalesInvoices si ON si.InvoiceID=sid.InvoiceID
                        WHERE si.InvoiceStatus IN (3,4,5)
                          AND si.InvoiceDate>=@SeriesFrom AND si.InvoiceDate<DATEADD(DAY,1,@Today)
                        GROUP BY sid.ItemID, DATEFROMPARTS(YEAR(si.InvoiceDate),MONTH(si.InvoiceDate),1)
                    ), Ret AS (
                        SELECT srd.ItemID,
                               DATEFROMPARTS(YEAR(sr.ReturnDate),MONTH(sr.ReturnDate),1) AS MonthStart,
                               SUM(srd.Quantity) AS RetQty,
                               SUM(ISNULL(srd.LineTotal,0)) AS RetValue
                        FROM dbo.SalesReturnDetails srd
                        INNER JOIN dbo.SalesReturns sr ON sr.ReturnID=srd.ReturnID
                        WHERE sr.ReturnStatus=3
                          AND sr.ReturnDate>=@SeriesFrom AND sr.ReturnDate<DATEADD(DAY,1,@Today)
                        GROUP BY srd.ItemID, DATEFROMPARTS(YEAR(sr.ReturnDate),MONTH(sr.ReturnDate),1)
                    ), Keys AS (
                        SELECT ItemID, MonthStart FROM Sold UNION SELECT ItemID, MonthStart FROM Ret
                    )
                    SELECT k.ItemID, 1 AS PeriodKey, k.MonthStart,
                           ISNULL(s.SoldQty,0) AS SoldQty, ISNULL(s.SoldValue,0) AS SoldValue,
                           ISNULL(s.SoldCost,0) AS SoldCost,
                           ISNULL(r.RetQty,0) AS RetQty, ISNULL(r.RetValue,0) AS RetValue
                    FROM Keys k
                    LEFT JOIN Sold s ON s.ItemID=k.ItemID AND s.MonthStart=k.MonthStart
                    LEFT JOIN Ret r ON r.ItemID=k.ItemID AND r.MonthStart=k.MonthStart",
                    parameters);
                monthlyMargin = months
                    .Select(m => ExecMarginPercent(monthlyMarginRows.Where(r => r.MonthStart == m)) ?? 0m)
                    .ToList();
            }

            // ---------- أعمار الذمم ----------
            if (dto.CanSupplierAging)
                dto.SupplierAging = await ExecAgingAsync(
                    "dbo.PurchaseInvoices", "InvoiceStatus IN (3,4,5,6)", parameters);
            if (dto.CanCustomerAging)
                dto.CustomerAging = await ExecAgingAsync(
                    "dbo.SalesInvoices", "InvoiceStatus IN (3,4,5)", parameters);

            // ---------- التدفق النقدي الأسبوعي ----------
            dto.CashflowLabels = Enumerable.Range(0, 12)
                .Select(i => cashFrom.AddDays(i * 7).ToString("dd/MM"))
                .ToList();
            dto.CashReceipts = Enumerable.Repeat(0m, 12).ToList();
            dto.CashPayments = Enumerable.Repeat(0m, 12).ToList();
            if (dto.CanCash)
            {
                const string localRv = "ISNULL(NULLIF(rv.AmountLocal,0), rv.Amount * ISNULL(NULLIF(rv.ExchangeRate,0),1))";
                const string localPv = "ISNULL(NULLIF(pv.AmountLocal,0), pv.Amount * ISNULL(NULLIF(pv.ExchangeRate,0),1))";
                var cashRows = await QueryAsync<ExecCashRow>($@"
                    SELECT DATEDIFF(DAY,@CashFrom,rv.ReceiptDate)/7 AS Bucket, 1 AS Kind,
                           SUM({localRv}) AS Value
                    FROM dbo.ReceiptVouchers rv
                    WHERE rv.ReceiptStatus=2 AND rv.ReceiptDate>=@CashFrom
                      AND rv.ReceiptDate<DATEADD(DAY,1,@Today)
                    GROUP BY DATEDIFF(DAY,@CashFrom,rv.ReceiptDate)/7
                    UNION ALL
                    SELECT DATEDIFF(DAY,@CashFrom,pv.PaymentDate)/7, 2, SUM({localPv})
                    FROM dbo.PaymentVouchers pv
                    WHERE pv.PaymentStatus=2 AND pv.PaymentDate>=@CashFrom
                      AND pv.PaymentDate<DATEADD(DAY,1,@Today)
                    GROUP BY DATEDIFF(DAY,@CashFrom,pv.PaymentDate)/7", parameters);
                foreach (var row in cashRows.Where(r => r.Bucket is >= 0 and < 12))
                {
                    if (row.Kind == 1) dto.CashReceipts[row.Bucket] = row.Value;
                    else dto.CashPayments[row.Bucket] = row.Value;
                }
            }
            var weeklyNet = dto.CashReceipts
                .Zip(dto.CashPayments, (receipt, payment) => receipt - payment).ToList();

            // ---------- هدف المبيعات الشهري ----------
            var targetValues = await QueryAsync<string?>(
                "SELECT SettingValue FROM dbo.SystemSettings WHERE SettingKey=N'ExecSalesTargetMonthly'",
                new { });
            var target = ExecParseDecimal(targetValues.FirstOrDefault());
            var achieved = dto.CanSales && dto.MonthlySales.Count > 0 ? dto.MonthlySales[^1] : 0m;
            dto.SalesTarget = new ExecutiveSalesTargetDto
            {
                MonthLabel = $"{ExecMonthNames[today.Month - 1]} {today.Year}",
                MonthlyTarget = target,
                Achieved = achieved,
                Percent = target > 0 ? achieved / target * 100m : 0m,
                Remaining = Math.Max(target - achieved, 0m),
                DaysRemaining = DateTime.DaysInMonth(today.Year, today.Month) - today.Day
            };

            // ---------- الأعلى والتوزيع ----------
            if (dto.CanSalesItem)
            {
                var topItems = await QueryAsync<ExecNameValueRow>(@$"
                    WITH Sold AS (
                        SELECT sid.ItemID, SUM(ISNULL(sid.LineTotal,0) * {FxSi}) AS Value
                        FROM dbo.SalesInvoiceDetails sid
                        INNER JOIN dbo.SalesInvoices si ON si.InvoiceID=sid.InvoiceID
                        WHERE si.InvoiceStatus IN (3,4,5)
                          AND si.InvoiceDate>=@From AND si.InvoiceDate<DATEADD(DAY,1,@To)
                        GROUP BY sid.ItemID
                    ), Ret AS (
                        SELECT srd.ItemID, SUM(ISNULL(srd.LineTotal,0)) AS Value
                        FROM dbo.SalesReturnDetails srd
                        INNER JOIN dbo.SalesReturns sr ON sr.ReturnID=srd.ReturnID
                        WHERE sr.ReturnStatus=3
                          AND sr.ReturnDate>=@From AND sr.ReturnDate<DATEADD(DAY,1,@To)
                        GROUP BY srd.ItemID
                    ), Keys AS (SELECT ItemID FROM Sold UNION SELECT ItemID FROM Ret)
                    SELECT TOP 5 i.ItemNameAr AS Name,
                           ISNULL(s.Value,0)-ISNULL(r.Value,0) AS Value
                    FROM Keys k
                    INNER JOIN dbo.Items i ON i.ItemID=k.ItemID
                    LEFT JOIN Sold s ON s.ItemID=k.ItemID
                    LEFT JOIN Ret r ON r.ItemID=k.ItemID
                    WHERE ISNULL(s.Value,0)-ISNULL(r.Value,0) > 0
                    ORDER BY Value DESC, i.ItemNameAr", parameters);
                dto.TopItems = topItems
                    .Select(r => new ExecutiveNameValueDto { Name = r.Name ?? "", Value = r.Value })
                    .ToList();
            }

            if (dto.CanSales)
            {
                var topCustomers = await QueryAsync<ExecNameValueRow>(@"
                    WITH Inv AS (
                        SELECT si.CustomerID,
                               SUM(ISNULL(si.TotalAmount,0) * CASE WHEN ISNULL(si.ExchangeRate,0)>0 THEN si.ExchangeRate ELSE 1 END) AS Value
                        FROM dbo.SalesInvoices si
                        WHERE si.InvoiceStatus IN (3,4,5)
                          AND si.InvoiceDate>=@From AND si.InvoiceDate<DATEADD(DAY,1,@To)
                        GROUP BY si.CustomerID
                    ), Ret AS (
                        SELECT sr.CustomerID, SUM(ISNULL(sr.TotalAmount,0)) AS Value
                        FROM dbo.SalesReturns sr
                        WHERE sr.ReturnStatus=3
                          AND sr.ReturnDate>=@From AND sr.ReturnDate<DATEADD(DAY,1,@To)
                        GROUP BY sr.CustomerID
                    ), Keys AS (SELECT CustomerID FROM Inv UNION SELECT CustomerID FROM Ret)
                    SELECT TOP 5 c.CustomerNameAr AS Name,
                           ISNULL(i.Value,0)-ISNULL(r.Value,0) AS Value
                    FROM Keys k
                    INNER JOIN dbo.Customers c ON c.CustomerID=k.CustomerID
                    LEFT JOIN Inv i ON i.CustomerID=k.CustomerID
                    LEFT JOIN Ret r ON r.CustomerID=k.CustomerID
                    WHERE ISNULL(i.Value,0)-ISNULL(r.Value,0) > 0
                    ORDER BY Value DESC, c.CustomerNameAr", parameters);
                dto.TopCustomers = topCustomers
                    .Select(r => new ExecutiveNameValueDto { Name = r.Name ?? "", Value = r.Value })
                    .ToList();
            }

            if (dto.CanPurchaseItem)
            {
                var mixRows = await QueryAsync<ExecNameValueRow>(@$"
                    WITH Bought AS (
                        SELECT i.CategoryID, SUM(ISNULL(pid.LineTotal,0) * {FxPi}) AS Value
                        FROM dbo.PurchaseInvoiceDetails pid
                        INNER JOIN dbo.PurchaseInvoices pi ON pi.InvoiceID=pid.InvoiceID
                        INNER JOIN dbo.Items i ON i.ItemID=pid.ItemID
                        WHERE pi.InvoiceStatus IN (3,4,5,6)
                          AND pi.InvoiceDate>=@From AND pi.InvoiceDate<DATEADD(DAY,1,@To)
                        GROUP BY i.CategoryID
                    ), Ret AS (
                        SELECT i.CategoryID, SUM(ISNULL(prd.LineTotal,0)) AS Value
                        FROM dbo.PurchaseReturnDetails prd
                        INNER JOIN dbo.PurchaseReturns pr ON pr.ReturnID=prd.ReturnID
                        INNER JOIN dbo.Items i ON i.ItemID=prd.ItemID
                        WHERE pr.ReturnStatus=3
                          AND pr.ReturnDate>=@From AND pr.ReturnDate<DATEADD(DAY,1,@To)
                        GROUP BY i.CategoryID
                    ), Keys AS (SELECT CategoryID FROM Bought UNION SELECT CategoryID FROM Ret)
                    SELECT ISNULL(cat.CategoryNameAr,N'بدون تصنيف') AS Name,
                           ISNULL(b.Value,0)-ISNULL(r.Value,0) AS Value
                    FROM Keys k
                    LEFT JOIN dbo.ItemCategories cat ON cat.CategoryID=k.CategoryID
                    LEFT JOIN Bought b ON b.CategoryID=k.CategoryID
                    LEFT JOIN Ret r ON r.CategoryID=k.CategoryID
                    WHERE ISNULL(b.Value,0)-ISNULL(r.Value,0) > 0
                    ORDER BY Value DESC", parameters);
                dto.PurchaseMix = mixRows.Take(5)
                    .Select(r => new ExecutiveNameValueDto { Name = r.Name ?? "", Value = r.Value })
                    .ToList();
                var other = mixRows.Skip(5).Sum(r => r.Value);
                if (other > 0)
                    dto.PurchaseMix.Add(new ExecutiveNameValueDto { Name = "أخرى", Value = other });
            }

            // ---------- التنبيهات ----------
            if (dto.CanReorder)
            {
                var shortages = await QueryAsync<ExecShortageRow>(@"
                    SELECT TOP 2 i.ItemNameAr AS ItemName, u.UnitNameAr AS UnitName,
                           (CASE WHEN ISNULL(i.ReorderLevel,0)>ISNULL(i.MinStockLevel,0)
                                 THEN ISNULL(i.ReorderLevel,0) ELSE ISNULL(i.MinStockLevel,0) END)
                           - (ISNULL(b.CurrentQty,0)-ISNULL(b.ReservedQty,0)) AS Shortage,
                           COUNT(*) OVER() AS TotalCount
                    FROM dbo.Items i
                    LEFT JOIN dbo.Units u ON u.UnitID=i.PrimaryUnitID
                    LEFT JOIN (
                        SELECT ItemID, SUM(ISNULL(CurrentQty,0)) AS CurrentQty,
                               SUM(ISNULL(ReservedQty,0)) AS ReservedQty
                        FROM dbo.InventoryBalance GROUP BY ItemID
                    ) b ON b.ItemID=i.ItemID
                    WHERE i.IsActive=1
                      AND (ISNULL(i.ReorderLevel,0)>0 OR ISNULL(i.MinStockLevel,0)>0)
                      AND ISNULL(b.CurrentQty,0)-ISNULL(b.ReservedQty,0) <=
                          CASE WHEN ISNULL(i.ReorderLevel,0)>ISNULL(i.MinStockLevel,0)
                               THEN ISNULL(i.ReorderLevel,0) ELSE ISNULL(i.MinStockLevel,0) END
                    ORDER BY Shortage DESC, i.ItemNameAr", new { });
                dto.Alerts.ReorderCount = shortages.FirstOrDefault()?.TotalCount ?? 0;
                dto.Alerts.TopShortages = shortages.Select(r => new ExecutiveShortageDto
                {
                    ItemName = r.ItemName ?? "",
                    Shortage = r.Shortage,
                    UnitName = r.UnitName
                }).ToList();
            }

            var pendingParts = new List<string>();
            if (canSalesOpen)
            {
                pendingParts.Add("SELECT N'فواتير مبيعات' AS DocType, COUNT(*) AS Count FROM dbo.SalesInvoices WHERE InvoiceStatus=2");
                pendingParts.Add("SELECT N'عروض أسعار', COUNT(*) FROM dbo.SalesQuotations WHERE QuotationStatus=2");
                pendingParts.Add("SELECT N'أوامر بيع', COUNT(*) FROM dbo.SalesOrders WHERE SOStatus=2");
            }
            if (canPoOpen)
            {
                pendingParts.Add("SELECT N'فواتير شراء', COUNT(*) FROM dbo.PurchaseInvoices WHERE InvoiceStatus=2");
                pendingParts.Add("SELECT N'أوامر شراء', COUNT(*) FROM dbo.PurchaseOrders WHERE POStatus=2");
            }
            if (canPrOpen)
                pendingParts.Add("SELECT N'طلبات شراء', COUNT(*) FROM dbo.PurchaseRequests WHERE RequestStatus=2");
            if (canProdOrders)
                pendingParts.Add("SELECT N'أوامر إنتاج مسودة', COUNT(*) FROM dbo.ProductionOrders WHERE OrderStatus=1");
            if (canMatIssue)
                pendingParts.Add("SELECT N'أذون صرف مسودة', COUNT(*) FROM dbo.MaterialIssueNotes WHERE IssueStatus=1");
            dto.CanPending = pendingParts.Count > 0;
            if (dto.CanPending)
            {
                var pending = await QueryAsync<ExecPendingRow>(
                    string.Join("\nUNION ALL\n", pendingParts), new { });
                dto.Alerts.PendingCount = pending.Sum(r => r.Count);
                dto.Alerts.PendingDetail = string.Join("، ",
                    pending.Where(r => r.Count > 0).Select(r => $"{r.DocType} {r.Count}"));
            }

            // تسليمات متبقية للعملاء (الصرف على مراحل) بصلاحية شاشتها.
            dto.CanPendingDeliveries = await HasViewAsync(PendingDeliveryCode);
            if (dto.CanPendingDeliveries)
            {
                var pendingDeliveries = await QueryPendingDeliveriesAsync();
                dto.Alerts.PendingDeliveryLines = pendingDeliveries.Count;
                dto.Alerts.PendingDeliveryReadyLines =
                    pendingDeliveries.Count(l => l.ReadinessKind == "ok");
            }

            // ---------- أحدث المستندات ----------
            var latestParts = new List<string>();
            if (dto.CanSales)
                latestParts.Add(@"
                    SELECT N'فاتورة مبيعات' AS DocType, si.InvoiceNumber AS Number,
                           c.CustomerNameAr AS Party, CAST(si.InvoiceDate AS DATETIME2) AS DocDate,
                           ISNULL(si.CreatedDate, CAST(si.InvoiceDate AS DATETIME2)) AS CreatedDate,
                           CAST(ISNULL(si.TotalAmount,0) * CASE WHEN ISNULL(si.ExchangeRate,0)>0 THEN si.ExchangeRate ELSE 1 END AS DECIMAL(18,2)) AS Amount,
                           CASE si.InvoiceStatus WHEN 2 THEN N'بانتظار الاعتماد' WHEN 3 THEN N'معتمدة'
                                WHEN 4 THEN N'مدفوعة بالكامل' WHEN 5 THEN N'متأخرة' ELSE N'غير محدد' END AS Status,
                           CASE si.InvoiceStatus WHEN 2 THEN N'wait' WHEN 5 THEN N'bad' ELSE N'ok' END AS StatusKind
                    FROM dbo.SalesInvoices si
                    INNER JOIN dbo.Customers c ON c.CustomerID=si.CustomerID
                    WHERE si.InvoiceStatus IN (2,3,4,5)");
            if (dto.CanPurchases)
                latestParts.Add(@"
                    SELECT N'فاتورة مشتريات', pi.InvoiceNumber, s.SupplierNameAr,
                           CAST(pi.InvoiceDate AS DATETIME2),
                           ISNULL(pi.CreatedDate, CAST(pi.InvoiceDate AS DATETIME2)),
                           CAST(ISNULL(pi.TotalAmount,0) * CASE WHEN ISNULL(pi.ExchangeRate,0)>0 THEN pi.ExchangeRate ELSE 1 END AS DECIMAL(18,2)),
                           CASE pi.InvoiceStatus WHEN 2 THEN N'بانتظار الاعتماد' WHEN 3 THEN N'معتمدة'
                                WHEN 4 THEN N'مدفوعة جزئيًا' WHEN 5 THEN N'مدفوعة بالكامل'
                                WHEN 6 THEN N'متأخرة' ELSE N'غير محدد' END,
                           CASE pi.InvoiceStatus WHEN 2 THEN N'wait' WHEN 6 THEN N'bad' ELSE N'ok' END
                    FROM dbo.PurchaseInvoices pi
                    INNER JOIN dbo.Suppliers s ON s.SupplierID=pi.SupplierID
                    WHERE pi.InvoiceStatus IN (2,3,4,5,6)");
            if (dto.CanCash)
            {
                latestParts.Add(@"
                    SELECT N'سند قبض', rv.ReceiptNumber, rv.ReceivedFrom,
                           CAST(rv.ReceiptDate AS DATETIME2),
                           ISNULL(rv.CreatedDate, CAST(rv.ReceiptDate AS DATETIME2)),
                           CAST(ISNULL(NULLIF(rv.AmountLocal,0), rv.Amount * ISNULL(NULLIF(rv.ExchangeRate,0),1)) AS DECIMAL(18,2)),
                           CASE rv.ReceiptStatus WHEN 1 THEN N'بانتظار الاعتماد' ELSE N'معتمد' END,
                           CASE rv.ReceiptStatus WHEN 1 THEN N'wait' ELSE N'ok' END
                    FROM dbo.ReceiptVouchers rv WHERE rv.ReceiptStatus IN (1,2)");
                latestParts.Add(@"
                    SELECT N'سند صرف', pv.PaymentNumber, pv.PaidTo,
                           CAST(pv.PaymentDate AS DATETIME2),
                           ISNULL(pv.CreatedDate, CAST(pv.PaymentDate AS DATETIME2)),
                           CAST(ISNULL(NULLIF(pv.AmountLocal,0), pv.Amount * ISNULL(NULLIF(pv.ExchangeRate,0),1)) AS DECIMAL(18,2)),
                           CASE pv.PaymentStatus WHEN 1 THEN N'بانتظار الاعتماد' ELSE N'معتمد' END,
                           CASE pv.PaymentStatus WHEN 1 THEN N'wait' ELSE N'ok' END
                    FROM dbo.PaymentVouchers pv WHERE pv.PaymentStatus IN (1,2)");
            }
            if (canProdOrders)
                latestParts.Add(@"
                    SELECT N'أمر إنتاج', po.OrderNumber, i.ItemNameAr,
                           CAST(po.OrderDate AS DATETIME2),
                           ISNULL(po.CreatedDate, CAST(po.OrderDate AS DATETIME2)),
                           CAST(NULL AS DECIMAL(18,2)),
                           CASE po.OrderStatus WHEN 2 THEN N'معتمد' WHEN 3 THEN N'جاري التجهيز'
                                WHEN 4 THEN N'قيد التصنيع' WHEN 5 THEN N'فحص الجودة'
                                WHEN 6 THEN N'مكتمل' ELSE N'غير محدد' END,
                           CASE po.OrderStatus WHEN 2 THEN N'ok' WHEN 6 THEN N'ok' ELSE N'info' END
                    FROM dbo.ProductionOrders po
                    INNER JOIN dbo.Items i ON i.ItemID=po.ProductItemID
                    WHERE po.OrderStatus IN (2,3,4,5,6)");
            if (canPrOpen)
                latestParts.Add(@"
                    SELECT N'طلب شراء', pr.RequestNumber,
                           ISNULL(d.DepartmentNameAr, N'بدون قسم'),
                           CAST(pr.RequestDate AS DATETIME2),
                           ISNULL(pr.CreatedDate, CAST(pr.RequestDate AS DATETIME2)),
                           CAST(NULL AS DECIMAL(18,2)),
                           CASE pr.RequestStatus WHEN 2 THEN N'بانتظار الاعتماد' WHEN 3 THEN N'معتمد'
                                WHEN 5 THEN N'تم التنفيذ' ELSE N'غير محدد' END,
                           CASE pr.RequestStatus WHEN 2 THEN N'wait' ELSE N'ok' END
                    FROM dbo.PurchaseRequests pr
                    LEFT JOIN dbo.Departments d ON d.DepartmentID=pr.DepartmentID
                    WHERE pr.RequestStatus IN (2,3,5)");
            if (canMatIssue)
                latestParts.Add(@"
                    SELECT N'إذن صرف خامات', n.IssueNumber, w.WarehouseNameAr,
                           CAST(n.IssueDate AS DATETIME2),
                           ISNULL(n.CreatedDate, CAST(n.IssueDate AS DATETIME2)),
                           CAST(ISNULL((SELECT SUM(ISNULL(d.IssuedQty,0)*ISNULL(d.UnitCost,0))
                                        FROM dbo.MaterialIssueDetails d WHERE d.IssueID=n.IssueID),0) AS DECIMAL(18,2)),
                           N'معتمد', N'ok'
                    FROM dbo.MaterialIssueNotes n
                    INNER JOIN dbo.Warehouses w ON w.WarehouseID=n.WarehouseID
                    WHERE n.IssueStatus=2");
            dto.CanLatestDocuments = latestParts.Count > 0;
            if (dto.CanLatestDocuments)
            {
                var latest = await QueryAsync<ExecLatestRow>(
                    "SELECT TOP 8 DocType, Number, Party, DocDate, Amount, Status, StatusKind FROM (\n"
                    + string.Join("\nUNION ALL\n", latestParts)
                    + "\n) d ORDER BY CreatedDate DESC, DocDate DESC", new { });
                dto.LatestDocuments = latest.Select(r => new ExecutiveLatestDocumentDto
                {
                    DocType = r.DocType,
                    Number = r.Number,
                    Party = r.Party,
                    DocDate = r.DocDate,
                    Amount = r.Amount,
                    Status = r.Status,
                    StatusKind = r.StatusKind
                }).ToList();
            }

            // ---------- بطاقات المؤشرات ----------
            // ذمم العملاء/الموردين = إجمالي أعمار الذمم نفسه (المتبقي على الفواتير المعتمدة)،
            // لا رصيد الطرف الحالي، حتى تتطابق البطاقة مع الدونات.
            static decimal? Change(decimal current, decimal previous) =>
                previous == 0 ? null : (current - previous) / Math.Abs(previous) * 100m;

            dto.Kpis = new List<ExecutiveKpiDto>
            {
                new()
                {
                    Key = "sales", Label = "صافي المبيعات", Value = k.NetSales,
                    PreviousValue = k.NetSalesPrev, Delta = Change(k.NetSales, k.NetSalesPrev),
                    Color = "#0A0F1E", Locked = !dto.CanSales, Spark = dto.MonthlySales
                },
                new()
                {
                    Key = "purchases", Label = "صافي المشتريات", Value = k.NetPurchases,
                    PreviousValue = k.NetPurchasesPrev,
                    Delta = Change(k.NetPurchases, k.NetPurchasesPrev), InvertDelta = true,
                    Color = "#D4AF37", Locked = !dto.CanPurchases, Spark = dto.MonthlyPurchases
                },
                new()
                {
                    Key = "cash", Label = "النقدية والبنوك", Value = k.CashAndBank,
                    Hint = "رصيد حالي", Color = "#0A0F1E",
                    Locked = !dto.CanCash, Spark = weeklyNet
                },
                new()
                {
                    Key = "receivables", Label = "ذمم العملاء", Value = dto.CustomerAging.Total,
                    Hint = dto.CustomerAging.Overdue > 0
                        ? $"متأخر {dto.CustomerAging.Overdue:#,##0} ج.م" : "لا متأخرات",
                    InvertDelta = true, Color = "#059669",
                    Locked = !dto.CanCustomerAging, Spark = dto.CustomerAging.Buckets
                },
                new()
                {
                    Key = "payables", Label = "ذمم الموردين", Value = dto.SupplierAging.Total,
                    Hint = dto.SupplierAging.Overdue > 0
                        ? $"متأخر {dto.SupplierAging.Overdue:#,##0} ج.م" : "لا متأخرات",
                    InvertDelta = true, Color = "#dc2626",
                    Locked = !dto.CanSupplierAging, Spark = dto.SupplierAging.Buckets
                }
            };

            if (dto.CanSalesItem)
            {
                dto.Kpis.Add(new ExecutiveKpiDto
                {
                    Key = "margin", Label = "هامش الربح", Value = margin ?? 0m,
                    PreviousValue = marginPrev,
                    Delta = margin.HasValue && marginPrev.HasValue ? margin - marginPrev : null,
                    DeltaIsPoints = true, Unit = "%",
                    Hint = margin.HasValue ? "" : "لا مبيعات في الفترة",
                    Color = "#D4AF37", Spark = monthlyMargin
                });
            }
            else
            {
                dto.Kpis.Add(new ExecutiveKpiDto
                {
                    Key = "production", Label = "إنتاج الفترة", Value = k.ProductionQty,
                    PreviousValue = k.ProductionQtyPrev,
                    Delta = Change(k.ProductionQty, k.ProductionQtyPrev),
                    Unit = "", Color = "#D4AF37",
                    Locked = !dto.CanProduction, Spark = monthlyProduction
                });
            }

            return dto;
        }

        /// <summary>أعمار ذمم بالمتبقي الموجب على الفواتير المعتمدة، كأداة المساعد.</summary>
        private async Task<ExecutiveAgingDto> ExecAgingAsync(
            string table, string statusFilter, object parameters)
        {
            // table/statusFilter قيم داخلية ثابتة لا تأتي من المستخدم.
            var rows = await QueryAsync<ExecAgingRow>($@"
                SELECT
                    ISNULL(SUM(CASE WHEN DATEDIFF(DAY, ISNULL(DueDate,InvoiceDate), @Today) <= 0
                                    THEN TotalAmount-PaidAmount ELSE 0 END),0) AS NotDue,
                    ISNULL(SUM(CASE WHEN DATEDIFF(DAY, ISNULL(DueDate,InvoiceDate), @Today) BETWEEN 1 AND 30
                                    THEN TotalAmount-PaidAmount ELSE 0 END),0) AS Days1To30,
                    ISNULL(SUM(CASE WHEN DATEDIFF(DAY, ISNULL(DueDate,InvoiceDate), @Today) BETWEEN 31 AND 60
                                    THEN TotalAmount-PaidAmount ELSE 0 END),0) AS Days31To60,
                    ISNULL(SUM(CASE WHEN DATEDIFF(DAY, ISNULL(DueDate,InvoiceDate), @Today) BETWEEN 61 AND 90
                                    THEN TotalAmount-PaidAmount ELSE 0 END),0) AS Days61To90,
                    ISNULL(SUM(CASE WHEN DATEDIFF(DAY, ISNULL(DueDate,InvoiceDate), @Today) > 90
                                    THEN TotalAmount-PaidAmount ELSE 0 END),0) AS Over90,
                    COUNT(*) AS InvoiceCount
                FROM {table}
                WHERE {statusFilter} AND TotalAmount>PaidAmount", parameters);
            var row = rows.FirstOrDefault() ?? new ExecAgingRow();
            return new ExecutiveAgingDto
            {
                Buckets = new List<decimal>
                {
                    row.NotDue, row.Days1To30, row.Days31To60, row.Days61To90, row.Over90
                },
                InvoiceCount = row.InvoiceCount
            };
        }

        /// <summary>هامش الفترة بمنهج تقرير مبيعات الصنف: تكلفة المرتجع بمتوسط تكلفة المباع لكل صنف.</summary>
        private static decimal? ExecMarginPercent(IEnumerable<ExecMarginRow> rows)
        {
            decimal netValue = 0, netCost = 0;
            foreach (var row in rows)
            {
                netValue += row.SoldValue - row.RetValue;
                var returnedCost = row.SoldQty > 0
                    ? row.RetQty * row.SoldCost / row.SoldQty
                    : 0m;
                netCost += row.SoldCost - returnedCost;
            }
            return netValue == 0 ? null : (netValue - netCost) / netValue * 100m;
        }

        private static decimal ExecParseDecimal(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return 0m;
            var text = value.Trim().Replace(",", "");
            return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
                   && parsed > 0
                ? parsed
                : 0m;
        }
    }
}
