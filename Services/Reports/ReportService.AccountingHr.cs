using YKCoatings.Models;

namespace YKCoatings.Services
{
    /// <summary>
    /// المرحلة الرابعة: الحسابات والخزينة والموارد البشرية.
    /// معاني الحالات موثقة من الخدمات القائمة:
    /// سند قبض/صرف وتحويل خزينة ومصروف: 1 مسودة، 2 معتمد، 3 ملغي
    /// (TreasuryService:1010,1038,2934 وAccountingService:2232).
    /// شيك: نوع 1 وارد، 2 صادر؛ حالة 1 بالحافظة، 2 مقدم للبنك، 3 محصل، 4 مرتجع، 5 ملغي
    /// (TreasuryService:3939-3943).
    /// رواتب: 1 مسودة، 2 محسوب، 3 معتمد، 4 مدفوع، 5 ملغي (PayrollService:66-72).
    /// قرض: 1 مقدم، 2 معتمد، 3 جاري السداد، 4 مسدد، 5 مرفوض (LoanService:51-54)؛
    /// قسط: 1 غير مسدد، 2 مسدد (PayrollService:566-571).
    /// حضور: 1 حاضر، 2 غائب، 3 إجازة، 4 مأمورية، 5 تأخير، 6 إذن، 7 عطلة رسمية
    /// (AttendanceService:69-73).
    /// إجازة: 1 مقدم، 2 معتمد مدير، 3 معتمد HR، 4 مرفوض، 5 ملغي (LeaveRequestService:66-72).
    /// جزاء/مكافأة: نوع 1 جزاء، 2 مكافأة؛ حالة 1 مقدم، 2 معتمد، 3 ملغي (PenaltyService:48-52).
    /// </summary>
    public sealed partial class ReportService
    {
        // قوائم اختيار للفلاتر بصلاحية التقرير نفسه، لأن قوائم LookupService
        // مقيدة بصلاحيات شاشات أخرى قد لا يملكها مستخدم التقرير.
        public async Task<List<LookupDto>> GetReportDepartmentsAsync(string code, string title)
        {
            await RequireViewAsync(code, title);
            return await QueryAsync<LookupDto>(
                @"SELECT DepartmentID AS Id, DepartmentNameAr AS Name
                  FROM dbo.Departments WHERE IsActive = 1
                  ORDER BY SortOrder, DepartmentNameAr", new { });
        }

        public async Task<List<LookupDto>> GetReportCostCentersAsync()
        {
            await RequireViewAsync("SCR_RPT_EXPENSES", "المصروفات بمركز التكلفة");
            return await QueryAsync<LookupDto>(
                @"SELECT CostCenterID AS Id,
                         CostCenterCode + N' — ' + CostCenterNameAr AS Name
                  FROM dbo.CostCenters WHERE IsActive = 1
                  ORDER BY CostCenterCode", new { });
        }

        // ---------- أرصدة العملاء والموردين ----------

        private sealed class AcctHrBalanceRow
        {
            public string? Code { get; set; }
            public string? Name { get; set; }
            public decimal OpeningBalance { get; set; }
            public decimal CurrentBalance { get; set; }
            public decimal CreditLimit { get; set; }
            public int IsActive { get; set; }
        }

        public Task<ReportTable> GetCustomerBalancesAsync(ReportFilter filter) =>
            GetPartyBalancesAsync(filter, customer: true);

        public Task<ReportTable> GetSupplierBalancesAsync(ReportFilter filter) =>
            GetPartyBalancesAsync(filter, customer: false);

        private async Task<ReportTable> GetPartyBalancesAsync(ReportFilter filter, bool customer)
        {
            var title = customer ? "أرصدة العملاء" : "أرصدة الموردين";
            await RequireViewAsync(customer ? "SCR_RPT_CUST_BAL" : "SCR_RPT_SUP_BAL", title);
            var table = customer ? "Customers" : "Suppliers";
            var codeCol = customer ? "CustomerCode" : "SupplierCode";
            var nameCol = customer ? "CustomerNameAr" : "SupplierNameAr";
            var rows = await QueryAsync<AcctHrBalanceRow>(
                $@"SELECT {codeCol} AS Code, {nameCol} AS Name,
                          ISNULL(OpeningBalance,0) AS OpeningBalance,
                          ISNULL(CurrentBalance,0) AS CurrentBalance,
                          ISNULL(CreditLimit,0) AS CreditLimit,
                          CAST(ISNULL(IsActive,0) AS INT) AS IsActive
                   FROM dbo.{table}
                   WHERE ISNULL(CurrentBalance,0) <> 0
                      OR (ISNULL(CreditLimit,0) > 0 AND ISNULL(CurrentBalance,0) > CreditLimit)
                   ORDER BY ISNULL(CurrentBalance,0) DESC", new { });

            bool Over(AcctHrBalanceRow r) => r.CreditLimit > 0 && r.CurrentBalance > r.CreditLimit;
            var party = customer ? "العميل" : "المورد";
            var note = customer
                ? "الرصيد الحالي كما هو مسجل في النظام (CurrentBalance) ويشمل الرصيد الافتتاحي وحركات الفواتير والسندات المعتمدة. يعرض التقرير من له رصيد غير صفري أو تجاوز حد ائتمانه فقط. المتاح = حد الائتمان − الرصيد الحالي، ولا يظهر عند عدم تحديد حد."
                : "الرصيد الحالي كما هو مسجل في النظام (CurrentBalance). تنبيه: رصيد المورد كما يحسبه إجراء النظام قد يشمل مستندات غير معتمدة، فيجب مراجعة كشف حساب المورد قبل الاعتماد عليه في السداد. يعرض التقرير من له رصيد غير صفري أو تجاوز حد ائتمانه فقط. المتاح = حد الائتمان − الرصيد الحالي، ولا يظهر عند عدم تحديد حد.";

            return Table(title, filter, note,
                new List<ReportColumn>
                {
                    new("الكود"), new($"اسم {party}", width: 38),
                    new("رصيد افتتاحي", ReportColumnKind.Money),
                    new("الرصيد الحالي", ReportColumnKind.Money),
                    new("حد الائتمان", ReportColumnKind.Money),
                    new("المتاح", ReportColumnKind.Money),
                    new("تجاوز الحد"), new("الحالة")
                },
                rows.Select(r => new object?[]
                {
                    r.Code, r.Name, r.OpeningBalance, r.CurrentBalance,
                    r.CreditLimit > 0 ? r.CreditLimit : null,
                    r.CreditLimit > 0 ? r.CreditLimit - r.CurrentBalance : null,
                    Over(r) ? "نعم — متجاوز" : "لا",
                    r.IsActive == 1 ? "نشط" : "غير نشط"
                }).ToList(),
                totals: new object?[]
                {
                    null, "الإجمالي", rows.Sum(r => r.OpeningBalance),
                    rows.Sum(r => r.CurrentBalance), null, null, null, null
                },
                summary: new List<ReportSummaryCard>
                {
                    new(customer ? "إجمالي المستحق على العملاء" : "إجمالي المستحق للموردين",
                        rows.Where(r => r.CurrentBalance > 0).Sum(r => r.CurrentBalance)),
                    new(customer ? "أرصدة دائنة للعملاء" : "أرصدة مدينة للموردين",
                        rows.Where(r => r.CurrentBalance < 0).Sum(r => r.CurrentBalance),
                        hint: "أرصدة سالبة: دفعات مقدمة أو تسويات"),
                    new("عدد المعروضين", rows.Count, ReportColumnKind.Integer),
                    new("متجاوزون حد الائتمان", rows.Count(Over), ReportColumnKind.Integer)
                });
        }

        // ---------- حركة النقدية والبنوك ----------

        private sealed class AcctHrCashFlowRow
        {
            public string Kind { get; set; } = "";
            public string? Code { get; set; }
            public string? Name { get; set; }
            public decimal ReceiptsIn { get; set; }
            public decimal TransfersIn { get; set; }
            public decimal PaymentsOut { get; set; }
            public decimal TransfersOut { get; set; }
            public decimal CurrentBalance { get; set; }
            public int IsActive { get; set; }
        }

        public async Task<ReportTable> GetCashFlowAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_CASHFLOW", "حركة النقدية والبنوك");
            filter.ValidatePeriod();
            // المبلغ المحلي مع بديل محسوب عند غيابه، كما في TreasuryService:938-939.
            const string local = "ISNULL(NULLIF({0}.AmountLocal,0), {0}.Amount * ISNULL(NULLIF({0}.ExchangeRate,0),1))";
            string Local(string alias) => string.Format(local, alias);
            var rows = await QueryAsync<AcctHrCashFlowRow>(
                $@"SELECT N'خزينة' AS Kind, cb.CashBoxCode AS Code, cb.CashBoxNameAr AS Name,
                      ISNULL((SELECT SUM({Local("rv")}) FROM dbo.ReceiptVouchers rv
                              WHERE rv.CashBoxID = cb.CashBoxID AND rv.ReceiptStatus = 2
                                AND (@From IS NULL OR rv.ReceiptDate >= @From)
                                AND (@To IS NULL OR rv.ReceiptDate < DATEADD(DAY,1,@To))),0) AS ReceiptsIn,
                      ISNULL((SELECT SUM({Local("ct")}) FROM dbo.CashTransfers ct
                              WHERE ct.ToCashBoxID = cb.CashBoxID AND ct.Status = 2
                                AND (@From IS NULL OR ct.TransferDate >= @From)
                                AND (@To IS NULL OR ct.TransferDate < DATEADD(DAY,1,@To))),0) AS TransfersIn,
                      ISNULL((SELECT SUM({Local("pv")}) FROM dbo.PaymentVouchers pv
                              WHERE pv.CashBoxID = cb.CashBoxID AND pv.PaymentStatus = 2
                                AND (@From IS NULL OR pv.PaymentDate >= @From)
                                AND (@To IS NULL OR pv.PaymentDate < DATEADD(DAY,1,@To))),0) AS PaymentsOut,
                      ISNULL((SELECT SUM({Local("ct")}) FROM dbo.CashTransfers ct
                              WHERE ct.FromCashBoxID = cb.CashBoxID AND ct.Status = 2
                                AND (@From IS NULL OR ct.TransferDate >= @From)
                                AND (@To IS NULL OR ct.TransferDate < DATEADD(DAY,1,@To))),0) AS TransfersOut,
                      ISNULL(cb.CurrentBalance,0) AS CurrentBalance,
                      CAST(ISNULL(cb.IsActive,0) AS INT) AS IsActive
                   FROM dbo.CashBoxes cb
                   UNION ALL
                   SELECT N'حساب بنكي', ba.BankAccountCode,
                          ba.BankName + ISNULL(N' — ' + ba.AccountNumber, N''),
                      ISNULL((SELECT SUM({Local("rv")}) FROM dbo.ReceiptVouchers rv
                              WHERE rv.BankAccountID = ba.BankAccountID AND rv.ReceiptStatus = 2
                                AND (@From IS NULL OR rv.ReceiptDate >= @From)
                                AND (@To IS NULL OR rv.ReceiptDate < DATEADD(DAY,1,@To))),0),
                      0,
                      ISNULL((SELECT SUM({Local("pv")}) FROM dbo.PaymentVouchers pv
                              WHERE pv.BankAccountID = ba.BankAccountID AND pv.PaymentStatus = 2
                                AND (@From IS NULL OR pv.PaymentDate >= @From)
                                AND (@To IS NULL OR pv.PaymentDate < DATEADD(DAY,1,@To))),0),
                      0,
                      ISNULL(ba.CurrentBalance,0),
                      CAST(ISNULL(ba.IsActive,0) AS INT)
                   FROM dbo.BankAccounts ba",
                new { filter.From, filter.To });

            rows = rows
                .Where(r => r.IsActive == 1 || r.CurrentBalance != 0
                            || r.ReceiptsIn != 0 || r.PaymentsOut != 0
                            || r.TransfersIn != 0 || r.TransfersOut != 0)
                .OrderBy(r => r.Kind).ThenBy(r => r.Name).ToList();

            decimal In(AcctHrCashFlowRow r) => r.ReceiptsIn + r.TransfersIn;
            decimal Out(AcctHrCashFlowRow r) => r.PaymentsOut + r.TransfersOut;

            return Table("حركة النقدية والبنوك", filter,
                "الدخول من سندات القبض المعتمدة والتحويلات الواردة المعتمدة، والخروج من سندات الصرف المعتمدة والتحويلات الصادرة المعتمدة، بالمبالغ المحلية. التحويلات بين الخزائن فقط، فلا تظهر للحسابات البنكية. الرصيد الحالي رصيد لحظي كما هو مسجل الآن، ولا توجد أرصدة افتتاحية تاريخية موثوقة، لذلك قد لا يربط صافي الفترة بين رصيد أولها وآخرها.",
                new List<ReportColumn>
                {
                    new("النوع"), new("الكود"), new("الاسم", width: 34),
                    new("سندات قبض", ReportColumnKind.Money),
                    new("تحويلات واردة", ReportColumnKind.Money),
                    new("إجمالي الدخول", ReportColumnKind.Money),
                    new("سندات صرف", ReportColumnKind.Money),
                    new("تحويلات صادرة", ReportColumnKind.Money),
                    new("إجمالي الخروج", ReportColumnKind.Money),
                    new("صافي الفترة", ReportColumnKind.Money),
                    new("الرصيد الحالي", ReportColumnKind.Money)
                },
                rows.Select(r => new object?[]
                {
                    r.Kind, r.Code, r.Name, r.ReceiptsIn, r.TransfersIn, In(r),
                    r.PaymentsOut, r.TransfersOut, Out(r), In(r) - Out(r), r.CurrentBalance
                }).ToList(),
                totals: new object?[]
                {
                    null, null, "الإجمالي",
                    rows.Sum(r => r.ReceiptsIn), rows.Sum(r => r.TransfersIn), rows.Sum(In),
                    rows.Sum(r => r.PaymentsOut), rows.Sum(r => r.TransfersOut), rows.Sum(Out),
                    rows.Sum(r => In(r) - Out(r)), rows.Sum(r => r.CurrentBalance)
                },
                summary: new List<ReportSummaryCard>
                {
                    new("إجمالي دخول الفترة", rows.Sum(In)),
                    new("إجمالي خروج الفترة", rows.Sum(Out)),
                    new("صافي الفترة", rows.Sum(r => In(r) - Out(r)),
                        hint: "يشمل تحويلات داخلية بين الخزائن"),
                    new("الأرصدة الحالية مجمعة", rows.Sum(r => r.CurrentBalance))
                });
        }

        // ---------- الشيكات ----------

        private sealed class AcctHrChequeRow
        {
            public string? ChequeNumber { get; set; }
            public int ChequeType { get; set; }
            public string? EntityName { get; set; }
            public string? BankName { get; set; }
            public DateTime? ChequeDate { get; set; }
            public DateTime? DueDate { get; set; }
            public decimal Amount { get; set; }
            public int ChequeStatus { get; set; }
            public DateTime? CollectionDate { get; set; }
            public DateTime? BounceDate { get; set; }
            public string? BounceReason { get; set; }
        }

        private static string ChequeStatusName(int s) => s switch
        {
            1 => "بالحافظة", 2 => "مقدم للبنك", 3 => "محصل",
            4 => "مرتجع", 5 => "ملغي", _ => "غير محدد"
        };

        public async Task<ReportTable> GetChequesAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_CHEQUES", "الشيكات");
            filter.ValidatePeriod();
            var rows = await QueryAsync<AcctHrChequeRow>(
                @"SELECT ChequeNumber, CAST(ChequeType AS INT) AS ChequeType, EntityName, BankName,
                         ChequeDate, DueDate, Amount, CAST(ChequeStatus AS INT) AS ChequeStatus,
                         CollectionDate, BounceDate, BounceReason
                  FROM dbo.Cheques
                  WHERE (@From IS NULL OR DueDate >= @From)
                    AND (@To IS NULL OR DueDate < DATEADD(DAY,1,@To))
                    AND (@Status IS NULL OR ChequeStatus = @Status)
                  ORDER BY DueDate, ChequeNumber",
                new { filter.From, filter.To, filter.Status });

            var today = DateTime.Today;
            int? Days(AcctHrChequeRow r) => r.DueDate.HasValue
                ? (r.DueDate.Value.Date - today).Days : null;
            bool Open(AcctHrChequeRow r) => r.ChequeStatus is 1 or 2;
            var dueSoon = rows.Where(r => Open(r) && Days(r) is >= 0 and <= 7).ToList();
            var overdue = rows.Where(r => Open(r) && Days(r) < 0).ToList();
            var bounced = rows.Where(r => r.ChequeStatus == 4).ToList();

            return Table("الشيكات", filter,
                "الفترة على تاريخ الاستحقاق. «أيام للاستحقاق» سالبة تعني شيكًا مفتوحًا تجاوز استحقاقه. البطاقات محسوبة من الصفوف المعروضة بعد الفلاتر، والمفتوح هو بالحافظة أو مقدم للبنك.",
                new List<ReportColumn>
                {
                    new("رقم الشيك"), new("النوع"), new("الجهة", width: 30), new("البنك", width: 24),
                    new("تاريخ الإصدار", ReportColumnKind.Date),
                    new("الاستحقاق", ReportColumnKind.Date),
                    new("المبلغ", ReportColumnKind.Money), new("الحالة"),
                    new("أيام للاستحقاق", ReportColumnKind.Integer),
                    new("تاريخ التحصيل", ReportColumnKind.Date),
                    new("تاريخ الارتجاع", ReportColumnKind.Date),
                    new("سبب الارتجاع", width: 26)
                },
                rows.Select(r => new object?[]
                {
                    r.ChequeNumber, r.ChequeType == 1 ? "وارد" : r.ChequeType == 2 ? "صادر" : "غير محدد",
                    r.EntityName, r.BankName, r.ChequeDate, r.DueDate, r.Amount,
                    ChequeStatusName(r.ChequeStatus), Days(r),
                    r.CollectionDate, r.BounceDate, r.BounceReason
                }).ToList(),
                totals: new object?[]
                {
                    null, null, null, null, null, "الإجمالي",
                    rows.Sum(r => r.Amount), null, null, null, null, null
                },
                summary: new List<ReportSummaryCard>
                {
                    new("مستحق خلال 7 أيام", dueSoon.Sum(r => r.Amount),
                        hint: $"{dueSoon.Count} شيكًا مفتوحًا"),
                    new("متأخر الاستحقاق", overdue.Sum(r => r.Amount),
                        hint: $"{overdue.Count} شيكًا مفتوحًا"),
                    new("مرتجع", bounced.Sum(r => r.Amount), hint: $"{bounced.Count} شيكًا"),
                    new("عدد المعروض", rows.Count, ReportColumnKind.Integer)
                },
                filterText: filter.Status.HasValue
                    ? $"الحالة: {ChequeStatusName(filter.Status.Value)}" : null);
        }

        // ---------- المصروفات بمركز التكلفة ----------

        private sealed class AcctHrExpenseRow
        {
            public string? AccountCode { get; set; }
            public string? AccountName { get; set; }
            public string? CostCenterName { get; set; }
            public int DocCount { get; set; }
            public decimal Amount { get; set; }
        }

        public async Task<ReportTable> GetExpensesByCostCenterAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_EXPENSES", "المصروفات بمركز التكلفة");
            filter.ValidatePeriod();
            var rows = await QueryAsync<AcctHrExpenseRow>(
                @"SELECT coa.AccountCode, coa.AccountNameAr AS AccountName,
                         ISNULL(cc.CostCenterCode + N' — ' + cc.CostCenterNameAr, N'بدون مركز تكلفة') AS CostCenterName,
                         COUNT(*) AS DocCount, SUM(oe.Amount) AS Amount
                  FROM dbo.OverheadExpenses oe
                  LEFT JOIN dbo.ChartOfAccounts coa ON oe.AccountID = coa.AccountID
                  LEFT JOIN dbo.CostCenters cc ON oe.CostCenterID = cc.CostCenterID
                  WHERE ISNULL(oe.ExpenseStatus,1) = 2
                    AND (@From IS NULL OR oe.ExpenseDate >= @From)
                    AND (@To IS NULL OR oe.ExpenseDate < DATEADD(DAY,1,@To))
                    AND (@CostCenterId IS NULL OR oe.CostCenterID = @CostCenterId)
                  GROUP BY coa.AccountCode, coa.AccountNameAr,
                           cc.CostCenterCode, cc.CostCenterNameAr
                  ORDER BY SUM(oe.Amount) DESC",
                new { filter.From, filter.To, filter.CostCenterId });

            return Table("المصروفات بمركز التكلفة", filter,
                "المصدر هو مصروفات شاشة المصروفات (OverheadExpenses) المعتمدة فقط، مجمعة ببند المصروف ومركز التكلفة. سندات الصرف المرتبطة بحساب مصروف لا تدخل هنا حتى لا يتكرر المصروف الواحد مرتين.",
                new List<ReportColumn>
                {
                    new("كود الحساب"), new("بند المصروف", width: 36),
                    new("مركز التكلفة", width: 30),
                    new("عدد المستندات", ReportColumnKind.Integer),
                    new("المبلغ", ReportColumnKind.Money)
                },
                rows.Select(r => new object?[]
                {
                    r.AccountCode, r.AccountName, r.CostCenterName, r.DocCount, r.Amount
                }).ToList(),
                totals: new object?[]
                {
                    null, "الإجمالي", null, rows.Sum(r => r.DocCount), rows.Sum(r => r.Amount)
                },
                summary: new List<ReportSummaryCard>
                {
                    new("إجمالي المصروفات المعتمدة", rows.Sum(r => r.Amount)),
                    new("عدد المستندات", rows.Sum(r => r.DocCount), ReportColumnKind.Integer),
                    new("بنود ومراكز معروضة", rows.Count, ReportColumnKind.Integer)
                });
        }

