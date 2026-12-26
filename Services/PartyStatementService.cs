using System.Net;
using Dapper;
using YKCoatings.Models;

namespace YKCoatings.Services
{
    /// <summary>
    /// كشف حساب تفصيلي للعميل والمورد بالمستندات المعتمدة فقط.
    /// العميل: الرصيد الافتتاحي + فواتير المبيعات المعتمدة (3،4،5)
    ///        - مرتجعات المبيعات المعتمدة (3)
    ///        - سندات القبض المعتمدة المخصصة على فواتير (EntityType=1)
    ///          بمجموع مبالغ التخصيص في ReceiptAllocations لا بإجمالي السند.
    /// المورد: فواتير المشتريات المعتمدة وما بعدها (3 معتمدة، 4 مدفوعة جزئيًا،
    ///        5 مدفوعة بالكامل، 6 متأخرة)
    ///        - مرتجعات المشتريات المعتمدة فقط (3)
    ///        - سندات الصرف المعتمدة المخصصة على فواتير (EntityType=1)
    ///          بمجموع مبالغ التخصيص في PaymentAllocations لا بإجمالي السند؛
    ///        فمبلغ التخصيص هو ما يزيد المدفوع على الفاتورة ومنه يُحسب رصيد المورد.
    /// لا يغيّر هذا الكشف نموذج الرصيد ولا إجراءاته: رصيد المورد الحالي ما زال
    /// يحسبه sp_UpdateSupplierBalanceAfterInvoice من الفواتير غير الملغية
    /// والمرتجعات غير المرفوضة، فيشمل مسودات ومقدمة للاعتماد لا تظهر هنا،
    /// ولا يُدخل الرصيد الافتتاحي المسجل. لذلك يُعرض فرق التسوية صراحة:
    /// الرصيد الحالي في النظام ناقص رصيد الكشف عن كل الحركات المعتمدة.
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

        public Task<PartyStatementDto?> GetCustomerStatementAsync(
            int customerId, DateTime? fromDate = null, DateTime? toDate = null)
            => GetCustomerStatementCoreAsync(customerId, fromDate, toDate, "SCR_CUSTOMERS");

        // نسخة شاشة التقارير: نفس الحساب تمامًا بصلاحية التقرير المستقلة.
        public Task<PartyStatementDto?> GetCustomerStatementForReportAsync(
            int customerId, DateTime? fromDate = null, DateTime? toDate = null)
            => GetCustomerStatementCoreAsync(customerId, fromDate, toDate, "SCR_RPT_CUST_STATEMENT");

