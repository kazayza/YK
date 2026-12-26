using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using YKCoatings.Models;

namespace YKCoatings.Services
{
    /// <summary>
    /// أدوات المساعد الذكي: استعلامات قراءة فقط مُعرّفة مسبقًا ومُعامَلة،
    /// كل أداة مربوطة بصلاحية عرض قائمة؛ الأداة التي لا يملكها المستخدم
    /// لا تُعرض على النموذج أصلًا، ويُعاد التحقق عند التنفيذ خادميًا.
    /// </summary>
    public sealed class AiToolsService : BaseDbService
    {
        private readonly ModuleAuthorizationService _authorization;
        private readonly PartyStatementService _statements;
        private readonly ReportService _reports;

        public AiToolsService(IConfiguration configuration, ModuleAuthorizationService authorization,
            PartyStatementService statements, ReportService reports)
            : base(configuration)
        {
            _authorization = authorization;
            _statements = statements;
            _reports = reports;
        }

        public sealed class ToolContext
        {
            public required HashSet<string> ViewCodes { get; init; }
            public bool Can(string code) => ViewCodes.Contains(code);
            public bool CanSeeCost => Can("SCR_RPT_SALES_ITEM") || Can("SCR_RPT_BATCH_COST");
            // أزرار فتح الشاشات التي أنشأتها أداة open_screen في هذا السؤال.
            public List<AiNavigationAction> Actions { get; } = new();
        }

        public async Task<ToolContext> BuildContextAsync()
        {
            var codes = await _authorization.GetCurrentUserViewModuleCodesAsync();
            return new ToolContext { ViewCodes = codes };
        }

        private sealed record ToolDef(string Name, string Description, string[] RequiredAnyOf,
            (string Name, string Type, string Description, bool Required)[] Parameters);

        private static readonly ToolDef[] AllTools =
        {
            new("customer_balance", "رصيد عميل وحد ائتمانه وآخر فاتورة وآخر سند قبض. ابحث بالاسم أو الكود.",
                new[] { "SCR_CUSTOMERS" },
                new[] { ("search", "string", "اسم العميل أو كوده أو جزء منه", true) }),
            new("supplier_balance", "رصيد مورد وحد ائتمانه وآخر فاتورة شراء وآخر سند صرف. ابحث بالاسم أو الكود.",
                new[] { "SCR_SUPPLIERS" },
                new[] { ("search", "string", "اسم المورد أو كوده أو جزء منه", true) }),
            new("item_stock", "مخزون صنف في كل مخزن ووحدته وحد إعادة الطلب. ابحث بالاسم أو الكود.",
                new[] { "SCR_ITEMS" },
                new[] { ("search", "string", "اسم الصنف أو كوده أو جزء منه", true) }),
            new("low_stock", "الأصناف التي بلغت حدها المعتمد أو دونه (الحد المعتمد هو الأكبر من حد إعادة الطلب والحد الأدنى، والكمية هي المتاحة بعد المحجوز، كتقرير تحت حد الطلب)، مرتبة بالأشد نقصًا.",
                new[] { "SCR_RPT_REORDER" },
                new[] { ("limit", "integer", "عدد الأصناف المطلوب (الحد الأقصى 20)", false) }),
            new("pending_documents", "المستندات بانتظار الاعتماد: عددها وأقدمها، بحسب ما يملكه المستخدم من صلاحيات.",
                new[] { "SCR_RPT_SALES_OPEN", "SCR_RPT_PO_OPEN", "SCR_RPT_PR_OPEN", "SCR_RPT_PROD_ORDERS", "SCR_RPT_MAT_ISSUE" },
                Array.Empty<(string, string, string, bool)>()),
            new("period_summary", "ملخص فترة: صافي المبيعات وصافي المشتريات وكمية الإنتاج الجيد (المعتمد فقط، بالعملة المحلية). الافتراضي الشهر الحالي.",
                new[] { "SCR_RPT_SALES_CUST", "SCR_RPT_PUR_SUP", "SCR_RPT_PROD_OUTPUT" },
                new[]
                {
                    ("from_date", "string", "بداية الفترة بصيغة yyyy-MM-dd (اختياري)", false),
                    ("to_date", "string", "نهاية الفترة بصيغة yyyy-MM-dd (اختياري)", false)
                }),
            new("aging_summary", "إجماليات أعمار ذمم العملاء أو الموردين: غير مستحق، 1-30، 31-60، 61-90، أكثر من 90 يومًا.",
                new[] { "SCR_RPT_CUST_AGING", "SCR_RPT_SUP_AGING" },
                new[] { ("party", "string", "customer للعملاء أو supplier للموردين أو both لكليهما", false) }),
            new("recent_documents_general", "أحدث المستندات المسجلة في النظام عمومًا: فواتير مبيعات وشراء وسندات قبض وصرف وأوامر إنتاج، المقدمة للاعتماد والمعتمدة، الأحدث أولًا. استخدمها عند السؤال عن أحدث المستندات دون اسم طرف.",
                new[] { "SCR_SINV", "SCR_PINV", "SCR_RECV", "SCR_PAYV", "SCR_PRODORD" },
                new[] { ("limit", "integer", "عدد المستندات المطلوب (الحد الأقصى 20)", false) }),
            new("party_statement_summary", "ملخص كشف حساب عميل أو مورد: رصيد أول المدة وإجمالي المدين والدائن والرصيد الختامي والمتأخر وأعمار الذمة وآخر عشر حركات. استخدمها عند السؤال عن كشف حساب طرف بعينه.",
                new[] { "SCR_RPT_CUST_STATEMENT", "SCR_RPT_SUP_STATEMENT" },
                new[]
                {
                    ("party_type", "string", "customer أو supplier", true),
                    ("search", "string", "اسم الطرف أو كوده أو جزء منه", true),
                    ("from_date", "string", "بداية الفترة بصيغة yyyy-MM-dd (اختياري، الافتراضي كل الفترة)", false),
                    ("to_date", "string", "نهاية الفترة بصيغة yyyy-MM-dd (اختياري)", false)
                }),
            new("pending_deliveries", "التسليمات المتبقية للعملاء على أوامر البيع المفتوحة: العميل والصنف والمتبقي والمتاح الآن وهل هو جاهز للتسليم أو متاح جزئيًا أو بانتظار مخزون. استخدمها عند السؤال عمن له تسليم متبقي أو باقي تسليم.",
                new[] { "SCR_RPT_PENDING_DELIVERY" },
                new[] { ("limit", "integer", "عدد السطور المطلوب (الحد الأقصى 20)", false) }),
            new("open_screen", "اقتراح زر يفتح شاشة في النظام للمستخدم عند طلبه فتح شاشة أو عند شرح كيفية عمل شيء فيها. screen_key من القائمة: customer_statement, supplier_statement, customers, suppliers, items, price_lists, boms, production_orders, material_issues, sales_invoices, purchase_invoices, stock, reports, executive_dashboard, kpi_dashboard, settings, assistant_settings, question_log, dashboard, pending_deliveries. مرّر party_name لشاشات كشف الحساب وبطاقات الأطراف، وdocument_number لفتح فاتورة أو سند برقمه.",
                new[] { "SCR_AI" },
                new[]
                {
                    ("screen_key", "string", "مفتاح الشاشة من القائمة المذكورة", true),
                    ("party_name", "string", "اسم العميل أو المورد أو جزء منه (اختياري)", false),
                    ("document_number", "string", "رقم فاتورة أو سند لفتحه مباشرة (اختياري)", false)
                }),
            new("recent_documents", "أحدث فواتير وسندات عميل أو مورد بعينه.",
                new[] { "SCR_CUSTOMERS", "SCR_SUPPLIERS" },
                new[]
                {
                    ("party_type", "string", "customer أو supplier", true),
                    ("search", "string", "اسم الطرف أو كوده أو جزء منه", true)
                }),
        };