        // ---------- ملخص الرواتب (مقيد) ----------

        private sealed class AcctHrPayrollRow
        {
            public DateTime PayrollMonth { get; set; }
            public string? PayrollTitle { get; set; }
            public int PayrollStatus { get; set; }
            public int EmployeeCount { get; set; }
            public decimal Gross { get; set; }
            public decimal InsuranceEmp { get; set; }
            public decimal InsuranceComp { get; set; }
            public decimal Tax { get; set; }
            public decimal Loans { get; set; }
            public decimal Penalties { get; set; }
            public decimal Absence { get; set; }
            public decimal Deductions { get; set; }
            public decimal Net { get; set; }
        }

        public async Task<ReportTable> GetPayrollSummaryAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_PAYROLL", "ملخص الرواتب");
            filter.ValidatePeriod();
            // المعتمد والمدفوع فقط؛ المسودة والمحسوب لم يثبتا بعد.
            var rows = filter.DepartmentId.HasValue
                ? await QueryAsync<AcctHrPayrollRow>(
                    @"SELECT p.PayrollMonth, p.PayrollTitle, CAST(p.PayrollStatus AS INT) AS PayrollStatus,
                             COUNT(*) AS EmployeeCount,
                             SUM(CAST(pd.GrossEarnings AS DECIMAL(18,2))) AS Gross,
                             SUM(pd.InsuranceEmployee) AS InsuranceEmp,
                             SUM(pd.InsuranceCompany) AS InsuranceComp,
                             SUM(pd.IncomeTax) AS Tax,
                             SUM(pd.LoanDeduction) AS Loans,
                             SUM(pd.PenaltyDeduction) AS Penalties,
                             SUM(pd.AbsenceDeduction) AS Absence,
                             SUM(CAST(pd.TotalDeductions AS DECIMAL(18,2))) AS Deductions,
                             SUM(CAST(pd.NetSalary AS DECIMAL(18,2))) AS Net
                      FROM dbo.Payroll p
                      INNER JOIN dbo.PayrollDetails pd ON pd.PayrollID = p.PayrollID
                      INNER JOIN dbo.Employees e ON e.EmployeeID = pd.EmployeeID
                      WHERE p.PayrollStatus IN (3,4)
                        AND e.DepartmentID = @DepartmentId
                        AND (@From IS NULL OR p.PayrollMonth >= @From)
                        AND (@To IS NULL OR p.PayrollMonth < DATEADD(DAY,1,@To))
                      GROUP BY p.PayrollMonth, p.PayrollTitle, p.PayrollStatus, p.PayrollID
                      ORDER BY p.PayrollMonth",
                    new { filter.From, filter.To, filter.DepartmentId })
                : await QueryAsync<AcctHrPayrollRow>(
                    @"SELECT PayrollMonth, PayrollTitle, CAST(PayrollStatus AS INT) AS PayrollStatus,
                             EmployeeCount, TotalGrossEarnings AS Gross,
                             TotalInsuranceEmp AS InsuranceEmp, TotalInsuranceComp AS InsuranceComp,
                             TotalTax AS Tax, TotalLoanDeductions AS Loans,
                             TotalPenalties AS Penalties, TotalAbsenceDeductions AS Absence,
                             TotalDeductions AS Deductions, TotalNetSalary AS Net
                      FROM dbo.Payroll
                      WHERE PayrollStatus IN (3,4)
                        AND (@From IS NULL OR PayrollMonth >= @From)
                        AND (@To IS NULL OR PayrollMonth < DATEADD(DAY,1,@To))
                      ORDER BY PayrollMonth",
                    new { filter.From, filter.To });

