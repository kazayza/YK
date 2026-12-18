using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace YKCoatings.Helpers
{
    /// <summary>
    /// عرض إجابات المساعد: تحويل Markdown بسيط وآمن إلى HTML.
    /// يُهرَّب النص كاملًا أولًا فلا يمر أي HTML خام من النموذج، ثم تُطبق
    /// العناوين والعريض والقوائم والجداول على النص المهرَّب.
    /// </summary>
    public static class AiMarkdown
    {
        public static string ToHtml(string? markdown)
        {
            if (string.IsNullOrWhiteSpace(markdown)) return string.Empty;
            var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var html = new StringBuilder();
            var i = 0;
            while (i < lines.Length)
            {
                var line = lines[i].Trim();
                if (line.Length == 0) { i++; continue; }

                // جدول: سطر يبدأ وينتهي بـ | ويليه سطر فاصل |---|
                if (IsTableRow(line) && i + 1 < lines.Length && IsTableSeparator(lines[i + 1].Trim()))
                {
                    var header = SplitRow(line);
                    i += 2;
                    var rows = new List<string[]>();
                    while (i < lines.Length && IsTableRow(lines[i].Trim()))
                    {
                        rows.Add(SplitRow(lines[i].Trim()));
                        i++;
                    }
                    html.Append("<div class=\"ai-md-table-wrap\"><table class=\"ai-md-table\"><thead><tr>");
                    foreach (var cell in header) html.Append("<th>").Append(Inline(cell)).Append("</th>");
                    html.Append("</tr></thead><tbody>");
                    foreach (var row in rows)
                    {
                        html.Append("<tr>");
                        for (var c = 0; c < header.Length; c++)
                            html.Append("<td>").Append(Inline(c < row.Length ? row[c] : string.Empty)).Append("</td>");
                        html.Append("</tr>");
                    }
                    html.Append("</tbody></table></div>");
                    continue;
                }

                var heading = Regex.Match(line, @"^(#{1,4})\s+(.*)$");
                if (heading.Success)
                {
                    var level = Math.Min(heading.Groups[1].Value.Length + 2, 6);
                    html.Append($"<h{level} class=\"ai-md-h\">").Append(Inline(heading.Groups[2].Value))
                        .Append($"</h{level}>");
                    i++;
                    continue;
                }

                if (Regex.IsMatch(line, @"^([-*_])(\s*\1){2,}$"))
                {
                    html.Append("<hr class=\"ai-md-hr\" />");
                    i++;
                    continue;
                }

                if (IsBullet(line))
                {
                    html.Append("<ul class=\"ai-md-list\">");
                    while (i < lines.Length && IsBullet(lines[i].Trim()))
                    {
                        html.Append("<li>").Append(Inline(StripBullet(lines[i].Trim()))).Append("</li>");
                        i++;
                    }
                    html.Append("</ul>");
                    continue;
                }

                if (IsNumbered(line))
                {
                    html.Append("<ol class=\"ai-md-list\">");
                    while (i < lines.Length && IsNumbered(lines[i].Trim()))
                    {
                        html.Append("<li>").Append(Inline(StripNumbered(lines[i].Trim()))).Append("</li>");
                        i++;
                    }
                    html.Append("</ol>");
                    continue;
                }

                // فقرة: أسطر متتالية حتى سطر فارغ أو بداية عنصر آخر
                var paragraph = new List<string>();
                while (i < lines.Length)
                {
                    var current = lines[i].Trim();
                    if (current.Length == 0 || IsBullet(current) || IsNumbered(current)
                        || Regex.IsMatch(current, @"^#{1,4}\s")
                        || (IsTableRow(current) && i + 1 < lines.Length
                            && IsTableSeparator(lines[i + 1].Trim())))
                        break;
                    paragraph.Add(Inline(current));
                    i++;
                }
                html.Append("<p class=\"ai-md-p\">").Append(string.Join("<br />", paragraph)).Append("</p>");
            }
            return html.ToString();
        }

        private static bool IsTableRow(string line) =>
            line.Length > 1 && line.StartsWith('|') && line.EndsWith('|');

        private static bool IsTableSeparator(string line) =>
            IsTableRow(line) && line.All(c => c is '|' or '-' or ':' or ' ') && line.Contains('-');

        private static string[] SplitRow(string line) =>
            line.Trim('|').Split('|').Select(c => c.Trim()).ToArray();

        private static bool IsBullet(string line) => Regex.IsMatch(line, @"^[-*•]\s+");
        private static string StripBullet(string line) => Regex.Replace(line, @"^[-*•]\s+", string.Empty);
        private static bool IsNumbered(string line) => Regex.IsMatch(line, @"^\d+[.)]\s+");
        private static string StripNumbered(string line) => Regex.Replace(line, @"^\d+[.)]\s+", string.Empty);

        /// <summary>تنسيق داخل السطر بعد التهريب: عريض ومائل وكود.</summary>
        private static string Inline(string text)
        {
            var escaped = WebUtility.HtmlEncode(text.Trim());
            escaped = Regex.Replace(escaped, @"\*\*(.+?)\*\*", "<strong>$1</strong>");
            escaped = Regex.Replace(escaped, @"__(.+?)__", "<strong>$1</strong>");
            escaped = Regex.Replace(escaped, @"(?<!\*)\*([^*\n]+?)\*(?!\*)", "<em>$1</em>");
            escaped = Regex.Replace(escaped, @"`([^`\n]+?)`", "<code>$1</code>");
            return escaped;
        }
    }
}
