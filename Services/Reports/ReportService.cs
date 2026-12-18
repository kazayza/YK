using Dapper;
using YKCoatings.Models;

namespace YKCoatings.Services
{
    /// <summary>
    /// خدمة وحدة التقارير — استعلامات Dapper مُعامَلة على الجداول الأساسية.
    /// مقسمة ملفات جزئية بحسب المجموعة (مبيعات/مخزون/حسابات...).
    /// كل دالة تتحقق من صلاحية عرض تقريرها خادميًا قبل الاستعلام.
    /// قاعدة عامة: المستندات المعتمدة فقط، والمبالغ بالعملة المحلية.
    /// </summary>
    public sealed partial class ReportService : BaseDbService
    {
        private readonly ModuleAuthorizationService _authorization;
        private readonly AccountingService _accounting;

        public ReportService(
            IConfiguration configuration,
            ModuleAuthorizationService authorization,
            AccountingService accounting) : base(configuration)
        {
            _authorization = authorization;
            _accounting = accounting;
        }

        private Task RequireViewAsync(string code, string reportTitle) =>
            _authorization.RequireCurrentUserPermissionAsync(
                code, p => p.CanView, $"ليس لديك صلاحية عرض تقرير «{reportTitle}».");

        /// <summary>تحقق مرن للوحات التي تجمع أرقامًا من تقارير متعددة.</summary>
        private Task<bool> HasViewAsync(string code) =>
            _authorization.HasCurrentUserPermissionAsync(code, p => p.CanView);

        private async Task<List<T>> QueryAsync<T>(string sql, object parameters)
        {
            using var connection = CreateConnection();
            var result = await connection.QueryAsync<T>(sql, parameters);
            return result.ToList();
        }

        private static ReportTable Table(
            string title, ReportFilter filter, string? note,
            List<ReportColumn> columns, List<object?[]> rows,
            object?[]? totals = null, List<ReportSummaryCard>? summary = null,
            string? subtitle = null, string? filterText = null) => new()
            {
                Title = title,
                Subtitle = subtitle,
                PeriodText = filter.PeriodText,
                FilterText = filterText,
                Note = note,
                Columns = columns,
                Rows = rows,
                Totals = totals,
                Summary = summary ?? new List<ReportSummaryCard>()
            };

        private static string AccountTypeName(int type) => type switch
        {
            1 => "أصول",
            2 => "التزامات",
            3 => "حقوق ملكية",
            4 => "إيرادات",
            5 => "تكلفة",
            6 => "مصروفات",
            _ => "أخرى"
        };
    }
}