        private static bool Allowed(ToolDef tool, ToolContext ctx) =>
            tool.RequiredAnyOf.Any(ctx.Can);

        /// <summary>تعريفات الأدوات المسموحة لهذا المستخدم بصيغة OpenAI tools.</summary>
        public JsonArray BuildToolDefinitions(ToolContext ctx)
        {
            var tools = new JsonArray();
            foreach (var tool in AllTools.Where(t => Allowed(t, ctx)))
            {
                var properties = new JsonObject();
                var required = new JsonArray();
                foreach (var p in tool.Parameters)
                {
                    properties[p.Name] = new JsonObject
                    {
                        ["type"] = p.Type,
                        ["description"] = p.Description
                    };
                    if (p.Required) required.Add(p.Name);
                }
                var parameters = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = properties
                };
                // required فارغة قد ترفضها بعض واجهات الأدوات؛ تُحذف عند غياب الإلزامي.
                if (required.Count > 0) parameters["required"] = required;
                tools.Add(new JsonObject
                {
                    ["type"] = "function",
                    ["function"] = new JsonObject
                    {
                        ["name"] = tool.Name,
                        ["description"] = tool.Description,
                        ["parameters"] = parameters
                    }
                });
            }
            return tools;
        }

        public async Task<string> ExecuteAsync(string name, string argumentsJson, ToolContext ctx)
        {
            var tool = AllTools.FirstOrDefault(t => t.Name == name);
            if (tool is null || !Allowed(tool, ctx))
                return Error("هذه الأداة غير متاحة لهذا المستخدم.");

            JsonObject args;
            try { args = JsonNode.Parse(argumentsJson) as JsonObject ?? new JsonObject(); }
            catch { args = new JsonObject(); }

            try
            {
                var result = name switch
                {
                    "customer_balance" => await CustomerBalanceAsync(Str(args, "search")),
                    "supplier_balance" => await SupplierBalanceAsync(Str(args, "search")),
                    "item_stock" => await ItemStockAsync(Str(args, "search"), ctx.CanSeeCost),
                    "low_stock" => await LowStockAsync(Int(args, "limit", 10)),
                    "pending_documents" => await PendingDocumentsAsync(ctx),
                    "period_summary" => await PeriodSummaryAsync(Str(args, "from_date"), Str(args, "to_date"), ctx),
                    "aging_summary" => await AgingSummaryAsync(Str(args, "party"), ctx),
                    "recent_documents_general" => await RecentDocumentsGeneralAsync(Int(args, "limit", 20), ctx),
                    "party_statement_summary" => await PartyStatementSummaryAsync(
                        Str(args, "party_type"), Str(args, "search"),
                        Str(args, "from_date"), Str(args, "to_date"), ctx),
                    "pending_deliveries" => await PendingDeliveriesAsync(Int(args, "limit", 20)),
                    "open_screen" => await OpenScreenAsync(
                        Str(args, "screen_key"), Str(args, "party_name"), Str(args, "document_number"), ctx),
                    "recent_documents" => await RecentDocumentsAsync(Str(args, "party_type"), Str(args, "search"), ctx),
                    _ => Error("أداة غير معروفة.")
                };
                return result;
            }
            catch (Exception)
            {
                return Error("تعذر تنفيذ الاستعلام حاليًا.");
            }
        }

        private static string Error(string message) =>
            new JsonObject { ["error"] = message }.ToJsonString();

        private static string Str(JsonObject args, string key) =>
            args[key]?.GetValue<string>()?.Trim() ?? string.Empty;

        private static int Int(JsonObject args, string key, int fallback)
        {
            try { return args[key]?.GetValue<int>() ?? fallback; }
            catch { return fallback; }
        }

        private static string Like(string search) =>
            "%" + search.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%";

        private static JsonValue Num(decimal value) => JsonValue.Create(value);
        private static string Date(DateTime? value) => value?.ToString("yyyy-MM-dd") ?? string.Empty;

        // ===== أرصدة الأطراف =====

        private sealed class PartyRow
        {
            public int Id { get; set; }
            public string Code { get; set; } = string.Empty;
            public string Name { get; set; } = string.Empty;
            public decimal CurrentBalance { get; set; }
            public decimal CreditLimit { get; set; }
            public decimal OpeningBalance { get; set; }
            public string? LastInvoiceNumber { get; set; }
            public DateTime? LastInvoiceDate { get; set; }
            public decimal? LastInvoiceTotal { get; set; }
            public string? LastVoucherNumber { get; set; }
            public DateTime? LastVoucherDate { get; set; }
            public decimal? LastVoucherAmount { get; set; }
        }

