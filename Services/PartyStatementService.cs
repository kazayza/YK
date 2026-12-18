using System.Net;
using Dapper;
using YKCoatings.Models;

namespace YKCoatings.Services
{
    /// <summary>
    /// كشف حساب تفصيلي للعميل والمورد.
    /// الحركات والحالات مطابقة تمامًا لمنطق تحديث الرصيد الحالي في النظام:
    /// العميل: الرصيد الافتتاحي + فواتير المبيعات المعتمدة (3،4،5)
    ///        - مرتجعات المبيعات المعتمدة (3)
    ///        - سندات القبض المعتمدة المسواة على فواتير (EntityType=1 مع توزيعات).
    /// المورد: فواتير المشتريات غير الملغية (الحالة لا تساوي 7)
    ///        - مرتجعات المشتريات غير المرفوضة (الحالة لا تساوي 4)
    ///        - سندات الصرف المعتمدة المسواة على فواتير (EntityType=1 مع توزيعات)
    ///        كما يحسبه sp_UpdateSupplierBalanceAfterInvoice،
    ///        وهو لا يُدخل الرصيد الافتتاحي المسجل في الرصيد الحالي.
    /// تنبيه: معنى EntityType معكوس بين سندي القبض والصرف؛
    /// في القبض 1=عميل، وفي الصرف 1=مورد.
    /// </summary>
    public class PartyStatementService : BaseDbService
    {
        private readonly ModuleAuthorizationService _authorization;

        public PartyStatementService(IConfiguration configuration, ModuleAuthorizationService authorization)
            : base(configuration)
        {
            _authorization = authorization;
        }

        public async Task<PartyStatementDto?> GetCustomerStatementAsync(
            int customerId, DateTime? fromDate = null, DateTime? toDate = null)
        {
            await _authorization.RequireCurrentUserPermissionAsync(
                "SCR_CUSTOMERS", p => p.CanView, "ليس لديك صلاحية عرض كشف حساب العميل.");

            using var connection = CreateConnection();
            var party = await connection.QueryFirstOrDefaultAsync<PartyRow>(
                @"SELECT CustomerNameAr AS PartyName, CustomerCode AS PartyCode,
                         ISNULL(OpeningBalance, 0) AS RecordedOpeningBalance,
                         ISNULL(CurrentBalance, 0) AS SystemCurrentBalance
                  FROM dbo.Customers WHERE CustomerID = @ID",
                new { ID = customerId });
            if (party == null) return null;

            var movements = (await connection.QueryAsync<MovementRow>(
                @"SELECT InvoiceDate AS TransDate, N'فاتورة مبيعات' AS TransType,
                         InvoiceNumber AS DocNumber, InvoiceStatus AS StatusCode,
                         ISNULL(TotalAmount, 0) AS DebitAmount, 0 AS CreditAmount,
                         N'SINV' AS DocType, InvoiceID AS DocID, 1 AS SortOrder
                  FROM dbo.SalesInvoices
                  WHERE CustomerID = @ID AND InvoiceStatus IN (3, 4, 5)
                  UNION ALL
                  SELECT ReturnDate, N'مرتجع مبيعات', ReturnNumber, ReturnStatus,
                         0, ISNULL(TotalAmount, 0), N'SRET', ReturnID, 2
                  FROM dbo.SalesReturns
                  WHERE CustomerID = @ID AND ReturnStatus = 3
                  UNION ALL
                  SELECT rv.ReceiptDate, N'سند قبض', rv.ReceiptNumber, rv.ReceiptStatus,
                         0, ISNULL(rv.AmountLocal, rv.Amount), N'RECV', rv.ReceiptID, 3
                  FROM dbo.ReceiptVouchers rv
                  WHERE rv.EntityType = 1 AND rv.EntityID = @ID AND rv.ReceiptStatus = 2
                    AND EXISTS (SELECT 1 FROM dbo.ReceiptAllocations ra WHERE ra.ReceiptID = rv.ReceiptID)",
                new { ID = customerId })).ToList();

            return BuildStatement(party, movements, party.RecordedOpeningBalance,
                fromDate, toDate, CustomerStatusName);
        }

