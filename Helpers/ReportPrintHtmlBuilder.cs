using System.Net;
using System.Text;
using YKCoatings.Models;

namespace YKCoatings.Helpers
{
    /// <summary>
    /// يبني HTML طباعة التقرير من تعريف الأعمدة والصفوف نفسه المعروض على الشاشة.
    /// غلاف الشركة (الشعار والاسم والتذييل) يُحقن تلقائيًا من printHtml القائم،
    /// فلا يكرره التقرير هنا.
    /// </summary>
    public static class ReportPrintHtmlBuilder
    {
        private static string E(object? value) => WebUtility.HtmlEncode(value?.ToString() ?? "");

        public static string Build(ReportTable table, string? userName)
        {
            var sb = new StringBuilder();
            sb.Append("<!doctype html><html dir=\"rtl\" lang=\"ar\"><head><meta charset=\"utf-8\" />");
            sb.Append($"<title>{E(table.Title)}</title>");
            sb.Append("<style>");
            sb.Append("body{font-family:'Tajawal','Segoe UI',Tahoma,sans-serif;color:#111827;margin:18px;font-size:12px}");
            sb.Append("h1{font-size:18px;margin:0 0 2px;color:#0A0F1E}");
            sb.Append(".sub{color:#6b7280;font-size:11px;margin:0 0 4px}");
            sb.Append(".meta{display:flex;gap:16px;flex-wrap:wrap;color:#374151;font-size:11px;margin:6px 0 10px;padding:6px 10px;background:#f8f6f0;border:1px solid #e8e2d0;border-radius:8px}");
            sb.Append(".cards{display:flex;gap:8px;flex-wrap:wrap;margin:0 0 10px}");
            sb.Append(".card{border:1px solid #e8e2d0;border-radius:8px;padding:6px 12px;background:#fcfaf6;min-width:120px}");
            sb.Append(".card .l{color:#6b7280;font-size:10px}.card .v{font-weight:800;font-size:14px;color:#0A0F1E}");
            sb.Append("table{width:100%;border-collapse:collapse}");
            sb.Append("th{background:#0A0F1E;color:#F5E6C8;padding:6px 8px;font-size:11px;text-align:right;border:1px solid #0A0F1E}");
            sb.Append("td{padding:5px 8px;border:1px solid #e5e7eb;font-size:11.5px}");
            sb.Append("tr:nth-child(even) td{background:#fafaf7}");
            sb.Append("td.num,th.num{text-align:left;direction:ltr;font-variant-numeric:tabular-nums}");
            sb.Append("td.neg{color:#dc2626;font-weight:700}");
            sb.Append("tr.totals td{background:#070B14;color:#F5E6C8;font-weight:800;border-color:#070B14}");
            sb.Append(".note{margin-top:10px;color:#6b7280;font-size:10.5px;border-top:1px dashed #d1d5db;padding-top:6px}");
            sb.Append(".empty{text-align:center;color:#6b7280;padding:22px}");
            sb.Append("@media print{body{margin:8px}thead{display:table-header-group}tr{page-break-inside:avoid}}");
            sb.Append("</style></head><body>");

            sb.Append($"<h1>{E(table.Title)}</h1>");
            if (!string.IsNullOrWhiteSpace(table.Subtitle))
                sb.Append($"<p class=\"sub\">{E(table.Subtitle)}</p>");

            sb.Append("<div class=\"meta\">");
            if (!string.IsNullOrWhiteSpace(table.PeriodText))
                sb.Append($"<span>{E(table.PeriodText)}</span>");
            if (!string.IsNullOrWhiteSpace(table.FilterText))
                sb.Append($"<span>{E(table.FilterText)}</span>");
            sb.Append($"<span>عدد الصفوف: {table.Rows.Count}</span>");
            sb.Append($"<span>طُبع في: {DateTime.Now:yyyy-MM-dd HH:mm}</span>");
            if (!string.IsNullOrWhiteSpace(userName))
                sb.Append($"<span>المستخدم: {E(userName)}</span>");
            sb.Append("</div>");

            if (table.Summary.Count > 0)
            {
                sb.Append("<div class=\"cards\">");
                foreach (var card in table.Summary)
                {
                    sb.Append("<div class=\"card\">");
                    sb.Append($"<div class=\"l\">{E(card.Label)}</div>");
                    sb.Append($"<div class=\"v\">{E(ReportFormat.Value(card.Value, card.Kind))}</div>");
                    if (!string.IsNullOrWhiteSpace(card.Hint))
                        sb.Append($"<div class=\"l\">{E(card.Hint)}</div>");
                    sb.Append("</div>");
                }
                sb.Append("</div>");
            }

            sb.Append("<table><thead><tr>");
            sb.Append("<th class=\"num\">#</th>");
            foreach (var col in table.Columns)
                sb.Append($"<th class=\"{(col.IsNumeric ? "num" : "")}\">{E(col.Title)}</th>");
            sb.Append("</tr></thead><tbody>");

            if (table.Rows.Count == 0)
            {
                sb.Append($"<tr><td class=\"empty\" colspan=\"{table.Columns.Count + 1}\">لا توجد بيانات في الفترة والفلاتر المختارة</td></tr>");
            }
            else
            {
                var n = 0;
                foreach (var row in table.Rows)
                {
                    n++;
                    sb.Append($"<tr><td class=\"num\">{n}</td>");
                    for (var i = 0; i < table.Columns.Count; i++)
                    {
                        var col = table.Columns[i];
                        var value = i < row.Length ? row[i] : null;
                        var cls = (col.IsNumeric ? "num" : "") + (ReportFormat.IsNegative(value, col.Kind) ? " neg" : "");
                        sb.Append($"<td class=\"{cls.Trim()}\">{E(ReportFormat.Value(value, col.Kind))}</td>");
                    }
                    sb.Append("</tr>");
                }
            }

            if (table.Totals is not null)
            {
                sb.Append("<tr class=\"totals\"><td></td>");
                for (var i = 0; i < table.Columns.Count; i++)
                {
                    var col = table.Columns[i];
                    var value = i < table.Totals.Length ? table.Totals[i] : null;
                    sb.Append($"<td class=\"{(col.IsNumeric ? "num" : "")}\">{(value is null ? "" : E(ReportFormat.Value(value, col.Kind)))}</td>");
                }
                sb.Append("</tr>");
            }

            sb.Append("</tbody></table>");

            if (!string.IsNullOrWhiteSpace(table.Note))
                sb.Append($"<div class=\"note\">{E(table.Note)}</div>");

            sb.Append("</body></html>");
            return sb.ToString();
        }
    }
}
