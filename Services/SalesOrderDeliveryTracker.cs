using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace YKCoatings.Services
{
    /// <summary>
    /// تتبع التسليم الجزئي لأوامر البيع: DeliveredQty على سطر الأمر يتحرك فقط
    /// باعتماد فاتورة مرتبطة بالسطر (+)، واعتماد مرتجع مرتبط به (−).
    /// وحدة سطر الفاتورة مطابقة قسرًا لوحدة سطر الأمر (تحقق قائم في
    /// SalesInvoiceService)، فلا تحويل وحدات هنا.
    /// حالات الأمر: 3 معتمد، 5 قيد التجهيز، 6 تم التسليم جزئياً، 8 مغلق.
    /// لا تُمس حالات 1 مسودة/2 انتظار/4 مرفوض/7 ملغي أبدًا.
    /// </summary>
    public static class SalesOrderDeliveryTracker
    {
        /// <summary>سقف المتبقي: مجموع كميات الفاتورة لكل سطر أمر لا يتجاوز المتبقي.</summary>
        public static async Task ValidateInvoiceWithinRemainingAsync(
            SqlConnection connection, IDbTransaction transaction, int invoiceId)
        {
            var violations = (await connection.QueryAsync<(string ItemNameAr, decimal Remaining, decimal Requested)>(
                @"SELECT i.ItemNameAr,
                         sod.OrderedQty - ISNULL(sod.DeliveredQty,0) AS Remaining,
                         SUM(d.Quantity) AS Requested
                  FROM dbo.SalesInvoiceDetails d
                  INNER JOIN dbo.SalesOrderDetails sod WITH (UPDLOCK, HOLDLOCK)
                      ON sod.SODetailID = d.SODetailID
                  INNER JOIN dbo.Items i ON i.ItemID = sod.ItemID
                  WHERE d.InvoiceID = @InvoiceID AND d.SODetailID IS NOT NULL
                  GROUP BY i.ItemNameAr, sod.OrderedQty, sod.DeliveredQty
                  HAVING SUM(d.Quantity) > sod.OrderedQty - ISNULL(sod.DeliveredQty,0) + 0.00005",
                new { InvoiceID = invoiceId }, transaction)).ToList();
            if (violations.Count > 0)
            {
                var v = violations[0];
                throw new InvalidOperationException(
                    $"كمية فوترة «{v.ItemNameAr}» ({v.Requested:#,##0.####}) تتجاوز المتبقي من أمر البيع ({v.Remaining:#,##0.####})؛ لم يتم الاعتماد.");
            }
        }

        /// <summary>بعد اعتماد الفاتورة: زيادة المسلّم وتحديث حالة الأمر، داخل نفس المعاملة.</summary>
        public static async Task ApplyApprovedInvoiceAsync(
            SqlConnection connection, IDbTransaction transaction, int invoiceId, int userId)
        {
            var orderIds = (await connection.QueryAsync<int>(
                @"SELECT DISTINCT sod.SalesOrderID
                  FROM dbo.SalesInvoiceDetails d
                  INNER JOIN dbo.SalesOrderDetails sod ON sod.SODetailID = d.SODetailID
                  WHERE d.InvoiceID = @InvoiceID AND d.SODetailID IS NOT NULL",
                new { InvoiceID = invoiceId }, transaction)).ToList();
            if (orderIds.Count == 0) return;

            await connection.ExecuteAsync(
                @"UPDATE sod
                  SET sod.DeliveredQty = ISNULL(sod.DeliveredQty,0) + x.Qty
                  FROM dbo.SalesOrderDetails sod WITH (UPDLOCK, HOLDLOCK)
                  INNER JOIN (
                      SELECT SODetailID, SUM(Quantity) AS Qty
                      FROM dbo.SalesInvoiceDetails
                      WHERE InvoiceID = @InvoiceID AND SODetailID IS NOT NULL
                      GROUP BY SODetailID
                  ) x ON x.SODetailID = sod.SODetailID",
                new { InvoiceID = invoiceId }, transaction);

            foreach (var orderId in orderIds)
                await RefreshOrderStatusAsync(connection, transaction, orderId, userId);
        }

        /// <summary>بعد اعتماد مرتجع: إنقاص المسلّم (بحد أدنى صفر) وتحديث حالة الأمر.</summary>
        public static async Task ApplyApprovedReturnAsync(
            SqlConnection connection, IDbTransaction transaction, int returnId, int userId)
        {
            var orderIds = (await connection.QueryAsync<int>(
                @"SELECT DISTINCT sod.SalesOrderID
                  FROM dbo.SalesReturnDetails rd
                  INNER JOIN dbo.SalesInvoiceDetails sid ON sid.InvoiceDetailID = rd.InvoiceDetailID
                  INNER JOIN dbo.SalesOrderDetails sod ON sod.SODetailID = sid.SODetailID
                  WHERE rd.ReturnID = @ReturnID AND sid.SODetailID IS NOT NULL",
                new { ReturnID = returnId }, transaction)).ToList();
            if (orderIds.Count == 0) return;

            await connection.ExecuteAsync(
                @"UPDATE sod
                  SET sod.DeliveredQty = CASE
                          WHEN ISNULL(sod.DeliveredQty,0) - x.Qty < 0 THEN 0
                          ELSE ISNULL(sod.DeliveredQty,0) - x.Qty END
                  FROM dbo.SalesOrderDetails sod WITH (UPDLOCK, HOLDLOCK)
                  INNER JOIN (
                      SELECT sid.SODetailID, SUM(rd.Quantity) AS Qty
                      FROM dbo.SalesReturnDetails rd
                      INNER JOIN dbo.SalesInvoiceDetails sid ON sid.InvoiceDetailID = rd.InvoiceDetailID
                      WHERE rd.ReturnID = @ReturnID AND sid.SODetailID IS NOT NULL
                      GROUP BY sid.SODetailID
                  ) x ON x.SODetailID = sod.SODetailID",
                new { ReturnID = returnId }, transaction);

            foreach (var orderId in orderIds)
                await RefreshOrderStatusAsync(connection, transaction, orderId, userId);
        }

        /// <summary>
        /// حالة الأمر من التسليم: الكل مسلّم ← 8 مغلق؛ بعضه ← 6 جزئي؛
        /// لا شيء ← 3 معتمد (و5 قيد التجهيز تبقى كما هي ما لم يبدأ التسليم).
        /// </summary>
        public static async Task RefreshOrderStatusAsync(
            SqlConnection connection, IDbTransaction transaction, int salesOrderId, int userId)
        {
            await connection.ExecuteAsync(
                @"UPDATE so
                  SET so.SOStatus = CASE
                          WHEN agg.Remaining <= 0.00005 THEN 8
                          WHEN agg.Delivered > 0.00005 THEN 6
                          WHEN so.SOStatus = 5 THEN 5
                          ELSE 3 END,
                      so.ModifiedBy = @UserID, so.ModifiedDate = GETDATE()
                  FROM dbo.SalesOrders so WITH (UPDLOCK, HOLDLOCK)
                  CROSS JOIN (
                      SELECT ISNULL(SUM(OrderedQty - ISNULL(DeliveredQty,0)),0) AS Remaining,
                             ISNULL(SUM(ISNULL(DeliveredQty,0)),0) AS Delivered
                      FROM dbo.SalesOrderDetails WHERE SalesOrderID = @SalesOrderID
                  ) agg
                  WHERE so.SalesOrderID = @SalesOrderID AND so.SOStatus IN (3,5,6,8)",
                new { SalesOrderID = salesOrderId, UserID = userId }, transaction);
        }
    }
}