        public async Task<PartyStatementDto?> GetSupplierStatementAsync(
            int supplierId, DateTime? fromDate = null, DateTime? toDate = null)
        {
            await _authorization.RequireCurrentUserPermissionAsync(
                "SCR_SUPPLIERS", p => p.CanView, "ليس لديك صلاحية عرض كشف حساب المورد.");

            using var connection = CreateConnection();
            var party = await connection.QueryFirstOrDefaultAsync<PartyRow>(
                @"SELECT SupplierNameAr AS PartyName, SupplierCode AS PartyCode,
                         ISNULL(OpeningBalance, 0) AS RecordedOpeningBalance,
                         ISNULL(CurrentBalance, 0) AS SystemCurrentBalance
                  FROM dbo.Suppliers WHERE SupplierID = @ID",
                new { ID = supplierId });
            if (party == null) return null;

            var movements = (await connection.QueryAsync<MovementRow>(
                @"SELECT InvoiceDate AS TransDate, N'فاتورة مشتريات' AS TransType,
                         InvoiceNumber AS DocNumber, InvoiceStatus AS StatusCode,
                         ISNULL(TotalAmount, 0) AS DebitAmount, 0 AS CreditAmount,
                         N'PINV' AS DocType, InvoiceID AS DocID, 1 AS SortOrder
                  FROM dbo.PurchaseInvoices
                  WHERE SupplierID = @ID AND InvoiceStatus <> 7
                  UNION ALL
                  SELECT ReturnDate, N'مرتجع مشتريات', ReturnNumber, ReturnStatus,
                         0, ISNULL(TotalAmount, 0), N'PRET', ReturnID, 2
                  FROM dbo.PurchaseReturns
                  WHERE SupplierID = @ID AND ReturnStatus <> 4
                  UNION ALL
                  SELECT pv.PaymentDate, N'سند صرف', pv.PaymentNumber, pv.PaymentStatus,
                         0, ISNULL(pv.AmountLocal, pv.Amount), N'PAYV', pv.PaymentID, 3
                  FROM dbo.PaymentVouchers pv
                  WHERE pv.EntityType = 1 AND pv.EntityID = @ID AND pv.PaymentStatus = 2
                    AND EXISTS (SELECT 1 FROM dbo.PaymentAllocations pa WHERE pa.PaymentID = pv.PaymentID)",
                new { ID = supplierId })).ToList();

            // رصيد المورد الحالي في النظام لا يشمل الرصيد الافتتاحي المسجل
            // (sp_UpdateSupplierBalanceAfterInvoice)، فيبدأ الكشف من صفر ليطابقه.
            return BuildStatement(party, movements, 0m, fromDate, toDate, SupplierStatusName);
        }

        private static PartyStatementDto BuildStatement(
            PartyRow party, List<MovementRow> movements, decimal baseOpening,
            DateTime? fromDate, DateTime? toDate, Func<string, int, string?> statusName)
        {
            var ordered = movements
                .OrderBy(m => m.TransDate.Date)
                .ThenBy(m => m.SortOrder)
                .ThenBy(m => m.DocID)
                .ToList();

            var from = fromDate?.Date;
            var to = toDate?.Date;

            var opening = baseOpening + ordered
                .Where(m => from.HasValue && m.TransDate.Date < from.Value)
                .Sum(m => m.DebitAmount - m.CreditAmount);

            var lines = new List<PartyStatementLineDto>();
            var balance = opening;
            foreach (var m in ordered)
            {
                var date = m.TransDate.Date;
                if (from.HasValue && date < from.Value) continue;
                if (to.HasValue && date > to.Value) continue;
                balance += m.DebitAmount - m.CreditAmount;
                lines.Add(new PartyStatementLineDto
                {
                    TransDate = date,
                    TransType = m.TransType,
                    DocNumber = m.DocNumber,
                    StatusName = statusName(m.DocType, m.StatusCode),
                    DebitAmount = m.DebitAmount,
                    CreditAmount = m.CreditAmount,
                    Balance = balance,
                    DocType = m.DocType,
                    DocID = m.DocID
                });
            }

            return new PartyStatementDto
            {
                PartyName = party.PartyName,
                PartyCode = party.PartyCode,
                RecordedOpeningBalance = party.RecordedOpeningBalance,
                SystemCurrentBalance = party.SystemCurrentBalance,
                OpeningBalance = opening,
                Lines = lines,
                TotalDebit = lines.Sum(l => l.DebitAmount),
                TotalCredit = lines.Sum(l => l.CreditAmount),
                ClosingBalance = balance,
                FromDate = from,
                ToDate = to
            };
        }