            return Table("ملخص الرواتب", filter,
                "كشوف الرواتب المعتمدة والمدفوعة فقط، والفترة على شهر الراتب. تأمين الشركة تكلفة على الشركة وليس استقطاعًا من الموظف، لذلك لا يدخل في إجمالي الاستقطاعات. عند اختيار قسم تجمع الأرقام من تفاصيل الكشف لموظفي ذلك القسم فقط، وعدد الموظفين مجموع عبر الكشوف فقد يتكرر الموظف بين الشهور.",
                new List<ReportColumn>
                {
                    new("شهر الراتب", ReportColumnKind.Date), new("العنوان", width: 26),
                    new("الحالة"), new("الموظفون", ReportColumnKind.Integer),
                    new("الإجمالي قبل الاستقطاع", ReportColumnKind.Money),
                    new("تأمين موظف", ReportColumnKind.Money),
                    new("تأمين شركة", ReportColumnKind.Money),
                    new("ضريبة", ReportColumnKind.Money),
                    new("سلف", ReportColumnKind.Money),
                    new("جزاءات", ReportColumnKind.Money),
                    new("غياب", ReportColumnKind.Money),
                    new("إجمالي الاستقطاعات", ReportColumnKind.Money),
                    new("الصافي", ReportColumnKind.Money)
                },
                rows.Select(r => new object?[]
                {
                    r.PayrollMonth, r.PayrollTitle,
                    r.PayrollStatus == 3 ? "معتمد" : "مدفوع", r.EmployeeCount,
                    r.Gross, r.InsuranceEmp, r.InsuranceComp, r.Tax, r.Loans,
                    r.Penalties, r.Absence, r.Deductions, r.Net
                }).ToList(),
                totals: new object?[]
                {
                    null, "الإجمالي", null, rows.Sum(r => r.EmployeeCount),
                    rows.Sum(r => r.Gross), rows.Sum(r => r.InsuranceEmp),
                    rows.Sum(r => r.InsuranceComp), rows.Sum(r => r.Tax),
                    rows.Sum(r => r.Loans), rows.Sum(r => r.Penalties),
                    rows.Sum(r => r.Absence), rows.Sum(r => r.Deductions),
                    rows.Sum(r => r.Net)
                },
                summary: new List<ReportSummaryCard>
                {
                    new("إجمالي الرواتب قبل الاستقطاع", rows.Sum(r => r.Gross)),
                    new("إجمالي الاستقطاعات", rows.Sum(r => r.Deductions)),
                    new("إجمالي الصافي", rows.Sum(r => r.Net)),
                    new("عدد الكشوف", rows.Count, ReportColumnKind.Integer)
                },
                filterText: filter.DepartmentId.HasValue ? "قسم محدد" : null);
        }

