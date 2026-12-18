using YKCoatings.Models;

namespace YKCoatings.Services
{
    /// <summary>
    /// الأساس: تحويل القوائم المالية القائمة إلى جداول تقارير موحدة
    /// لتكتسب الطباعة وExcel من نفس أرقام شاشاتها دون إعادة حساب.
    /// الصلاحية هي صلاحية الشاشة القائمة نفسها.
    /// </summary>
    public sealed partial class ReportService
    {
        public async Task<ReportTable> GetTrialBalanceTableAsync(DateTime? from, DateTime? to)
        {
            await RequireViewAsync("SCR_TRIAL", "ميزان المراجعة");
            var filter = new ReportFilter { From = from, To = to };
            filter.ValidatePeriod();
            var lines = await _accounting.GetTrialBalanceAsync(from, to);

            var rows = lines.OrderBy(l => l.AccountCode).Select(l => new object?[]
            {
                l.AccountCode, l.AccountNameAr, l.AccountLevel, AccountTypeName(l.AccountType),
                l.OpeningBalance, l.TotalDebit, l.TotalCredit, l.Balance
            }).ToList();

            return Table("ميزان المراجعة", filter,
                "الأرصدة من القيود المرحّلة فقط. الرصيد الحالي = الافتتاحي + مدين الفترة − دائن الفترة.",
                new List<ReportColumn>
                {
                    new("كود الحساب"), new("اسم الحساب", width: 36),
                    new("المستوى", ReportColumnKind.Integer), new("النوع"),
                    new("رصيد افتتاحي", ReportColumnKind.Money),
                    new("مدين الفترة", ReportColumnKind.Money),
                    new("دائن الفترة", ReportColumnKind.Money),
                    new("الرصيد الحالي", ReportColumnKind.Money)
                },
                rows,
                totals: new object?[]
                {
                    null, "الإجمالي", null, null,
                    lines.Sum(l => l.OpeningBalance), lines.Sum(l => l.TotalDebit),
                    lines.Sum(l => l.TotalCredit), lines.Sum(l => l.Balance)
                },
                summary: new List<ReportSummaryCard>
                {
                    new("إجمالي مدين الفترة", lines.Sum(l => l.TotalDebit)),
                    new("إجمالي دائن الفترة", lines.Sum(l => l.TotalCredit)),
                    new("الفرق", lines.Sum(l => l.TotalDebit) - lines.Sum(l => l.TotalCredit),
                        hint: "يجب أن يكون صفرًا في ميزان متوازن")
                });
        }

        public async Task<ReportTable> GetIncomeStatementTableAsync(int fiscalYearId)
        {
            await RequireViewAsync("SCR_INCOME", "قائمة الدخل");
            var statement = await _accounting.GetIncomeStatementAsync(fiscalYearId);
            var filter = new ReportFilter { From = statement.FromDate, To = statement.ToDate };

            var rows = new List<object?[]>();
            void Section(string title, List<FinancialStatementLineDto> lines, decimal total)
            {
                foreach (var line in lines.OrderBy(l => l.AccountCode))
                    rows.Add(new object?[] { title, line.AccountCode, line.AccountNameAr, line.Amount });
                rows.Add(new object?[] { title, "", $"إجمالي {title}", total });
            }
            Section("الإيرادات", statement.RevenueLines, statement.TotalRevenue);
            Section("التكلفة", statement.CostLines, statement.TotalCost);
            Section("المصروفات", statement.ExpenseLines, statement.TotalExpenses);

            return Table("قائمة الدخل", filter,
                "من القيود المرحّلة في السنة المالية المختارة. صافي النتيجة = الإيرادات − التكلفة − المصروفات.",
                new List<ReportColumn>
                {
                    new("القسم"), new("كود الحساب"), new("اسم الحساب", width: 36),
                    new("المبلغ", ReportColumnKind.Money)
                },
                rows,
                summary: new List<ReportSummaryCard>
                {
                    new("إجمالي الإيرادات", statement.TotalRevenue),
                    new("مجمل الربح", statement.GrossProfit),
                    new("صافي النتيجة", statement.NetProfit)
                },
                subtitle: statement.FiscalYearName);
        }

        public async Task<ReportTable> GetBalanceSheetTableAsync(DateTime asOfDate)
        {
            await RequireViewAsync("SCR_BS", "الميزانية العمومية");
            var sheet = await _accounting.GetBalanceSheetAsync(asOfDate);
            var filter = new ReportFilter { To = asOfDate };

            var rows = new List<object?[]>();
            void Section(string title, List<FinancialStatementLineDto> lines, decimal total)
            {
                foreach (var line in lines.OrderBy(l => l.AccountCode))
                    rows.Add(new object?[] { title, line.AccountCode, line.AccountNameAr, line.Amount });
                rows.Add(new object?[] { title, "", $"إجمالي {title}", total });
            }
            Section("الأصول", sheet.AssetLines, sheet.TotalAssets);
            Section("الالتزامات", sheet.LiabilityLines, sheet.TotalLiabilities);
            Section("حقوق الملكية", sheet.EquityLines, sheet.TotalEquity);
            rows.Add(new object?[] { "نتيجة الفترة الحالية", "", "ربح/خسارة الفترة غير المقفلة", sheet.CurrentPeriodResult });

            return Table("الميزانية العمومية", filter,
                "أرصدة القيود المرحّلة حتى التاريخ المختار. الفرق يجب أن يكون صفرًا في ميزانية متوازنة.",
                new List<ReportColumn>
                {
                    new("القسم"), new("كود الحساب"), new("اسم الحساب", width: 36),
                    new("الرصيد", ReportColumnKind.Money)
                },
                rows,
                summary: new List<ReportSummaryCard>
                {
                    new("إجمالي الأصول", sheet.TotalAssets),
                    new("الالتزامات وحقوق الملكية والنتيجة",
                        sheet.TotalLiabilities + sheet.TotalEquity + sheet.CurrentPeriodResult),
                    new("الفرق", sheet.Difference, hint: "يجب أن يكون صفرًا")
                },
                subtitle: $"كما في {asOfDate:yyyy-MM-dd}");
        }

        public async Task<ReportTable> GetAccountLedgerTableAsync(int accountId, DateTime? from, DateTime? to)
        {
            await RequireViewAsync("SCR_LEDGER", "كشف حساب أستاذ");
            var filter = new ReportFilter { From = from, To = to };
            filter.ValidatePeriod();
            var lines = await _accounting.GetAccountLedgerAsync(accountId, from, to);
            var accountName = lines.FirstOrDefault() is { } first
                ? $"{first.AccountCode} — {first.AccountNameAr}" : null;

            var rows = lines.Select(l => new object?[]
            {
                l.JournalDate, l.JournalNumber, l.Description,
                l.DebitAmount, l.CreditAmount, l.RunningBalance
            }).ToList();

            return Table("كشف حساب أستاذ", filter,
                "الحركات من القيود المرحّلة فقط، والرصيد الجاري مدين موجب ودائن سالب.",
                new List<ReportColumn>
                {
                    new("التاريخ", ReportColumnKind.Date), new("رقم القيد"),
                    new("البيان", width: 44),
                    new("مدين", ReportColumnKind.Money), new("دائن", ReportColumnKind.Money),
                    new("الرصيد الجاري", ReportColumnKind.Money)
                },
                rows,
                totals: new object?[]
                {
                    null, null, "الإجمالي",
                    lines.Sum(l => l.DebitAmount), lines.Sum(l => l.CreditAmount),
                    lines.LastOrDefault()?.RunningBalance
                },
                subtitle: accountName);
        }
    }
}