        private static string? CustomerStatusName(string docType, int status) => docType switch
        {
            "SINV" => status switch { 3 => "معتمدة", 4 => "مدفوعة بالكامل", 5 => "متأخرة", _ => null },
            "SRET" => "معتمد",
            "RECV" => "معتمد",
            _ => null
        };

        private static string? SupplierStatusName(string docType, int status) => docType switch
        {
            "PINV" => status switch
            {
                1 => "مسودة", 2 => "مقدمة للاعتماد", 3 => "معتمدة",
                4 => "مدفوعة جزئياً", 5 => "مدفوعة بالكامل", 6 => "متأخرة", _ => null
            },
            "PRET" => status switch
            {
                1 => "مسودة", 2 => "مقدم للاعتماد", 3 => "معتمد", 5 => "ملغي", _ => null
            },
            "PAYV" => "معتمد",
            _ => null
        };

        public async Task<string> GenerateCustomerStatementHtmlAsync(
            int customerId, DateTime? fromDate = null, DateTime? toDate = null)
        {
            await _authorization.RequireCurrentUserPermissionAsync(
                "SCR_CUSTOMERS", p => p.CanPrint, "ليس لديك صلاحية طباعة كشف حساب العميل.");
            var statement = await GetCustomerStatementAsync(customerId, fromDate, toDate);
            return statement == null
                ? "<h3>العميل غير موجود</h3>"
                : BuildStatementHtml("كشف حساب عميل", statement, "مدين (عليه)", "دائن (له)", null);
        }

        public async Task<string> GenerateSupplierStatementHtmlAsync(
            int supplierId, DateTime? fromDate = null, DateTime? toDate = null)
        {
            await _authorization.RequireCurrentUserPermissionAsync(
                "SCR_SUPPLIERS", p => p.CanPrint, "ليس لديك صلاحية طباعة كشف حساب المورد.");
            var statement = await GetSupplierStatementAsync(supplierId, fromDate, toDate);
            var note = statement != null && statement.RecordedOpeningBalance != 0
                ? $"الرصيد الافتتاحي المسجل في بيانات المورد {statement.RecordedOpeningBalance:#,##0.00} ج.م لا يدخل في رصيد النظام الحالي، لذا لا يشمله هذا الكشف."
                : null;
            return statement == null
                ? "<h3>المورد غير موجود</h3>"
                : BuildStatementHtml("كشف حساب مورد", statement, "مدين (له)", "دائن (منه)", note);
        }