        private async Task<string> CustomerBalanceAsync(string search)
        {
            if (string.IsNullOrWhiteSpace(search)) return Error("يلزم اسم العميل أو كوده.");
            using var connection = CreateConnection();
            var rows = (await connection.QueryAsync<PartyRow>(@"
SELECT TOP 5 c.CustomerID AS Id, c.CustomerCode AS Code, c.CustomerNameAr AS Name,
       c.CurrentBalance, c.CreditLimit, c.OpeningBalance,
       li.InvoiceNumber AS LastInvoiceNumber, li.InvoiceDate AS LastInvoiceDate, li.TotalAmount AS LastInvoiceTotal,
       lv.ReceiptNumber AS LastVoucherNumber, lv.ReceiptDate AS LastVoucherDate, lv.Amount AS LastVoucherAmount
FROM dbo.Customers c
OUTER APPLY (SELECT TOP 1 InvoiceNumber, InvoiceDate, TotalAmount FROM dbo.SalesInvoices
             WHERE CustomerID=c.CustomerID AND InvoiceStatus IN (3,4,5)
             ORDER BY InvoiceDate DESC, InvoiceID DESC) li
OUTER APPLY (SELECT TOP 1 ReceiptNumber, ReceiptDate, Amount FROM dbo.ReceiptVouchers
             WHERE EntityType=1 AND EntityID=c.CustomerID AND ReceiptStatus=2
             ORDER BY ReceiptDate DESC, ReceiptID DESC) lv
WHERE c.IsActive=1 AND (c.CustomerCode LIKE @Like OR c.CustomerNameAr LIKE @Like OR c.CustomerNameEn LIKE @Like)
ORDER BY c.CustomerNameAr", new { Like = Like(search) })).ToList();
            return PartyResult(rows, "عميل", "آخر فاتورة مبيعات معتمدة", "آخر سند قبض معتمد");
        }

        private async Task<string> SupplierBalanceAsync(string search)
        {
            if (string.IsNullOrWhiteSpace(search)) return Error("يلزم اسم المورد أو كوده.");
            using var connection = CreateConnection();
            var rows = (await connection.QueryAsync<PartyRow>(@"
SELECT TOP 5 s.SupplierID AS Id, s.SupplierCode AS Code, s.SupplierNameAr AS Name,
       s.CurrentBalance, s.CreditLimit, s.OpeningBalance,
       li.InvoiceNumber AS LastInvoiceNumber, li.InvoiceDate AS LastInvoiceDate, li.TotalAmount AS LastInvoiceTotal,
       lv.PaymentNumber AS LastVoucherNumber, lv.PaymentDate AS LastVoucherDate, lv.Amount AS LastVoucherAmount
FROM dbo.Suppliers s
OUTER APPLY (SELECT TOP 1 InvoiceNumber, InvoiceDate, TotalAmount FROM dbo.PurchaseInvoices
             WHERE SupplierID=s.SupplierID AND InvoiceStatus IN (3,4,5,6)
             ORDER BY InvoiceDate DESC, InvoiceID DESC) li
OUTER APPLY (SELECT TOP 1 PaymentNumber, PaymentDate, Amount FROM dbo.PaymentVouchers
             WHERE EntityType=1 AND EntityID=s.SupplierID AND PaymentStatus=2
             ORDER BY PaymentDate DESC, PaymentID DESC) lv
WHERE s.IsActive=1 AND (s.SupplierCode LIKE @Like OR s.SupplierNameAr LIKE @Like OR s.SupplierNameEn LIKE @Like)
ORDER BY s.SupplierNameAr", new { Like = Like(search) })).ToList();
            return PartyResult(rows, "مورد", "آخر فاتورة شراء معتمدة", "آخر سند صرف معتمد");
        }

        private static string PartyResult(List<PartyRow> rows, string partyLabel,
            string invoiceLabel, string voucherLabel)
        {
            var matches = new JsonArray();
            foreach (var r in rows)
            {
                var item = new JsonObject
                {
                    ["الكود"] = r.Code,
                    ["الاسم"] = r.Name,
                    ["الرصيد الحالي"] = Num(r.CurrentBalance),
                    ["حد الائتمان"] = Num(r.CreditLimit),
                    ["الرصيد الافتتاحي المسجل"] = Num(r.OpeningBalance)
                };
                if (r.LastInvoiceNumber is not null)
                    item[invoiceLabel] = new JsonObject
                    {
                        ["الرقم"] = r.LastInvoiceNumber,
                        ["التاريخ"] = Date(r.LastInvoiceDate),
                        ["الإجمالي"] = Num(r.LastInvoiceTotal ?? 0)
                    };
                if (r.LastVoucherNumber is not null)
                    item[voucherLabel] = new JsonObject
                    {
                        ["الرقم"] = r.LastVoucherNumber,
                        ["التاريخ"] = Date(r.LastVoucherDate),
                        ["المبلغ"] = Num(r.LastVoucherAmount ?? 0)
                    };
                matches.Add(item);
            }
            return new JsonObject
            {
                ["نوع الطرف"] = partyLabel,
                ["عدد النتائج"] = rows.Count,
                ["النتائج"] = matches,
                ["ملحوظة"] = rows.Count == 0
                    ? "لا يوجد طرف مطابق لهذا البحث."
                    : "الرصيد كما في أرصدة النظام الحالية."
            }.ToJsonString();
        }

        // ===== المخزون =====

        private sealed class ItemStockRow
        {
            public string ItemCode { get; set; } = string.Empty;
            public string ItemName { get; set; } = string.Empty;
            public string UnitName { get; set; } = string.Empty;
            public decimal ReorderLevel { get; set; }
            public decimal AverageCost { get; set; }
            public decimal LastPurchasePrice { get; set; }
            public string? WarehouseName { get; set; }
            public decimal CurrentQty { get; set; }
        }

        private async Task<string> ItemStockAsync(string search, bool canSeeCost)
        {
            if (string.IsNullOrWhiteSpace(search)) return Error("يلزم اسم الصنف أو كوده.");
            using var connection = CreateConnection();
            var rows = (await connection.QueryAsync<ItemStockRow>(@"
SELECT i.ItemCode, i.ItemNameAr AS ItemName, ISNULL(u.UnitNameAr,N'') AS UnitName,
       i.ReorderLevel, i.AverageCost, i.LastPurchasePrice,
       w.WarehouseNameAr AS WarehouseName, ISNULL(b.CurrentQty,0) AS CurrentQty
FROM dbo.Items i
LEFT JOIN dbo.Units u ON u.UnitID=i.PrimaryUnitID
LEFT JOIN dbo.InventoryBalance b ON b.ItemID=i.ItemID
LEFT JOIN dbo.Warehouses w ON w.WarehouseID=b.WarehouseID
WHERE i.IsActive=1 AND i.ItemID IN (
    SELECT TOP 5 ItemID FROM dbo.Items
    WHERE IsActive=1 AND (ItemCode LIKE @Like OR ItemNameAr LIKE @Like OR ItemNameEn LIKE @Like OR Barcode LIKE @Like)
    ORDER BY ItemNameAr)
ORDER BY i.ItemNameAr, w.WarehouseNameAr", new { Like = Like(search) })).ToList();

            var items = new JsonArray();
            foreach (var group in rows.GroupBy(r => r.ItemCode))
            {
                var first = group.First();
                var warehouses = new JsonArray();
                foreach (var r in group.Where(x => x.WarehouseName is not null))
                    warehouses.Add(new JsonObject
                    {
                        ["المخزن"] = r.WarehouseName,
                        ["الكمية"] = Num(r.CurrentQty)
                    });
                var item = new JsonObject
                {
                    ["الكود"] = first.ItemCode,
                    ["الاسم"] = first.ItemName,
                    ["الوحدة"] = first.UnitName,
                    ["إجمالي الكمية"] = Num(group.Sum(x => x.CurrentQty)),
                    ["حد إعادة الطلب"] = Num(first.ReorderLevel),
                    ["المخازن"] = warehouses
                };
                if (canSeeCost)
                {
                    item["متوسط التكلفة"] = Num(first.AverageCost);
                    item["آخر سعر شراء مسجل"] = Num(first.LastPurchasePrice);
                }
                items.Add(item);
            }
            return new JsonObject
            {
                ["عدد الأصناف"] = items.Count,
                ["الأصناف"] = items,
                ["ملحوظة"] = items.Count == 0 ? "لا يوجد صنف مطابق لهذا البحث." : "الكميات الحالية كما في أرصدة المخزون."
            }.ToJsonString();
        }

        private sealed class LowStockRow
        {
            public string ItemCode { get; set; } = string.Empty;
            public string ItemName { get; set; } = string.Empty;
            public string UnitName { get; set; } = string.Empty;
            public decimal ReorderLevel { get; set; }
            public decimal MinStockLevel { get; set; }
            public decimal Threshold { get; set; }
            public decimal AvailableQty { get; set; }
        }

        private async Task<string> LowStockAsync(int limit)
        {
            limit = Math.Clamp(limit, 1, 20);
            // تعريف تقرير «تحت حد الطلب» نفسه: الحد المعتمد = الأكبر من حد إعادة الطلب
            // والحد الأدنى، والكمية المتاحة = الحالي ناقص المحجوز عبر كل المخازن.
            const string threshold =
                "CASE WHEN ISNULL(i.ReorderLevel,0)>ISNULL(i.MinStockLevel,0) " +
                "THEN ISNULL(i.ReorderLevel,0) ELSE ISNULL(i.MinStockLevel,0) END";
            const string available = "ISNULL(b.CurrentQty,0)-ISNULL(b.ReservedQty,0)";
            const string fromWhere = @"
FROM dbo.Items i
LEFT JOIN dbo.Units u ON u.UnitID=i.PrimaryUnitID
LEFT JOIN (
    SELECT ItemID, SUM(ISNULL(CurrentQty,0)) AS CurrentQty,
           SUM(ISNULL(ReservedQty,0)) AS ReservedQty
    FROM dbo.InventoryBalance GROUP BY ItemID
) b ON b.ItemID=i.ItemID
WHERE i.IsActive=1
  AND (ISNULL(i.ReorderLevel,0)>0 OR ISNULL(i.MinStockLevel,0)>0)";
            using var connection = CreateConnection();
            var rows = (await connection.QueryAsync<LowStockRow>($@"
SELECT TOP (@Limit) i.ItemCode, i.ItemNameAr AS ItemName, ISNULL(u.UnitNameAr,N'') AS UnitName,
       ISNULL(i.ReorderLevel,0) AS ReorderLevel,
       ISNULL(i.MinStockLevel,0) AS MinStockLevel,
       {threshold} AS Threshold,
       {available} AS AvailableQty
{fromWhere}
  AND {available} <= {threshold}
ORDER BY ({threshold}) - ({available}) DESC, i.ItemNameAr",
                new { Limit = limit })).ToList();
            var total = await connection.ExecuteScalarAsync<int>($@"
SELECT COUNT(*) {fromWhere}
  AND {available} <= {threshold}");

            var items = new JsonArray();
            foreach (var r in rows)
                items.Add(new JsonObject
                {
                    ["الكود"] = r.ItemCode,
                    ["الاسم"] = r.ItemName,
                    ["الوحدة"] = r.UnitName,
                    ["الكمية المتاحة"] = Num(r.AvailableQty),
                    ["حد إعادة الطلب"] = Num(r.ReorderLevel),
                    ["الحد الأدنى"] = Num(r.MinStockLevel),
                    ["الحد المعتمد"] = Num(r.Threshold),
                    ["النقص عن الحد"] = Num(r.Threshold - r.AvailableQty)
                });
            return new JsonObject
            {
                ["إجمالي الأصناف تحت الحد"] = total,
                ["المعروض"] = items,
                ["ملحوظة"] = "الحد المعتمد هو الأكبر من حد إعادة الطلب والحد الأدنى، والكمية المتاحة بعد خصم المحجوز، كتقرير تحت حد الطلب ولوحة القيادة. الأصناف بلا حدود محددة لا تدخل هذا الاستعلام."
            }.ToJsonString();
        }

        // ===== مستندات معلقة وملخص فترة وأعمار ذمم وأحدث مستندات =====

        private sealed class PendingRow
        {
            public string DocType { get; set; } = string.Empty;
            public int Count { get; set; }
            public string? OldestNumber { get; set; }
            public DateTime? OldestDate { get; set; }
        }

        private async Task<string> PendingDocumentsAsync(ToolContext ctx)
        {
            var parts = new List<string>();
            if (ctx.Can("SCR_RPT_SALES_OPEN"))
            {
                parts.Add(@"SELECT N'فواتير مبيعات بانتظار الاعتماد' AS DocType, COUNT(*) AS Count,
                    (SELECT TOP 1 InvoiceNumber FROM dbo.SalesInvoices WHERE InvoiceStatus=2 ORDER BY InvoiceDate, InvoiceID) AS OldestNumber,
                    (SELECT TOP 1 InvoiceDate FROM dbo.SalesInvoices WHERE InvoiceStatus=2 ORDER BY InvoiceDate, InvoiceID) AS OldestDate
                    FROM dbo.SalesInvoices WHERE InvoiceStatus=2");
                parts.Add(@"SELECT N'عروض أسعار بانتظار الاعتماد', COUNT(*),
                    (SELECT TOP 1 QuotationNumber FROM dbo.SalesQuotations WHERE QuotationStatus=2 ORDER BY QuotationDate, QuotationID),
                    (SELECT TOP 1 QuotationDate FROM dbo.SalesQuotations WHERE QuotationStatus=2 ORDER BY QuotationDate, QuotationID)
                    FROM dbo.SalesQuotations WHERE QuotationStatus=2");
                parts.Add(@"SELECT N'أوامر بيع بانتظار الاعتماد', COUNT(*),
                    (SELECT TOP 1 SONumber FROM dbo.SalesOrders WHERE SOStatus=2 ORDER BY SODate, SalesOrderID),
                    (SELECT TOP 1 SODate FROM dbo.SalesOrders WHERE SOStatus=2 ORDER BY SODate, SalesOrderID)
                    FROM dbo.SalesOrders WHERE SOStatus=2");
            }
            if (ctx.Can("SCR_RPT_PO_OPEN"))
            {
                parts.Add(@"SELECT N'فواتير شراء مقدمة للاعتماد', COUNT(*),
                    (SELECT TOP 1 InvoiceNumber FROM dbo.PurchaseInvoices WHERE InvoiceStatus=2 ORDER BY InvoiceDate, InvoiceID),
                    (SELECT TOP 1 InvoiceDate FROM dbo.PurchaseInvoices WHERE InvoiceStatus=2 ORDER BY InvoiceDate, InvoiceID)
                    FROM dbo.PurchaseInvoices WHERE InvoiceStatus=2");
                parts.Add(@"SELECT N'أوامر شراء مقدمة للاعتماد', COUNT(*),
                    (SELECT TOP 1 PONumber FROM dbo.PurchaseOrders WHERE POStatus=2 ORDER BY PODate, PurchaseOrderID),
                    (SELECT TOP 1 PODate FROM dbo.PurchaseOrders WHERE POStatus=2 ORDER BY PODate, PurchaseOrderID)
                    FROM dbo.PurchaseOrders WHERE POStatus=2");
            }
            if (ctx.Can("SCR_RPT_PR_OPEN"))
                parts.Add(@"SELECT N'طلبات شراء مقدمة للاعتماد', COUNT(*),
                    (SELECT TOP 1 RequestNumber FROM dbo.PurchaseRequests WHERE RequestStatus=2 ORDER BY RequestDate, RequestID),
                    (SELECT TOP 1 RequestDate FROM dbo.PurchaseRequests WHERE RequestStatus=2 ORDER BY RequestDate, RequestID)
                    FROM dbo.PurchaseRequests WHERE RequestStatus=2");
            if (ctx.Can("SCR_RPT_PROD_ORDERS"))
                parts.Add(@"SELECT N'أوامر إنتاج مسودة لم تُعتمد', COUNT(*),
                    (SELECT TOP 1 OrderNumber FROM dbo.ProductionOrders WHERE OrderStatus=1 ORDER BY OrderDate, ProductionOrderID),
                    (SELECT TOP 1 OrderDate FROM dbo.ProductionOrders WHERE OrderStatus=1 ORDER BY OrderDate, ProductionOrderID)
                    FROM dbo.ProductionOrders WHERE OrderStatus=1");
            if (ctx.Can("SCR_RPT_MAT_ISSUE"))
                parts.Add(@"SELECT N'أذون صرف خامات مسودة لم تُعتمد', COUNT(*),
                    (SELECT TOP 1 IssueNumber FROM dbo.MaterialIssueNotes WHERE IssueStatus=1 ORDER BY IssueDate, IssueID),
                    (SELECT TOP 1 IssueDate FROM dbo.MaterialIssueNotes WHERE IssueStatus=1 ORDER BY IssueDate, IssueID)
                    FROM dbo.MaterialIssueNotes WHERE IssueStatus=1");

            if (parts.Count == 0) return Error("لا صلاحيات مستندات متاحة لهذا المستخدم.");
            using var connection = CreateConnection();
            var rows = (await connection.QueryAsync<PendingRow>(
                string.Join("\nUNION ALL\n", parts))).ToList();

            var items = new JsonArray();
            foreach (var r in rows)
            {
                var item = new JsonObject { ["النوع"] = r.DocType, ["العدد"] = r.Count };
                if (r.OldestNumber is not null)
                {
                    item["أقدم مستند"] = r.OldestNumber;
                    item["تاريخه"] = Date(r.OldestDate);
                }
                items.Add(item);
            }
            return new JsonObject
            {
                ["إجمالي المعلقة"] = rows.Sum(r => r.Count),
                ["التفاصيل"] = items
            }.ToJsonString();
        }

        private async Task<string> PeriodSummaryAsync(string fromText, string toText, ToolContext ctx)
        {
            var to = DateTime.TryParse(toText, out var parsedTo) ? parsedTo.Date : DateTime.Today;
            var from = DateTime.TryParse(fromText, out var parsedFrom)
                ? parsedFrom.Date : new DateTime(to.Year, to.Month, 1);
            if (from > to) return Error("بداية الفترة بعد نهايتها.");

            using var connection = CreateConnection();
            var result = new JsonObject
            {
                ["من"] = from.ToString("yyyy-MM-dd"),
                ["إلى"] = to.ToString("yyyy-MM-dd"),
                ["ملحوظة"] = "المستندات المعتمدة فقط، والمبالغ بالعملة المحلية، وصافي المبيعات والمشتريات بعد المرتجعات المعتمدة."
            };
            var parameters = new { From = from, To = to };

            if (ctx.Can("SCR_RPT_SALES_CUST"))
                result["صافي المبيعات"] = Num(await connection.ExecuteScalarAsync<decimal>(@"
SELECT (SELECT ISNULL(SUM(TotalAmount * CASE WHEN ISNULL(ExchangeRate,0)>0 THEN ExchangeRate ELSE 1 END),0)
          FROM dbo.SalesInvoices WHERE InvoiceStatus IN (3,4,5) AND InvoiceDate>=@From AND InvoiceDate<DATEADD(DAY,1,@To))
     - (SELECT ISNULL(SUM(TotalAmount),0) FROM dbo.SalesReturns
          WHERE ReturnStatus=3 AND ReturnDate>=@From AND ReturnDate<DATEADD(DAY,1,@To))", parameters));
            if (ctx.Can("SCR_RPT_PUR_SUP"))
                result["صافي المشتريات"] = Num(await connection.ExecuteScalarAsync<decimal>(@"
SELECT (SELECT ISNULL(SUM(TotalAmount * CASE WHEN ISNULL(ExchangeRate,0)>0 THEN ExchangeRate ELSE 1 END),0)
          FROM dbo.PurchaseInvoices WHERE InvoiceStatus IN (3,4,5,6) AND InvoiceDate>=@From AND InvoiceDate<DATEADD(DAY,1,@To))
     - (SELECT ISNULL(SUM(TotalAmount),0) FROM dbo.PurchaseReturns
          WHERE ReturnStatus=3 AND ReturnDate>=@From AND ReturnDate<DATEADD(DAY,1,@To))", parameters));
            if (ctx.Can("SCR_RPT_PROD_OUTPUT"))
            {
                result["كمية الإنتاج الجيد"] = Num(await connection.ExecuteScalarAsync<decimal>(@"
SELECT ISNULL(SUM(GoodQty),0) FROM dbo.ProductionBatches
WHERE BatchDate>=@From AND BatchDate<DATEADD(DAY,1,@To)", parameters));
                result["كمية الهالك والمرفوض"] = Num(await connection.ExecuteScalarAsync<decimal>(@"
SELECT ISNULL(SUM(WasteQty+RejectedQty),0) FROM dbo.ProductionBatches
WHERE BatchDate>=@From AND BatchDate<DATEADD(DAY,1,@To)", parameters));
            }
            return result.ToJsonString();
        }

        private sealed class AgingRow
        {
            public decimal NotDue { get; set; }
            public decimal Days1To30 { get; set; }
            public decimal Days31To60 { get; set; }
            public decimal Days61To90 { get; set; }
            public decimal Over90 { get; set; }
            public int InvoiceCount { get; set; }
        }

        private async Task<string> AgingSummaryAsync(string party, ToolContext ctx)
        {
            party = string.IsNullOrWhiteSpace(party) ? "both" : party.ToLowerInvariant();
            var result = new JsonObject
            {
                ["ملحوظة"] = "المتبقي من الفواتير المعتمدة غير المسددة، والاستحقاق من تاريخ الاستحقاق أو تاريخ الفاتورة عند غيابه؛ الرصيد الافتتاحي غير داخل في الفئات."
            };
            using var connection = CreateConnection();

            if ((party is "customer" or "both") && ctx.Can("SCR_RPT_CUST_AGING"))
                result["ذمم العملاء"] = await AgingForAsync(connection,
                    "dbo.SalesInvoices", "InvoiceStatus IN (3,4,5)");
            if ((party is "supplier" or "both") && ctx.Can("SCR_RPT_SUP_AGING"))
                result["ذمم الموردين"] = await AgingForAsync(connection,
                    "dbo.PurchaseInvoices", "InvoiceStatus IN (3,4,5,6)");
            if (result.Count <= 1) return Error("لا صلاحية أعمار ذمم متاحة لهذا الطرف.");
            return result.ToJsonString();
        }

        private static async Task<JsonObject> AgingForAsync(
            System.Data.IDbConnection connection, string table, string statusFilter)
        {
            // table/statusFilter قيم داخلية ثابتة لا تأتي من المستخدم.
            var row = await connection.QueryFirstAsync<AgingRow>($@"
SELECT
  ISNULL(SUM(CASE WHEN DATEDIFF(DAY, ISNULL(DueDate,InvoiceDate), CONVERT(date,GETDATE())) <= 0
                  THEN TotalAmount-PaidAmount ELSE 0 END),0) AS NotDue,
  ISNULL(SUM(CASE WHEN DATEDIFF(DAY, ISNULL(DueDate,InvoiceDate), CONVERT(date,GETDATE())) BETWEEN 1 AND 30
                  THEN TotalAmount-PaidAmount ELSE 0 END),0) AS Days1To30,
  ISNULL(SUM(CASE WHEN DATEDIFF(DAY, ISNULL(DueDate,InvoiceDate), CONVERT(date,GETDATE())) BETWEEN 31 AND 60
                  THEN TotalAmount-PaidAmount ELSE 0 END),0) AS Days31To60,
  ISNULL(SUM(CASE WHEN DATEDIFF(DAY, ISNULL(DueDate,InvoiceDate), CONVERT(date,GETDATE())) BETWEEN 61 AND 90
                  THEN TotalAmount-PaidAmount ELSE 0 END),0) AS Days61To90,
  ISNULL(SUM(CASE WHEN DATEDIFF(DAY, ISNULL(DueDate,InvoiceDate), CONVERT(date,GETDATE())) > 90
                  THEN TotalAmount-PaidAmount ELSE 0 END),0) AS Over90,
  COUNT(*) AS InvoiceCount
FROM {table}
WHERE {statusFilter} AND TotalAmount>PaidAmount");
            return new JsonObject
            {
                ["غير مستحق"] = Num(row.NotDue),
                ["متأخر 1-30 يومًا"] = Num(row.Days1To30),
                ["متأخر 31-60 يومًا"] = Num(row.Days31To60),
                ["متأخر 61-90 يومًا"] = Num(row.Days61To90),
                ["متأخر أكثر من 90 يومًا"] = Num(row.Over90),
                ["الإجمالي"] = Num(row.NotDue + row.Days1To30 + row.Days31To60 + row.Days61To90 + row.Over90),
                ["عدد الفواتير غير المسددة"] = row.InvoiceCount
            };
        }

        private sealed class RecentDocRow
        {
            public string DocType { get; set; } = string.Empty;
            public string Number { get; set; } = string.Empty;
            public DateTime DocDate { get; set; }
            public decimal Amount { get; set; }
            public decimal PaidAmount { get; set; }
        }

        private async Task<string> RecentDocumentsAsync(string partyType, string search, ToolContext ctx)
        {
            if (string.IsNullOrWhiteSpace(search)) return Error("يلزم اسم الطرف أو كوده.");
            var isCustomer = !string.Equals(partyType, "supplier", StringComparison.OrdinalIgnoreCase);
            if (isCustomer && !ctx.Can("SCR_CUSTOMERS")) return Error("لا صلاحية عملاء لهذا المستخدم.");
            if (!isCustomer && !ctx.Can("SCR_SUPPLIERS")) return Error("لا صلاحية موردين لهذا المستخدم.");

            using var connection = CreateConnection();
            int? partyId;
            string partyName;
            if (isCustomer)
            {
                var party = await connection.QueryFirstOrDefaultAsync<(int Id, string Name)>(@"
SELECT TOP 1 CustomerID AS Id, CustomerNameAr AS Name FROM dbo.Customers
WHERE IsActive=1 AND (CustomerCode LIKE @Like OR CustomerNameAr LIKE @Like OR CustomerNameEn LIKE @Like)
ORDER BY CustomerNameAr", new { Like = Like(search) });
                partyId = party.Id == 0 ? null : party.Id;
                partyName = party.Name ?? string.Empty;
            }
            else
            {
                var party = await connection.QueryFirstOrDefaultAsync<(int Id, string Name)>(@"
SELECT TOP 1 SupplierID AS Id, SupplierNameAr AS Name FROM dbo.Suppliers
WHERE IsActive=1 AND (SupplierCode LIKE @Like OR SupplierNameAr LIKE @Like OR SupplierNameEn LIKE @Like)
ORDER BY SupplierNameAr", new { Like = Like(search) });
                partyId = party.Id == 0 ? null : party.Id;
                partyName = party.Name ?? string.Empty;
            }
            if (partyId is null) return Error("لا يوجد طرف مطابق لهذا البحث.");

            var sql = isCustomer
                ? @"SELECT TOP 15 DocType, Number, DocDate, Amount, PaidAmount FROM (
                      SELECT N'فاتورة مبيعات' AS DocType, InvoiceNumber AS Number, InvoiceDate AS DocDate,
                             TotalAmount AS Amount, PaidAmount FROM dbo.SalesInvoices
                      WHERE CustomerID=@Id AND InvoiceStatus IN (3,4,5)
                      UNION ALL
                      SELECT N'سند قبض', ReceiptNumber, ReceiptDate, Amount, Amount FROM dbo.ReceiptVouchers
                      WHERE EntityType=1 AND EntityID=@Id AND ReceiptStatus=2
                    ) d ORDER BY DocDate DESC"
                : @"SELECT TOP 15 DocType, Number, DocDate, Amount, PaidAmount FROM (
                      SELECT N'فاتورة شراء' AS DocType, InvoiceNumber AS Number, InvoiceDate AS DocDate,
                             TotalAmount AS Amount, PaidAmount FROM dbo.PurchaseInvoices
                      WHERE SupplierID=@Id AND InvoiceStatus IN (3,4,5,6)
                      UNION ALL
                      SELECT N'سند صرف', PaymentNumber, PaymentDate, Amount, Amount FROM dbo.PaymentVouchers
                      WHERE EntityType=1 AND EntityID=@Id AND PaymentStatus=2
                    ) d ORDER BY DocDate DESC";
            var rows = (await connection.QueryAsync<RecentDocRow>(sql, new { Id = partyId.Value })).ToList();

            var docs = new JsonArray();
            foreach (var r in rows)
                docs.Add(new JsonObject
                {
                    ["النوع"] = r.DocType,
                    ["الرقم"] = r.Number,
                    ["التاريخ"] = Date(r.DocDate),
                    ["المبلغ"] = Num(r.Amount),
                    ["المسدد منه"] = Num(r.PaidAmount)
                });
            return new JsonObject
            {
                ["الطرف"] = partyName,
                ["أحدث المستندات المعتمدة"] = docs
            }.ToJsonString();
        }

        private sealed class RecentGeneralRow
        {
            public string DocType { get; set; } = string.Empty;
            public string Number { get; set; } = string.Empty;
            public DateTime DocDate { get; set; }
            public string Party { get; set; } = string.Empty;
            public decimal? Amount { get; set; }
            public string StatusName { get; set; } = string.Empty;
        }

        /// <summary>أحدث المستندات عمومًا، كل نوع بصلاحية عرضه وحدها؛ المقدم للاعتماد والمعتمد فقط.</summary>
        private async Task<string> RecentDocumentsGeneralAsync(int limit, ToolContext ctx)
        {
            limit = Math.Clamp(limit, 1, 20);
            var parts = new List<string>();
            if (ctx.Can("SCR_SINV"))
                parts.Add(@"SELECT N'فاتورة مبيعات' AS DocType, si.InvoiceNumber AS Number, si.InvoiceDate AS DocDate,
                    ISNULL(c.CustomerNameAr, N'') AS Party, CAST(si.TotalAmount AS DECIMAL(18,2)) AS Amount,
                    CASE si.InvoiceStatus WHEN 2 THEN N'بانتظار الاعتماد' WHEN 3 THEN N'معتمدة'
                        WHEN 4 THEN N'مدفوعة بالكامل' WHEN 5 THEN N'متأخرة' ELSE N'غير محدد' END AS StatusName
                    FROM dbo.SalesInvoices si
                    LEFT JOIN dbo.Customers c ON c.CustomerID = si.CustomerID
                    WHERE si.InvoiceStatus IN (2,3,4,5)");
            if (ctx.Can("SCR_PINV"))
                parts.Add(@"SELECT N'فاتورة شراء', pi.InvoiceNumber, pi.InvoiceDate,
                    ISNULL(s.SupplierNameAr, N''), CAST(pi.TotalAmount AS DECIMAL(18,2)),
                    CASE pi.InvoiceStatus WHEN 2 THEN N'مقدمة للاعتماد' WHEN 3 THEN N'معتمدة'
                        WHEN 4 THEN N'مدفوعة جزئيًا' WHEN 5 THEN N'مدفوعة بالكامل' WHEN 6 THEN N'متأخرة'
                        ELSE N'غير محدد' END
                    FROM dbo.PurchaseInvoices pi
                    LEFT JOIN dbo.Suppliers s ON s.SupplierID = pi.SupplierID
                    WHERE pi.InvoiceStatus IN (2,3,4,5,6)");
            if (ctx.Can("SCR_RECV"))
                parts.Add(@"SELECT N'سند قبض', rv.ReceiptNumber, rv.ReceiptDate,
                    ISNULL(rv.ReceivedFrom, N''), CAST(rv.Amount AS DECIMAL(18,2)),
                    CASE rv.ReceiptStatus WHEN 1 THEN N'مسودة' WHEN 2 THEN N'معتمد' ELSE N'غير محدد' END
                    FROM dbo.ReceiptVouchers rv
                    WHERE rv.ReceiptStatus IN (1,2)");
            if (ctx.Can("SCR_PAYV"))
                parts.Add(@"SELECT N'سند صرف', pv.PaymentNumber, pv.PaymentDate,
                    ISNULL(pv.PaidTo, N''), CAST(pv.Amount AS DECIMAL(18,2)),
                    CASE pv.PaymentStatus WHEN 1 THEN N'مسودة' WHEN 2 THEN N'معتمد' ELSE N'غير محدد' END
                    FROM dbo.PaymentVouchers pv
                    WHERE pv.PaymentStatus IN (1,2)");
            if (ctx.Can("SCR_PRODORD"))
                parts.Add(@"SELECT N'أمر إنتاج', po.OrderNumber, po.OrderDate,
                    ISNULL(i.ItemNameAr, N''), CAST(NULL AS DECIMAL(18,2)),
                    CASE po.OrderStatus WHEN 2 THEN N'معتمد' WHEN 3 THEN N'جاري التجهيز'
                        WHEN 4 THEN N'قيد التصنيع' WHEN 5 THEN N'فحص الجودة' WHEN 6 THEN N'مكتمل'
                        ELSE N'غير محدد' END
                    FROM dbo.ProductionOrders po
                    LEFT JOIN dbo.Items i ON i.ItemID = po.ProductItemID
                    WHERE po.OrderStatus IN (2,3,4,5,6)");
            if (parts.Count == 0) return Error("لا صلاحيات مستندات متاحة لهذا المستخدم.");

            using var connection = CreateConnection();
            var rows = (await connection.QueryAsync<RecentGeneralRow>(
                $"SELECT TOP (@Limit) DocType, Number, DocDate, Party, Amount, StatusName FROM (\n"
                + string.Join("\nUNION ALL\n", parts)
                + "\n) d ORDER BY DocDate DESC, Number DESC",
                new { Limit = limit })).ToList();

            var docs = new JsonArray();
            foreach (var r in rows)
            {
                var doc = new JsonObject
                {
                    ["النوع"] = r.DocType,
                    ["الرقم"] = r.Number,
                    ["التاريخ"] = Date(r.DocDate),
                    ["الطرف أو المنتج"] = r.Party,
                    ["الحالة"] = r.StatusName
                };
                if (r.Amount is not null) doc["المبلغ"] = Num(r.Amount.Value);
                docs.Add(doc);
            }
            return new JsonObject
            {
                ["أحدث المستندات"] = docs,
                ["ملحوظة"] = "المقدمة للاعتماد والمعتمدة فقط، مرتبة بالأحدث، وبحسب صلاحيات المستخدم."
            }.ToJsonString();
        }
        // ===== ملخص كشف حساب طرف =====

        private async Task<string> PartyStatementSummaryAsync(
            string partyType, string search, string fromText, string toText, ToolContext ctx)
        {
            var isCustomer = partyType.Equals("customer", StringComparison.OrdinalIgnoreCase);
            var permission = isCustomer ? "SCR_RPT_CUST_STATEMENT" : "SCR_RPT_SUP_STATEMENT";
            if (!ctx.Can(permission))
                return Error(isCustomer
                    ? "ليس لديك صلاحية تقرير كشف حساب العميل."
                    : "ليس لديك صلاحية تقرير كشف حساب المورد.");
            if (string.IsNullOrWhiteSpace(search))
                return Error("يلزم اسم الطرف أو كوده.");

            var matches = isCustomer
                ? await _statements.SearchCustomersForStatementAsync(search)
                : await _statements.SearchSuppliersForStatementAsync(search);
            if (matches.Count == 0)
                return Error(isCustomer ? "لا يوجد عميل يطابق الاسم." : "لا يوجد مورد يطابق الاسم.");
            if (matches.Count > 1 && matches.All(m =>
                    !m.PartyName.Equals(search, StringComparison.OrdinalIgnoreCase)
                    && !m.PartyCode.Equals(search, StringComparison.OrdinalIgnoreCase)))
            {
                var names = new JsonArray();
                foreach (var m in matches.Take(5))
                    names.Add(new JsonObject { ["الكود"] = m.PartyCode, ["الاسم"] = m.PartyName });
                return new JsonObject
                {
                    ["مطابقات متعددة"] = names,
                    ["ملحوظة"] = "اطلب من المستخدم تحديد المقصود."
                }.ToJsonString();
            }
            var party = matches.FirstOrDefault(m =>
                m.PartyName.Equals(search, StringComparison.OrdinalIgnoreCase)
                || m.PartyCode.Equals(search, StringComparison.OrdinalIgnoreCase)) ?? matches[0];

            DateTime? from = DateTime.TryParse(fromText, out var f) ? f.Date : null;
            DateTime? to = DateTime.TryParse(toText, out var t) ? t.Date : null;
            if (from.HasValue && to.HasValue && from.Value > to.Value)
                return Error("تاريخ بداية الفترة يجب ألا يتجاوز تاريخ نهايتها.");

            var st = isCustomer
                ? await _statements.GetCustomerStatementForReportAsync(party.PartyID, from, to)
                : await _statements.GetSupplierStatementForReportAsync(party.PartyID, from, to);
            if (st is null) return Error("الطرف غير موجود.");
            var aging = isCustomer
                ? await _statements.GetCustomerAgingAsync(party.PartyID)
                : await _statements.GetSupplierAgingAsync(party.PartyID);

            var last = new JsonArray();
            foreach (var line in st.Lines.TakeLast(10))
            {
                last.Add(new JsonObject
                {
                    ["التاريخ"] = Date(line.TransDate),
                    ["المستند"] = $"{line.TransType} {line.DocNumber}",
                    ["مدين"] = Num(line.DebitAmount),
                    ["دائن"] = Num(line.CreditAmount),
                    ["الرصيد"] = Num(line.Balance)
                });
            }

            return new JsonObject
            {
                ["الطرف"] = new JsonObject { ["الكود"] = st.PartyCode, ["الاسم"] = st.PartyName },
                ["الفترة"] = new JsonObject
                {
                    ["من"] = from.HasValue ? Date(from) : "من البداية",
                    ["إلى"] = to.HasValue ? Date(to) : "دون حد نهائي"
                },
                ["رصيد أول المدة"] = Num(st.OpeningBalance),
                ["إجمالي المدين"] = Num(st.TotalDebit),
                ["إجمالي الدائن"] = Num(st.TotalCredit),
                ["الرصيد الختامي"] = Num(st.ClosingBalance),
                ["عدد الحركات"] = st.Lines.Count,
                ["المتأخر عن الاستحقاق"] = Num(aging.Overdue),
                ["أعمار الذمة"] = new JsonObject
                {
                    ["غير مستحق"] = Num(aging.NotDue),
                    ["1-30 يومًا"] = Num(aging.Days1To30),
                    ["31-60 يومًا"] = Num(aging.Days31To60),
                    ["61-90 يومًا"] = Num(aging.Days61To90),
                    ["أكثر من 90 يومًا"] = Num(aging.Over90),
                    ["إجمالي المتبقي على الفواتير المعتمدة"] = Num(aging.TotalRemaining)
                },
                ["آخر الحركات"] = last,
                ["فرق التسوية مع رصيد النظام"] = Num(st.ReconciliationDifference)
            }.ToJsonString();
        }

        // ===== التسليمات المتبقية =====

        private async Task<string> PendingDeliveriesAsync(int limit)
        {
            limit = Math.Clamp(limit, 1, 20);
            var lines = await _reports.GetPendingDeliveriesAsync();
            var rows = new JsonArray();
            foreach (var line in lines.Take(limit))
            {
                rows.Add(new JsonObject
                {
                    ["العميل"] = line.CustomerName,
                    ["أمر البيع"] = line.OrderNumber,
                    ["تاريخ الأمر"] = Date(line.OrderDate),
                    ["الصنف"] = line.ItemName,
                    ["الوحدة"] = line.UnitName,
                    ["المطلوب"] = Num(line.OrderedQty),
                    ["المسلّم"] = Num(line.DeliveredQty),
                    ["المتبقي للعميل"] = Num(line.RemainingQty),
                    ["المتاح الآن"] = Num(line.AvailableQty),
                    ["الحالة"] = line.Readiness
                });
            }
            return new JsonObject
            {
                ["إجمالي السطور المتبقية"] = lines.Count,
                ["جاهز للتسليم"] = lines.Count(l => l.ReadinessKind == "ok"),
                ["متاح جزئيًا"] = lines.Count(l => l.ReadinessKind == "wait"),
                ["بانتظار مخزون"] = lines.Count(l => l.ReadinessKind == "bad"),
                ["السطور"] = rows
            }.ToJsonString();
        }

        // ===== فتح الشاشات =====
        // سجل مبيّض: مفتاح الشاشة ← (العنوان، المسار، كود الصلاحية).
        // النموذج لا يمرر رابطًا أبدًا؛ المسار يبنى هنا خادميًا فقط.
        private static readonly Dictionary<string, (string Label, string Route, string Permission)> Screens = new()
        {
            ["customer_statement"] = ("كشف حساب عميل", "/reports/customer-statement", "SCR_RPT_CUST_STATEMENT"),
            ["supplier_statement"] = ("كشف حساب مورد", "/reports/supplier-statement", "SCR_RPT_SUP_STATEMENT"),
            ["customers"] = ("العملاء", "/customers", "SCR_CUSTOMERS"),
            ["suppliers"] = ("الموردون", "/suppliers", "SCR_SUPPLIERS"),
            ["items"] = ("الأصناف والمنتجات", "/items", "SCR_ITEMS"),
            ["price_lists"] = ("قوائم الأسعار", "/pricelists", "SCR_PRICELISTS"),
            ["boms"] = ("وصفات التصنيع", "/boms", "SCR_BOM"),
            ["production_orders"] = ("أوامر الإنتاج", "/production-orders", "SCR_PRODORD"),
            ["material_issues"] = ("صرف الخامات", "/material-issues", "SCR_MATISS"),
            ["sales_invoices"] = ("فواتير المبيعات", "/sales-invoices", "SCR_SINV"),
            ["purchase_invoices"] = ("فواتير المشتريات", "/purchase-invoices", "SCR_PINV"),
            ["stock"] = ("أرصدة المخزون", "/stock", "SCR_STOCK"),
            ["reports"] = ("مركز التقارير", "/reports", "SCR_RPT"),
            ["executive_dashboard"] = ("لوحة القيادة التنفيذية", "/reports/executive", "SCR_RPT_EXEC"),
            ["kpi_dashboard"] = ("لوحة المؤشرات التنفيذية", "/reports/kpi", "SCR_RPT_KPI"),
            ["settings"] = ("إعدادات النظام", "/settings", "SCR_SETTINGS"),
            ["assistant_settings"] = ("إعدادات المساعد الذكي", "/settings?tab=ai", "SCR_SETTINGS"),
            ["question_log"] = ("سجل أسئلة المساعد", "/ai/question-log", "SCR_AI_LOG"),
            ["dashboard"] = ("لوحة المعلومات", "/dashboard", "SCR_AI"),
            ["pending_deliveries"] = ("تسليمات متبقية", "/reports/pending-deliveries", "SCR_RPT_PENDING_DELIVERY"),
        };

        private async Task<string> OpenScreenAsync(
            string screenKey, string partyName, string documentNumber, ToolContext ctx)
        {
            if (!Screens.TryGetValue(screenKey.Trim().ToLowerInvariant(), out var screen))
                return Error("شاشة غير معروفة.");
            if (!ctx.Can(screen.Permission))
                return Error($"ليس لديك صلاحية عرض شاشة «{screen.Label}».");

            var route = screen.Route;
            var label = $"فتح شاشة {screen.Label}";

            // مستند برقمه: فاتورة أو سند يفتح مباشرة إن وجد.
            if (!string.IsNullOrWhiteSpace(documentNumber)
                && screenKey is "sales_invoices" or "purchase_invoices")
            {
                var isSales = screenKey == "sales_invoices";
                using var connection = CreateConnection();
                var id = await connection.QueryFirstOrDefaultAsync<int?>(
                    isSales
                        ? "SELECT InvoiceID FROM dbo.SalesInvoices WHERE InvoiceNumber = @Number"
                        : "SELECT InvoiceID FROM dbo.PurchaseInvoices WHERE InvoiceNumber = @Number",
                    new { Number = documentNumber.Trim() });
                if (id is null)
                    return Error($"لا توجد فاتورة برقم {documentNumber.Trim()}.");
                route = isSales ? $"/sales-invoices/view/{id}" : $"/purchase-invoices/view/{id}";
                label = $"فتح الفاتورة {documentNumber.Trim()}";
            }
            // طرف بعينه: كشف حسابه محددًا مسبقًا أو بطاقته.
            else if (!string.IsNullOrWhiteSpace(partyName)
                && screenKey is "customer_statement" or "supplier_statement" or "customers" or "suppliers")
            {
                var isCustomer = screenKey is "customer_statement" or "customers";
                using var connection = CreateConnection();
                var party = await connection.QueryFirstOrDefaultAsync<(int Id, string Name)?>(
                    isCustomer
                        ? @"SELECT TOP 1 CustomerID AS Id, CustomerNameAr AS Name FROM dbo.Customers
                            WHERE CustomerNameAr LIKE @Like OR CustomerCode LIKE @Like ORDER BY CustomerNameAr"
                        : @"SELECT TOP 1 SupplierID AS Id, SupplierNameAr AS Name FROM dbo.Suppliers
                            WHERE SupplierNameAr LIKE @Like OR SupplierCode LIKE @Like ORDER BY SupplierNameAr",
                    new { Like = Like(partyName) });
                if (party is null)
                    return Error(isCustomer ? "لا يوجد عميل يطابق الاسم." : "لا يوجد مورد يطابق الاسم.");
                route = screenKey switch
                {
                    "customer_statement" => $"/reports/customer-statement?customerId={party.Value.Id}",
                    "supplier_statement" => $"/reports/supplier-statement?supplierId={party.Value.Id}",
                    "customers" => $"/customers/view/{party.Value.Id}",
                    _ => $"/suppliers/view/{party.Value.Id}"
                };
                label = screenKey is "customer_statement" or "supplier_statement"
                    ? $"فتح كشف حساب {party.Value.Name}"
                    : $"فتح بطاقة {party.Value.Name}";
            }

            if (ctx.Actions.All(a => a.Route != route))
                ctx.Actions.Add(new AiNavigationAction { Label = label, Route = route });
            return new JsonObject
            {
                ["زر فتح الشاشة"] = label,
                ["ملحوظة"] = "سيظهر زر للمستخدم أسفل إجابتك يفتح الشاشة عند ضغطه؛ أخبره بذلك باختصار ولا تذكر أي رابط."
            }.ToJsonString();
        }

    }
}