        private async Task<PartyStatementDto?> GetCustomerStatementCoreAsync(
            int customerId, DateTime? fromDate, DateTime? toDate, string permissionCode)
        {
            ValidatePeriod(fromDate, toDate);
            await _authorization.RequireCurrentUserPermissionAsync(
                permissionCode, p => p.CanView, "ليس لديك صلاحية عرض كشف حساب العميل.");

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
                         0, alloc.AllocatedTotal, N'RECV', rv.ReceiptID, 3
                  FROM dbo.ReceiptVouchers rv
                  CROSS APPLY (SELECT SUM(ra.AllocatedAmount) AS AllocatedTotal
                               FROM dbo.ReceiptAllocations ra
                               WHERE ra.ReceiptID = rv.ReceiptID) alloc
                  WHERE rv.EntityType = 1 AND rv.EntityID = @ID AND rv.ReceiptStatus = 2
                    AND alloc.AllocatedTotal IS NOT NULL",
                new { ID = customerId })).ToList();

            return BuildStatement(party, movements, party.RecordedOpeningBalance,
                fromDate, toDate, CustomerStatusName, CustomerNotes());
        }

        public Task<PartyStatementDto?> GetSupplierStatementAsync(
            int supplierId, DateTime? fromDate = null, DateTime? toDate = null)
            => GetSupplierStatementCoreAsync(supplierId, fromDate, toDate, "SCR_SUPPLIERS");

        public Task<PartyStatementDto?> GetSupplierStatementForReportAsync(
            int supplierId, DateTime? fromDate = null, DateTime? toDate = null)
            => GetSupplierStatementCoreAsync(supplierId, fromDate, toDate, "SCR_RPT_SUP_STATEMENT");

        private async Task<PartyStatementDto?> GetSupplierStatementCoreAsync(
            int supplierId, DateTime? fromDate, DateTime? toDate, string permissionCode)
        {
            ValidatePeriod(fromDate, toDate);
            await _authorization.RequireCurrentUserPermissionAsync(
                permissionCode, p => p.CanView, "ليس لديك صلاحية عرض كشف حساب المورد.");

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
                  WHERE SupplierID = @ID AND InvoiceStatus IN (3, 4, 5, 6)
                  UNION ALL
                  SELECT ReturnDate, N'مرتجع مشتريات', ReturnNumber, ReturnStatus,
                         0, ISNULL(TotalAmount, 0), N'PRET', ReturnID, 2
                  FROM dbo.PurchaseReturns
                  WHERE SupplierID = @ID AND ReturnStatus = 3
                  UNION ALL
                  SELECT pv.PaymentDate, N'سند صرف', pv.PaymentNumber, pv.PaymentStatus,
                         0, alloc.AllocatedTotal, N'PAYV', pv.PaymentID, 3
                  FROM dbo.PaymentVouchers pv
                  CROSS APPLY (SELECT SUM(pa.AllocatedAmount) AS AllocatedTotal
                               FROM dbo.PaymentAllocations pa
                               WHERE pa.PaymentID = pv.PaymentID) alloc
                  WHERE pv.EntityType = 1 AND pv.EntityID = @ID AND pv.PaymentStatus = 2
                    AND alloc.AllocatedTotal IS NOT NULL",
                new { ID = supplierId })).ToList();

            // رصيد المورد الحالي في النظام لا يشمل الرصيد الافتتاحي المسجل
            // (sp_UpdateSupplierBalanceAfterInvoice)، فيبدأ الكشف من صفر.
            // وما يحتسبه ذلك الرصيد من مستندات غير معتمدة لا يظهر في الحركات،
            // بل يظهر أثره في فرق التسوية المعروض مع الكشف.
            return BuildStatement(party, movements, 0m, fromDate, toDate,
                SupplierStatusName, SupplierNotes(party.RecordedOpeningBalance));
        }

        private static void ValidatePeriod(DateTime? fromDate, DateTime? toDate)
        {
            if (fromDate.HasValue && toDate.HasValue && fromDate.Value.Date > toDate.Value.Date)
                throw new ArgumentException("تاريخ البداية يجب ألا يكون بعد تاريخ النهاية.");
        }

        private static List<string> CustomerNotes() => new()
        {
            "يشمل هذا الكشف المستندات المعتمدة فقط: فواتير المبيعات ومرتجعاتها المعتمدة، وسندات القبض المعتمدة المخصصة على فواتير، ويظهر سند القبض بمبلغ تخصيصه على الفواتير لا بإجمالي مبلغه.",
            "لا يشمل هذا الكشف الدفعات المقدمة وسندات القبض المعتمدة غير المخصصة على فواتير أو الجزء غير المخصص من أي سند، ولا المبالغ المردودة إلى العميل بسندات صرف، ولا ارتجاع شيك بعد تخصيص سنده على فواتير؛ فهذه الحركات لا تظهر هنا ولا تعدّل رصيد الكشف، ويلزم مراجعتها من سنداتها وشيكاتها."
        };

        private static List<string> SupplierNotes(decimal recordedOpeningBalance)
        {
            var notes = new List<string>
            {
                "يشمل هذا الكشف المستندات المعتمدة فقط: فواتير المشتريات المعتمدة والمدفوعة جزئيًا أو بالكامل والمتأخرة، ومرتجعات المشتريات المعتمدة، وسندات الصرف المعتمدة المخصصة على فواتير، ويظهر سند الصرف بمبلغ تخصيصه على الفواتير لا بإجمالي مبلغه. ولا تظهر المسودات والمقدمة للاعتماد والمرفوضة والملغية.",
                "لا يشمل هذا الكشف الدفعات المقدمة وسندات الصرف المعتمدة غير المخصصة على فواتير أو الجزء غير المخصص من أي سند، ولا المبالغ المستردة من المورد بسندات قبض، ولا ارتجاع شيك صادر بعد تخصيص سنده على فواتير؛ فهذه الحركات لا تظهر هنا ولا تعدّل رصيد الكشف، ويلزم مراجعتها من سنداتها وشيكاتها."
            };
            if (recordedOpeningBalance != 0)
                notes.Add($"الرصيد الافتتاحي المسجل في بيانات المورد {recordedOpeningBalance:#,##0.00} ج.م لا يدخل في رصيد النظام الحالي، لذا لا يشمله هذا الكشف.");
            return notes;
        }

        private static PartyStatementDto BuildStatement(
            PartyRow party, List<MovementRow> movements, decimal baseOpening,
            DateTime? fromDate, DateTime? toDate, Func<string, int, string?> statusName,
            List<string> notes)
        {
            ValidatePeriod(fromDate, toDate);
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

            // رصيد كل الحركات المعتمدة دون فترة العرض، حتى لا يُقارن رصيد فترة
            // مصفاة بالرصيد الحالي في النظام فيظهر فرق وهمي سببه التصفية وحدها.
            var fullStatementBalance = baseOpening
                + ordered.Sum(m => m.DebitAmount - m.CreditAmount);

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
                ToDate = to,
                FullStatementBalance = fullStatementBalance,
                ReconciliationDifference = party.SystemCurrentBalance - fullStatementBalance,
                Notes = notes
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
                3 => "معتمدة", 4 => "مدفوعة جزئيًا",
                5 => "مدفوعة بالكامل", 6 => "متأخرة", _ => null
            },
            "PRET" => status == 3 ? "معتمد" : null,
            "PAYV" => "معتمد",
            _ => null
        };

        public async Task<string> GenerateCustomerStatementHtmlAsync(
            int customerId, DateTime? fromDate = null, DateTime? toDate = null)
        {
            ValidatePeriod(fromDate, toDate);
            await _authorization.RequireCurrentUserPermissionAsync(
                "SCR_CUSTOMERS", p => p.CanPrint, "ليس لديك صلاحية طباعة كشف حساب العميل.");
            var statement = await GetCustomerStatementAsync(customerId, fromDate, toDate);
            return statement == null
                ? "<h3>العميل غير موجود</h3>"
                : BuildStatementHtml("كشف حساب عميل", statement, "مدين (عليه)", "دائن (له)");
        }

        public async Task<string> GenerateSupplierStatementHtmlAsync(
            int supplierId, DateTime? fromDate = null, DateTime? toDate = null)
        {
            ValidatePeriod(fromDate, toDate);
            await _authorization.RequireCurrentUserPermissionAsync(
                "SCR_SUPPLIERS", p => p.CanPrint, "ليس لديك صلاحية طباعة كشف حساب المورد.");
            var statement = await GetSupplierStatementAsync(supplierId, fromDate, toDate);
            return statement == null
                ? "<h3>المورد غير موجود</h3>"
                : BuildStatementHtml("كشف حساب مورد", statement, "مدين (له)", "دائن (منه)");
        }

        private static string BuildStatementHtml(
            string title, PartyStatementDto st, string debitLabel, string creditLabel)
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
                ? $"{(st.FromDate.HasValue ? st.FromDate.Value.ToString("dd/MM/yyyy") : "من البداية")} — {(st.ToDate.HasValue ? st.ToDate.Value.ToString("dd/MM/yyyy") : "دون حد نهائي")}"
                : "كل الحركات";

            var notesHtml = string.Concat(st.Notes.Select(note =>
                $"<div class='note'>{E(note)}</div>"));
            var differenceClass = st.ReconciliationDifference != 0 ? " class='diff'" : "";
            var differenceNote = st.ReconciliationDifference != 0
                ? "<div class='note'>يوجد فرق تسوية بين رصيد الكشف عن كل الحركات المعتمدة والرصيد الحالي في النظام؛ يلزم مراجعته قبل الاعتماد على أيٍّ منهما. وقد ينشأ لدى المورد عن مستندات غير معتمدة يحتسبها رصيد النظام الحالي ولا تظهر في هذا الكشف.</div>"
                : "";

            return $@"<!DOCTYPE html><html dir='rtl' lang='ar'><head><meta charset='utf-8'><title>{title} — {E(st.PartyCode)}</title>
