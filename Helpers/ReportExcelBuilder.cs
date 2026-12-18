using ClosedXML.Excel;
using YKCoatings.Models;

namespace YKCoatings.Helpers
{
    /// <summary>
    /// يبني ملف Excel من تعريف الأعمدة والصفوف نفسه المعروض على الشاشة:
    /// ورقة RTL، أرقام حقيقية بتنسيق، عنوان وفترة وإجماليات وملحوظة منهجية.
    /// </summary>
    public static class ReportExcelBuilder
    {
        public static byte[] Build(ReportTable table, string? userName)
        {
            using var wb = new XLWorkbook();
            var sheetName = table.Title.Length > 28 ? table.Title[..28] : table.Title;
            var ws = wb.Worksheets.Add(sheetName);
            ws.RightToLeft = true;
            ws.Style.Font.FontName = "Tajawal";
            ws.Style.Font.FontSize = 11;

            var colCount = Math.Max(table.Columns.Count + 1, 2);
            var row = 1;

            ws.Cell(row, 1).Value = table.Title;
            ws.Range(row, 1, row, colCount).Merge();
            ws.Cell(row, 1).Style.Font.Bold = true;
            ws.Cell(row, 1).Style.Font.FontSize = 15;
            ws.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml("#0A0F1E");
            row++;

            var meta = new List<string>();
            if (!string.IsNullOrWhiteSpace(table.Subtitle)) meta.Add(table.Subtitle!);
            if (!string.IsNullOrWhiteSpace(table.PeriodText)) meta.Add(table.PeriodText!);
            if (!string.IsNullOrWhiteSpace(table.FilterText)) meta.Add(table.FilterText!);
            meta.Add($"عدد الصفوف: {table.Rows.Count}");
            meta.Add($"صُدّر في: {DateTime.Now:yyyy-MM-dd HH:mm}");
            if (!string.IsNullOrWhiteSpace(userName)) meta.Add($"المستخدم: {userName}");
            ws.Cell(row, 1).Value = string.Join("  |  ", meta);
            ws.Range(row, 1, row, colCount).Merge();
            ws.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml("#6b7280");
            ws.Cell(row, 1).Style.Font.FontSize = 10;
            row++;

            if (table.Summary.Count > 0)
            {
                ws.Cell(row, 1).Value = string.Join("  |  ",
                    table.Summary.Select(c => $"{c.Label}: {ReportFormat.Value(c.Value, c.Kind)}"));
                ws.Range(row, 1, row, colCount).Merge();
                ws.Cell(row, 1).Style.Font.Bold = true;
                ws.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml("#9C7C2E");
                row++;
            }

            row++; // سطر فاصل
            var headerRow = row;
            var headers = new[] { "#" }.Concat(table.Columns.Select(c => c.Title)).ToArray();
            for (var i = 0; i < headers.Length; i++)
            {
                var cell = ws.Cell(headerRow, i + 1);
                cell.Value = headers[i];
                cell.Style.Font.Bold = true;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#0A0F1E");
                cell.Style.Font.FontColor = XLColor.FromHtml("#F5E6C8");
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            }
            row++;

            var n = 0;
            foreach (var dataRow in table.Rows)
            {
                n++;
                ws.Cell(row, 1).Value = n;
                for (var i = 0; i < table.Columns.Count; i++)
                {
                    var col = table.Columns[i];
                    var value = i < dataRow.Length ? dataRow[i] : null;
                    SetCell(ws.Cell(row, i + 2), value, col.Kind);
                }
                if (n % 2 == 0)
                    ws.Range(row, 1, row, colCount).Style.Fill.BackgroundColor = XLColor.FromHtml("#fafaf7");
                row++;
            }

            if (table.Totals is not null)
            {
                for (var i = 0; i < table.Columns.Count; i++)
                {
                    var col = table.Columns[i];
                    var value = i < table.Totals.Length ? table.Totals[i] : null;
                    if (value is not null)
                        SetCell(ws.Cell(row, i + 2), value, col.Kind);
                }
                var totalsRange = ws.Range(row, 1, row, colCount);
                totalsRange.Style.Font.Bold = true;
                totalsRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#070B14");
                totalsRange.Style.Font.FontColor = XLColor.FromHtml("#F5E6C8");
                row++;
            }

            if (!string.IsNullOrWhiteSpace(table.Note))
            {
                row++;
                ws.Cell(row, 1).Value = table.Note;
                ws.Range(row, 1, row, colCount).Merge();
                ws.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml("#6b7280");
                ws.Cell(row, 1).Style.Font.FontSize = 10;
                ws.Cell(row, 1).Style.Alignment.WrapText = true;
            }

            ws.Column(1).Width = 6;
            for (var i = 0; i < table.Columns.Count; i++)
            {
                var col = table.Columns[i];
                ws.Column(i + 2).Width = col.Width > 0 ? col.Width : col.Kind switch
                {
                    ReportColumnKind.Money => 16,
                    ReportColumnKind.Quantity => 14,
                    ReportColumnKind.Percent => 11,
                    ReportColumnKind.Integer => 11,
                    ReportColumnKind.Date => 13,
                    _ => 24
                };
            }

            ws.SheetView.FreezeRows(headerRow);
            if (table.Rows.Count > 0)
                ws.Range(headerRow, 1, headerRow + table.Rows.Count, colCount).SetAutoFilter();

            using var stream = new MemoryStream();
            wb.SaveAs(stream);
            return stream.ToArray();
        }

        private static void SetCell(IXLCell cell, object? value, ReportColumnKind kind)
        {
            if (value is null) return;
            switch (kind)
            {
                case ReportColumnKind.Money:
                    cell.Value = Convert.ToDecimal(value);
                    cell.Style.NumberFormat.Format = "#,##0.00";
                    break;
                case ReportColumnKind.Quantity:
                    cell.Value = Convert.ToDecimal(value);
                    cell.Style.NumberFormat.Format = "#,##0.###";
                    break;
                case ReportColumnKind.Percent:
                    cell.Value = Convert.ToDecimal(value) / 100m;
                    cell.Style.NumberFormat.Format = "0.0%";
                    break;
                case ReportColumnKind.Integer:
                    cell.Value = Convert.ToInt64(value);
                    cell.Style.NumberFormat.Format = "#,##0";
                    break;
                case ReportColumnKind.Date:
                    if (value is DateTime dt)
                    {
                        cell.Value = dt;
                        cell.Style.NumberFormat.Format = "yyyy-MM-dd";
                    }
                    else cell.Value = value.ToString();
                    break;
                default:
                    cell.Value = value.ToString();
                    break;
            }
        }
    }
}