        // ---------- السلف والقروض القائمة ----------

        private sealed class AcctHrLoanRow
        {
            public string? LoanNumber { get; set; }
            public string? EmployeeName { get; set; }
            public string? DepartmentName { get; set; }
            public int LoanType { get; set; }
            public DateTime? LoanDate { get; set; }
            public decimal LoanAmount { get; set; }
            public decimal PaidAmount { get; set; }
            public decimal RemainingAmount { get; set; }
            public decimal InstallmentAmount { get; set; }
            public DateTime? NextDue { get; set; }
            public int OverdueCount { get; set; }
            public decimal OverdueAmount { get; set; }
            public int LoanStatus { get; set; }
        }

        public async Task<ReportTable> GetOutstandingLoansAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_LOANS", "السلف والقروض القائمة");
            var rows = await QueryAsync<AcctHrLoanRow>(
                @"SELECT l.LoanNumber, e.FullNameAr AS EmployeeName,
                         d.DepartmentNameAr AS DepartmentName,
                         CAST(l.LoanType AS INT) AS LoanType, l.LoanDate,
                         l.LoanAmount, ISNULL(l.PaidAmount,0) AS PaidAmount,
                         CAST(l.RemainingAmount AS DECIMAL(18,2)) AS RemainingAmount,
                         ISNULL(l.InstallmentAmount,0) AS InstallmentAmount,
                         (SELECT MIN(li.DueDate) FROM dbo.LoanInstallments li
                          WHERE li.LoanID = l.LoanID AND li.InstallmentStatus = 1) AS NextDue,
                         (SELECT COUNT(*) FROM dbo.LoanInstallments li
                          WHERE li.LoanID = l.LoanID AND li.InstallmentStatus = 1
                            AND li.DueDate < CAST(GETDATE() AS DATE)) AS OverdueCount,
                         ISNULL((SELECT SUM(li.Amount - ISNULL(li.PaidAmount,0))
                                 FROM dbo.LoanInstallments li
                                 WHERE li.LoanID = l.LoanID AND li.InstallmentStatus = 1
                                   AND li.DueDate < CAST(GETDATE() AS DATE)),0) AS OverdueAmount,
                         CAST(l.LoanStatus AS INT) AS LoanStatus
                  FROM dbo.EmployeeLoans l
                  INNER JOIN dbo.Employees e ON e.EmployeeID = l.EmployeeID
                  LEFT JOIN dbo.Departments d ON d.DepartmentID = e.DepartmentID
                  WHERE l.LoanStatus IN (2,3)
                    AND CAST(l.RemainingAmount AS DECIMAL(18,2)) > 0
                    AND (@DepartmentId IS NULL OR e.DepartmentID = @DepartmentId)
                  ORDER BY l.RemainingAmount DESC",
                new { filter.DepartmentId });