<style>*{{margin:0;padding:0;box-sizing:border-box}}body{{font-family:'Cairo',sans-serif;padding:30px;color:#0f172a;font-size:12px}}
.header{{text-align:center;border-bottom:3px solid #1e293b;padding-bottom:18px;margin-bottom:20px}}.company{{font-size:18px;font-weight:800}}.doc-title{{font-size:14px;color:#475569;margin-top:4px}}
.info-grid{{display:grid;grid-template-columns:repeat(4,1fr);gap:10px;margin-bottom:18px}}.info-item{{background:#f8fafc;padding:10px;border-radius:8px;border:1px solid #e2e8f0}}.info-label{{font-size:9px;color:#64748b;font-weight:600}}.info-value{{font-size:12px;font-weight:700;margin-top:2px}}
table{{width:100%;border-collapse:collapse;margin-bottom:12px}}th{{background:#1e293b;color:white;padding:8px;font-size:10px;text-align:right}}td{{padding:7px 8px;border-bottom:1px solid #e2e8f0;font-size:10px}}tr:nth-child(even){{background:#f8fafc}}
tr.opening td{{background:#fef9e7;font-weight:700}}tfoot td{{font-weight:800;border-top:2px solid #1e293b;background:#f1f5f9}}
.note{{background:#fffbeb;border:1px solid #fde68a;border-radius:8px;padding:10px;margin-bottom:8px;font-size:11px;line-height:1.7}}
.recon{{width:100%;border-collapse:collapse;margin-bottom:12px}}.recon td{{border:1px solid #e2e8f0;padding:8px;font-size:11px}}.recon .diff td{{background:#fef2f2;font-weight:800;color:#991b1b}}
.footer{{text-align:center;margin-top:24px;padding-top:10px;border-top:1px solid #e2e8f0;font-size:9px;color:#94a3b8}}</style></head><body>
<div class='header'><div class='company'>مصنع واي كي كوتينج</div><div class='doc-title'>{title}</div></div>
<div class='info-grid'>
<div class='info-item'><div class='info-label'>الكود</div><div class='info-value'>{E(st.PartyCode)}</div></div>
<div class='info-item'><div class='info-label'>الاسم</div><div class='info-value'>{E(st.PartyName)}</div></div>
<div class='info-item'><div class='info-label'>الفترة</div><div class='info-value'>{period}</div></div>
<div class='info-item'><div class='info-label'>الرصيد الحالي في النظام</div><div class='info-value'>{M(st.SystemCurrentBalance)} ج.م</div></div>
</div>
{notesHtml}
<table><thead><tr><th>#</th><th>التاريخ</th><th>النوع</th><th>المستند</th><th>الحالة</th><th>{debitLabel}</th><th>{creditLabel}</th><th>الرصيد</th></tr></thead>
<tbody>{rows}</tbody>
<tfoot><tr><td colspan='5'>الإجمالي ورصيد آخر الفترة المعروضة</td><td>{M(st.TotalDebit)}</td><td>{M(st.TotalCredit)}</td><td>{M(st.ClosingBalance)} ج.م</td></tr></tfoot></table>
<table class='recon'><tbody>
<tr><td>رصيد الكشف عن كل الحركات المعتمدة (دون التقيد بالفترة المعروضة)</td><td>{M(st.FullStatementBalance)} ج.م</td></tr>
<tr><td>الرصيد الحالي في النظام</td><td>{M(st.SystemCurrentBalance)} ج.م</td></tr>
<tr{differenceClass}><td>فرق التسوية (الرصيد الحالي في النظام - رصيد الكشف عن كل الحركات المعتمدة)</td><td>{M(st.ReconciliationDifference)} ج.م</td></tr>
</tbody></table>
{differenceNote}
<div class='footer'>طُبع بتاريخ {DateTime.Now:dd/MM/yyyy HH:mm}</div>
</body></html>";
        }


        // بحث الطرف لشاشات كشف الحساب بالتقارير: بالاسم أو الكود أو الهاتف.
        public async Task<List<PartyPickerItemDto>> SearchCustomersForStatementAsync(string? term)
        {
            await _authorization.RequireCurrentUserPermissionAsync(
                "SCR_RPT_CUST_STATEMENT", p => p.CanView, "ليس لديك صلاحية عرض كشف حساب العميل.");
            using var connection = CreateConnection();
            return (await connection.QueryAsync<PartyPickerItemDto>(
                @"SELECT TOP 50 CustomerID AS PartyID, CustomerCode AS PartyCode,
                         CustomerNameAr AS PartyName,
                         COALESCE(NULLIF(Mobile, ''), Phone1) AS Phone,
                         ISNULL(CurrentBalance, 0) AS CurrentBalance
                  FROM dbo.Customers
                  WHERE @Term = '' OR CustomerNameAr LIKE '%' + @Term + '%'
                     OR CustomerCode LIKE '%' + @Term + '%'
                     OR ISNULL(Mobile, '') LIKE '%' + @Term + '%'
                     OR ISNULL(Phone1, '') LIKE '%' + @Term + '%'
                  ORDER BY CustomerNameAr",
                new { Term = (term ?? "").Trim() })).ToList();
        }

        public async Task<List<PartyPickerItemDto>> SearchSuppliersForStatementAsync(string? term)
        {
            await _authorization.RequireCurrentUserPermissionAsync(
                "SCR_RPT_SUP_STATEMENT", p => p.CanView, "ليس لديك صلاحية عرض كشف حساب المورد.");
            using var connection = CreateConnection();
            return (await connection.QueryAsync<PartyPickerItemDto>(
                @"SELECT TOP 50 SupplierID AS PartyID, SupplierCode AS PartyCode,
                         SupplierNameAr AS PartyName,
                         COALESCE(NULLIF(Mobile, ''), Phone1) AS Phone,
                         ISNULL(CurrentBalance, 0) AS CurrentBalance
                  FROM dbo.Suppliers
                  WHERE @Term = '' OR SupplierNameAr LIKE '%' + @Term + '%'
                     OR SupplierCode LIKE '%' + @Term + '%'
                     OR ISNULL(Mobile, '') LIKE '%' + @Term + '%'
                     OR ISNULL(Phone1, '') LIKE '%' + @Term + '%'
                  ORDER BY SupplierNameAr",
                new { Term = (term ?? "").Trim() })).ToList();
        }

        public async Task<PartyPickerItemDto?> GetCustomerPickerAsync(int customerId)
        {
            await _authorization.RequireCurrentUserPermissionAsync(
                "SCR_RPT_CUST_STATEMENT", p => p.CanView, "ليس لديك صلاحية عرض كشف حساب العميل.");
            using var connection = CreateConnection();
            return await connection.QueryFirstOrDefaultAsync<PartyPickerItemDto>(
                @"SELECT CustomerID AS PartyID, CustomerCode AS PartyCode, CustomerNameAr AS PartyName,
                         COALESCE(NULLIF(Mobile, ''), Phone1) AS Phone,
                         ISNULL(CurrentBalance, 0) AS CurrentBalance
                  FROM dbo.Customers WHERE CustomerID = @ID", new { ID = customerId });
        }

        public async Task<PartyPickerItemDto?> GetSupplierPickerAsync(int supplierId)
        {
            await _authorization.RequireCurrentUserPermissionAsync(
                "SCR_RPT_SUP_STATEMENT", p => p.CanView, "ليس لديك صلاحية عرض كشف حساب المورد.");
            using var connection = CreateConnection();
            return await connection.QueryFirstOrDefaultAsync<PartyPickerItemDto>(
                @"SELECT SupplierID AS PartyID, SupplierCode AS PartyCode, SupplierNameAr AS PartyName,
                         COALESCE(NULLIF(Mobile, ''), Phone1) AS Phone,
                         ISNULL(CurrentBalance, 0) AS CurrentBalance
                  FROM dbo.Suppliers WHERE SupplierID = @ID", new { ID = supplierId });
        }

        // أعمار ذمم طرف واحد بنفس تعريف تقارير الأعمار: المتبقي الخام
        // (الإجمالي - المسدد) على الفواتير المعتمدة، والتأخر عن تاريخ
        // الاستحقاق أو تاريخ الفاتورة عند غيابه.
        public async Task<PartyAgingDto> GetCustomerAgingAsync(int customerId)
        {
            await _authorization.RequireCurrentUserPermissionAsync(
                "SCR_RPT_CUST_STATEMENT", p => p.CanView, "ليس لديك صلاحية عرض كشف حساب العميل.");
            using var connection = CreateConnection();
            return await connection.QueryFirstAsync<PartyAgingDto>(AgingSql(
                "dbo.SalesInvoices", "CustomerID", "3, 4, 5"), new { ID = customerId, Today = DateTime.Today });
        }

        public async Task<PartyAgingDto> GetSupplierAgingAsync(int supplierId)
        {
            await _authorization.RequireCurrentUserPermissionAsync(
                "SCR_RPT_SUP_STATEMENT", p => p.CanView, "ليس لديك صلاحية عرض كشف حساب المورد.");
            using var connection = CreateConnection();
            return await connection.QueryFirstAsync<PartyAgingDto>(AgingSql(
                "dbo.PurchaseInvoices", "SupplierID", "3, 4, 5, 6"), new { ID = supplierId, Today = DateTime.Today });
        }

        private static string AgingSql(string table, string partyColumn, string statuses) => $@"
            SELECT
                ISNULL(SUM(CASE WHEN x.OverdueDays <= 0 THEN x.Remaining ELSE 0 END), 0) AS NotDue,
                ISNULL(SUM(CASE WHEN x.OverdueDays BETWEEN 1 AND 30 THEN x.Remaining ELSE 0 END), 0) AS Days1To30,
                ISNULL(SUM(CASE WHEN x.OverdueDays BETWEEN 31 AND 60 THEN x.Remaining ELSE 0 END), 0) AS Days31To60,
                ISNULL(SUM(CASE WHEN x.OverdueDays BETWEEN 61 AND 90 THEN x.Remaining ELSE 0 END), 0) AS Days61To90,
                ISNULL(SUM(CASE WHEN x.OverdueDays > 90 THEN x.Remaining ELSE 0 END), 0) AS Over90
            FROM (
                SELECT ISNULL(TotalAmount, 0) - ISNULL(PaidAmount, 0) AS Remaining,
                       DATEDIFF(DAY, ISNULL(DueDate, InvoiceDate), @Today) AS OverdueDays
                FROM {table}
                WHERE {partyColumn} = @ID AND InvoiceStatus IN ({statuses})
                  AND ISNULL(TotalAmount, 0) - ISNULL(PaidAmount, 0) <> 0
            ) x";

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