        private static string BuildStatementHtml(
            string title, PartyStatementDto st, string debitLabel, string creditLabel, string? note)
        {
            string E(string? value) => WebUtility.HtmlEncode(value ?? "—");
            string M(decimal value) => value.ToString("#,##0.00");

            var rows = new System.Text.StringBuilder();
            rows.Append($"<tr class='opening'><td></td><td>{(st.FromDate.HasValue ? st.FromDate.Value.ToString("dd/MM/yyyy") : "—")}</td><td colspan='3'>رصيد أول المدة</td><td></td><td></td><td>{M(st.OpeningBalance)}</td></tr>");
            var n = 0;
            foreach (var line in st.Lines)
            {
                n++;
                rows.Append(
                    $"<tr><td>{n}</td><td>{line.TransDate:dd/MM/yyyy}</td><td>{E(line.TransType)}</td>" +
                    $"<td>{E(line.DocNumber)}</td><td>{E(line.StatusName)}</td>" +
                    $"<td>{(line.DebitAmount > 0 ? M(line.DebitAmount) : "—")}</td>" +
                    $"<td>{(line.CreditAmount > 0 ? M(line.CreditAmount) : "—")}</td>" +
                    $"<td>{M(line.Balance)}</td></tr>");
            }

            var period = st.FromDate.HasValue || st.ToDate.HasValue
                ? $"الفترة: {(st.FromDate.HasValue ? st.FromDate.Value.ToString("dd/MM/yyyy") : "البداية")} — {(st.ToDate.HasValue ? st.ToDate.Value.ToString("dd/MM/yyyy") : "اليوم")}"
                : "كل الحركات";

            return $@"<!DOCTYPE html><html dir='rtl' lang='ar'><head><meta charset='utf-8'><title>{title} — {E(st.PartyCode)}</title>
<style>*{{margin:0;padding:0;box-sizing:border-box}}body{{font-family:'Cairo',sans-serif;padding:30px;color:#0f172a;font-size:12px}}
.header{{text-align:center;border-bottom:3px solid #1e293b;padding-bottom:18px;margin-bottom:20px}}.company{{font-size:18px;font-weight:800}}.doc-title{{font-size:14px;color:#475569;margin-top:4px}}
.info-grid{{display:grid;grid-template-columns:repeat(4,1fr);gap:10px;margin-bottom:18px}}.info-item{{background:#f8fafc;padding:10px;border-radius:8px;border:1px solid #e2e8f0}}.info-label{{font-size:9px;color:#64748b;font-weight:600}}.info-value{{font-size:12px;font-weight:700;margin-top:2px}}
table{{width:100%;border-collapse:collapse;margin-bottom:12px}}th{{background:#1e293b;color:white;padding:8px;font-size:10px;text-align:right}}td{{padding:7px 8px;border-bottom:1px solid #e2e8f0;font-size:10px}}tr:nth-child(even){{background:#f8fafc}}
tr.opening td{{background:#fef9e7;font-weight:700}}tfoot td{{font-weight:800;border-top:2px solid #1e293b;background:#f1f5f9}}
.note{{background:#fffbeb;border:1px solid #fde68a;border-radius:8px;padding:10px;margin-bottom:12px;font-size:11px}}
.footer{{text-align:center;margin-top:24px;padding-top:10px;border-top:1px solid #e2e8f0;font-size:9px;color:#94a3b8}}</style></head><body>
<div class='header'><div class='company'>مصنع واي كي كوتينج</div><div class='doc-title'>{title}</div></div>
<div class='info-grid'>
<div class='info-item'><div class='info-label'>الكود</div><div class='info-value'>{E(st.PartyCode)}</div></div>
<div class='info-item'><div class='info-label'>الاسم</div><div class='info-value'>{E(st.PartyName)}</div></div>
<div class='info-item'><div class='info-label'>الفترة</div><div class='info-value'>{period}</div></div>
<div class='info-item'><div class='info-label'>الرصيد الحالي في النظام</div><div class='info-value'>{M(st.SystemCurrentBalance)} ج.م</div></div>
</div>
{(note != null ? $"<div class='note'>{E(note)}</div>" : "")}
<table><thead><tr><th>#</th><th>التاريخ</th><th>النوع</th><th>المستند</th><th>الحالة</th><th>{debitLabel}</th><th>{creditLabel}</th><th>الرصيد</th></tr></thead>
<tbody>{rows}</tbody>
<tfoot><tr><td colspan='5'>الإجمالي</td><td>{M(st.TotalDebit)}</td><td>{M(st.TotalCredit)}</td><td>{M(st.ClosingBalance)} ج.م</td></tr></tfoot></table>
<div class='footer'>طُبع بتاريخ {DateTime.Now:dd/MM/yyyy HH:mm}</div>
</body></html>";
        }

        private class PartyRow
        {
            public string PartyName { get; set; } = "";
            public string? PartyCode { get; set; }
            public decimal RecordedOpeningBalance { get; set; }
            public decimal SystemCurrentBalance { get; set; }
        }

        private class MovementRow
        {
            public DateTime TransDate { get; set; }
            public string TransType { get; set; } = "";
            public string? DocNumber { get; set; }
            public int StatusCode { get; set; }
            public decimal DebitAmount { get; set; }
            public decimal CreditAmount { get; set; }
            public string DocType { get; set; } = "";
            public int DocID { get; set; }
            public int SortOrder { get; set; }
        }
    }
}