            return Table("السلف والقروض القائمة", filter,
                "السلف والقروض المعتمدة والجارية التي لها متبقٍ موجب. القسط المتأخر قسط غير مسدد تجاوز تاريخ استحقاقه اليوم، وأقرب استحقاق هو أول قسط غير مسدد.",
                new List<ReportColumn>
                {
                    new("رقم السلفة"), new("الموظف", width: 30), new("القسم", width: 22),
                    new("النوع"), new("تاريخ السلفة", ReportColumnKind.Date),
                    new("المبلغ", ReportColumnKind.Money),
                    new("المسدد", ReportColumnKind.Money),
                    new("المتبقي", ReportColumnKind.Money),
                    new("القسط الشهري", ReportColumnKind.Money),
                    new("أقرب استحقاق", ReportColumnKind.Date),
                    new("أقساط متأخرة", ReportColumnKind.Integer),
                    new("مبلغ المتأخر", ReportColumnKind.Money),
                    new("الحالة")
                },
                rows.Select(r => new object?[]
                {
                    r.LoanNumber, r.EmployeeName, r.DepartmentName,
                    r.LoanType == 1 ? "سلفة" : r.LoanType == 2 ? "قرض" : "غير محدد",
                    r.LoanDate, r.LoanAmount, r.PaidAmount, r.RemainingAmount,
                    r.InstallmentAmount, r.NextDue, r.OverdueCount, r.OverdueAmount,
                    r.LoanStatus == 2 ? "معتمد" : "جاري السداد"
                }).ToList(),
                totals: new object?[]
                {
                    null, "الإجمالي", null, null, null,
                    rows.Sum(r => r.LoanAmount), rows.Sum(r => r.PaidAmount),
                    rows.Sum(r => r.RemainingAmount), null, null,
                    rows.Sum(r => r.OverdueCount), rows.Sum(r => r.OverdueAmount), null
                },
                summary: new List<ReportSummaryCard>
                {
                    new("إجمالي المتبقي", rows.Sum(r => r.RemainingAmount)),
                    new("عدد السلف والقروض", rows.Count, ReportColumnKind.Integer),
                    new("أقساط متأخرة", rows.Sum(r => r.OverdueAmount),
                        hint: $"{rows.Sum(r => r.OverdueCount)} قسطًا")
                },
                filterText: filter.DepartmentId.HasValue ? "قسم محدد" : null);
        }

        // ---------- الحضور الشهري ----------

        private sealed class AcctHrAttendanceRow
        {
            public string? EmployeeCode { get; set; }
            public string? EmployeeName { get; set; }
            public string? DepartmentName { get; set; }
            public int RecordedDays { get; set; }
            public int PresentDays { get; set; }
            public int LateDays { get; set; }
            public int AbsentDays { get; set; }
            public int LeaveDays { get; set; }
            public int MissionDays { get; set; }
            public int OtherDays { get; set; }
            public int LateMinutes { get; set; }
            public decimal OvertimeHours { get; set; }
            public decimal WorkedHours { get; set; }
        }

        public async Task<ReportTable> GetAttendanceSummaryAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_ATTENDANCE", "الحضور الشهري");
            filter.ValidatePeriod();
            var rows = await QueryAsync<AcctHrAttendanceRow>(
                @"SELECT e.EmployeeCode, e.FullNameAr AS EmployeeName,
                         d.DepartmentNameAr AS DepartmentName,
                         COUNT(*) AS RecordedDays,
                         SUM(CASE WHEN a.AttendanceStatus = 1 THEN 1 ELSE 0 END) AS PresentDays,
                         SUM(CASE WHEN a.AttendanceStatus = 5 THEN 1 ELSE 0 END) AS LateDays,
                         SUM(CASE WHEN a.AttendanceStatus = 2 THEN 1 ELSE 0 END) AS AbsentDays,
                         SUM(CASE WHEN a.AttendanceStatus = 3 THEN 1 ELSE 0 END) AS LeaveDays,
                         SUM(CASE WHEN a.AttendanceStatus = 4 THEN 1 ELSE 0 END) AS MissionDays,
                         SUM(CASE WHEN a.AttendanceStatus IN (6,7) THEN 1 ELSE 0 END) AS OtherDays,
                         ISNULL(SUM(CAST(a.LateMinutes AS INT)),0) AS LateMinutes,
                         ISNULL(SUM(a.OvertimeHours),0) AS OvertimeHours,
                         ISNULL(SUM(CAST(a.WorkedHours AS DECIMAL(18,2))),0) AS WorkedHours
                  FROM dbo.AttendanceRecords a
                  INNER JOIN dbo.Employees e ON e.EmployeeID = a.EmployeeID
                  LEFT JOIN dbo.Departments d ON d.DepartmentID = e.DepartmentID
                  WHERE (@From IS NULL OR a.AttendanceDate >= @From)
                    AND (@To IS NULL OR a.AttendanceDate < DATEADD(DAY,1,@To))
                    AND (@DepartmentId IS NULL OR e.DepartmentID = @DepartmentId)
                  GROUP BY e.EmployeeCode, e.FullNameAr, d.DepartmentNameAr, e.EmployeeID
                  ORDER BY d.DepartmentNameAr, e.FullNameAr",
                new { filter.From, filter.To, filter.DepartmentId });

            return Table("الحضور الشهري", filter,
                "تجميع سجلات الحضور المسجلة فعليًا في الفترة لكل موظف؛ قيمة التقرير رهينة انتظام التسجيل اليومي، فاليوم غير المسجل لا يظهر في أي عمود. «حاضر» لا يشمل أيام التأخير المعروضة منفصلة، و«أخرى» تشمل الإذن والعطلة الرسمية.",
                new List<ReportColumn>
                {
                    new("الكود"), new("الموظف", width: 30), new("القسم", width: 22),
                    new("أيام مسجلة", ReportColumnKind.Integer),
                    new("حاضر", ReportColumnKind.Integer),
                    new("تأخير", ReportColumnKind.Integer),
                    new("غائب", ReportColumnKind.Integer),
                    new("إجازة", ReportColumnKind.Integer),
                    new("مأمورية", ReportColumnKind.Integer),
                    new("أخرى", ReportColumnKind.Integer),
                    new("دقائق التأخير", ReportColumnKind.Integer),
                    new("ساعات إضافية", ReportColumnKind.Quantity),
                    new("ساعات العمل", ReportColumnKind.Quantity)
                },
                rows.Select(r => new object?[]
                {
                    r.EmployeeCode, r.EmployeeName, r.DepartmentName, r.RecordedDays,
                    r.PresentDays, r.LateDays, r.AbsentDays, r.LeaveDays, r.MissionDays,
                    r.OtherDays, r.LateMinutes, r.OvertimeHours, r.WorkedHours
                }).ToList(),
                totals: new object?[]
                {
                    null, "الإجمالي", null, rows.Sum(r => r.RecordedDays),
                    rows.Sum(r => r.PresentDays), rows.Sum(r => r.LateDays),
                    rows.Sum(r => r.AbsentDays), rows.Sum(r => r.LeaveDays),
                    rows.Sum(r => r.MissionDays), rows.Sum(r => r.OtherDays),
                    rows.Sum(r => r.LateMinutes), rows.Sum(r => r.OvertimeHours),
                    rows.Sum(r => r.WorkedHours)
                },
                summary: new List<ReportSummaryCard>
                {
                    new("موظفون لهم سجلات", rows.Count, ReportColumnKind.Integer),
                    new("أيام غياب", rows.Sum(r => r.AbsentDays), ReportColumnKind.Integer),
                    new("دقائق تأخير", rows.Sum(r => r.LateMinutes), ReportColumnKind.Integer),
                    new("ساعات إضافية", rows.Sum(r => r.OvertimeHours), ReportColumnKind.Quantity)
                },
                filterText: filter.DepartmentId.HasValue ? "قسم محدد" : null);
        }

        // ---------- الإجازات ----------

        private sealed class AcctHrLeaveRow
        {
            public string? RequestNumber { get; set; }
            public string? EmployeeName { get; set; }
            public string? DepartmentName { get; set; }
            public string? LeaveTypeName { get; set; }
            public DateTime StartDate { get; set; }
            public DateTime EndDate { get; set; }
            public decimal NumberOfDays { get; set; }
            public int RequestStatus { get; set; }
            public string? Reason { get; set; }
        }

        private static string LeaveStatusName(int s) => s switch
        {
            1 => "مقدم", 2 => "معتمد مدير", 3 => "معتمد HR",
            4 => "مرفوض", 5 => "ملغي", _ => "غير محدد"
        };

        public async Task<ReportTable> GetLeavesAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_LEAVES", "الإجازات وأرصدتها");
            filter.ValidatePeriod();
            var rows = await QueryAsync<AcctHrLeaveRow>(
                @"SELECT lr.RequestNumber, e.FullNameAr AS EmployeeName,
                         d.DepartmentNameAr AS DepartmentName,
                         lt.LeaveTypeNameAr AS LeaveTypeName,
                         lr.StartDate, lr.EndDate, lr.NumberOfDays,
                         CAST(lr.RequestStatus AS INT) AS RequestStatus, lr.Reason
                  FROM dbo.LeaveRequests lr
                  INNER JOIN dbo.Employees e ON e.EmployeeID = lr.EmployeeID
                  LEFT JOIN dbo.Departments d ON d.DepartmentID = e.DepartmentID
                  LEFT JOIN dbo.LeaveTypes lt ON lt.LeaveTypeID = lr.LeaveTypeID
                  WHERE (@From IS NULL OR lr.StartDate >= @From)
                    AND (@To IS NULL OR lr.StartDate < DATEADD(DAY,1,@To))
                    AND (@DepartmentId IS NULL OR e.DepartmentID = @DepartmentId)
                    AND (@Status IS NULL OR lr.RequestStatus = @Status)
                  ORDER BY lr.StartDate DESC, e.FullNameAr",
                new { filter.From, filter.To, filter.DepartmentId, filter.Status });

            var approved = rows.Where(r => r.RequestStatus == 3).ToList();
            var pending = rows.Where(r => r.RequestStatus is 1 or 2).ToList();

            return Table("الإجازات وأرصدتها", filter,
                "طلبات الإجازة التي تبدأ في الفترة. الاعتماد النهائي هو «معتمد HR»، أما «معتمد مدير» فما زال بانتظار اعتماد الموارد البشرية. أرصدة الإجازات المتبقية لكل موظف في شاشة أرصدة الإجازات.",
                new List<ReportColumn>
                {
                    new("رقم الطلب"), new("الموظف", width: 30), new("القسم", width: 22),
                    new("نوع الإجازة", width: 20),
                    new("من", ReportColumnKind.Date), new("إلى", ReportColumnKind.Date),
                    new("الأيام", ReportColumnKind.Quantity), new("الحالة"),
                    new("السبب", width: 30)
                },
                rows.Select(r => new object?[]
                {
                    r.RequestNumber, r.EmployeeName, r.DepartmentName, r.LeaveTypeName,
                    r.StartDate, r.EndDate, r.NumberOfDays,
                    LeaveStatusName(r.RequestStatus), r.Reason
                }).ToList(),
                totals: new object?[]
                {
                    null, "الإجمالي", null, null, null, null,
                    rows.Sum(r => r.NumberOfDays), null, null
                },
                summary: new List<ReportSummaryCard>
                {
                    new("طلبات معروضة", rows.Count, ReportColumnKind.Integer),
                    new("أيام معتمدة نهائيًا", approved.Sum(r => r.NumberOfDays),
                        ReportColumnKind.Quantity, $"{approved.Count} طلبًا"),
                    new("أيام بانتظار الاعتماد", pending.Sum(r => r.NumberOfDays),
                        ReportColumnKind.Quantity, $"{pending.Count} طلبًا"),
                    new("مرفوض أو ملغي",
                        rows.Count(r => r.RequestStatus is 4 or 5), ReportColumnKind.Integer)
                },
                filterText: filter.Status.HasValue
                    ? $"الحالة: {LeaveStatusName(filter.Status.Value)}" : null);
        }

        // ---------- الجزاءات والمكافآت ----------

        private sealed class AcctHrPenaltyRow
        {
            public string? EmployeeName { get; set; }
            public string? DepartmentName { get; set; }
            public DateTime RecordDate { get; set; }
            public int RecordType { get; set; }
            public string? Category { get; set; }
            public string? Description { get; set; }
            public decimal Amount { get; set; }
            public DateTime? EffectiveMonth { get; set; }
            public int RecordStatus { get; set; }
        }

        public async Task<ReportTable> GetPenaltiesRewardsAsync(ReportFilter filter)
        {
            await RequireViewAsync("SCR_RPT_PENALTIES", "الجزاءات والمكافآت");
            filter.ValidatePeriod();
            var rows = await QueryAsync<AcctHrPenaltyRow>(
                @"SELECT e.FullNameAr AS EmployeeName, d.DepartmentNameAr AS DepartmentName,
                         pr.RecordDate, CAST(pr.RecordType AS INT) AS RecordType,
                         pr.Category, pr.Description, ISNULL(pr.Amount,0) AS Amount,
                         pr.EffectiveMonth, CAST(pr.RecordStatus AS INT) AS RecordStatus
                  FROM dbo.EmployeePenaltiesRewards pr
                  INNER JOIN dbo.Employees e ON e.EmployeeID = pr.EmployeeID
                  LEFT JOIN dbo.Departments d ON d.DepartmentID = e.DepartmentID
                  WHERE (@From IS NULL OR pr.RecordDate >= @From)
                    AND (@To IS NULL OR pr.RecordDate < DATEADD(DAY,1,@To))
                    AND (@DepartmentId IS NULL OR e.DepartmentID = @DepartmentId)
                    AND (@Status IS NULL OR pr.RecordType = @Status)
                  ORDER BY pr.RecordDate DESC, e.FullNameAr",
                new { filter.From, filter.To, filter.DepartmentId, filter.Status });

            var penalties = rows.Where(r => r.RecordType == 1 && r.RecordStatus == 2).ToList();
            var rewards = rows.Where(r => r.RecordType == 2 && r.RecordStatus == 2).ToList();

            return Table("الجزاءات والمكافآت", filter,
                "جزاءات ومكافآت الفترة بتاريخ إصدارها بكل حالاتها، والبطاقات للمعتمد منها فقط. الشهر الفعّال هو شهر تأثيرها في الراتب وقد يختلف عن تاريخ الإصدار.",
                new List<ReportColumn>
                {
                    new("الموظف", width: 30), new("القسم", width: 22),
                    new("التاريخ", ReportColumnKind.Date), new("النوع"),
                    new("الفئة", width: 20), new("الوصف", width: 36),
                    new("المبلغ", ReportColumnKind.Money),
                    new("الشهر الفعّال", ReportColumnKind.Date), new("الحالة")
                },
                rows.Select(r => new object?[]
                {
                    r.EmployeeName, r.DepartmentName, r.RecordDate,
                    r.RecordType == 1 ? "جزاء" : r.RecordType == 2 ? "مكافأة" : "غير محدد",
                    r.Category, r.Description, r.Amount, r.EffectiveMonth,
                    r.RecordStatus switch
                    {
                        1 => "مقدم", 2 => "معتمد", 3 => "ملغي", _ => "غير محدد"
                    }
                }).ToList(),
                summary: new List<ReportSummaryCard>
                {
                    new("جزاءات معتمدة", penalties.Sum(r => r.Amount),
                        hint: $"{penalties.Count} جزاءً"),
                    new("مكافآت معتمدة", rewards.Sum(r => r.Amount),
                        hint: $"{rewards.Count} مكافأة"),
                    new("سجلات معروضة", rows.Count, ReportColumnKind.Integer)
                },
                filterText: filter.Status switch
                {
                    1 => "النوع: جزاء", 2 => "النوع: مكافأة", _ => null
                });
        }
    }
}
