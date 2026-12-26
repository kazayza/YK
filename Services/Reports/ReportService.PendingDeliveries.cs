using YKCoatings.Helpers;
using YKCoatings.Models;

namespace YKCoatings.Services
{
    /// <summary>
    /// التسليمات المتبقية: سطور أوامر البيع المفتوحة (معتمد/قيد التجهيز/
    /// مسلّم جزئيًا) التي لها كمية متبقية، مع المتاح الآن في مخزن الأمر
    /// بوحدة السطر، ليعرف المستخدم من له باقٍ وهل صار جاهزًا للتسليم.
    /// </summary>
    public sealed partial class ReportService
    {
        public const string PendingDeliveryCode = "SCR_RPT_PENDING_DELIVERY";

        public async Task<List<PendingDeliveryLineDto>> GetPendingDeliveriesAsync()
        {
            await RequireViewAsync(PendingDeliveryCode, "تسليمات متبقية");
            return await QueryPendingDeliveriesAsync();
        }

        /// <summary>بلا تحقق صلاحية — للوحة التنفيذية بعد تحققها بنفسها.</summary>
        internal async Task<List<PendingDeliveryLineDto>> QueryPendingDeliveriesAsync()
        {
            return await QueryAsync<PendingDeliveryLineDto>($@"
SELECT so.SalesOrderID, so.SONumber AS OrderNumber, so.SODate AS OrderDate,
       so.SOStatus AS OrderStatus, so.CustomerID, c.CustomerNameAr AS CustomerName,
       so.WarehouseID, w.WarehouseNameAr AS WarehouseName,
       sod.LineNumber, sod.ItemID, i.ItemCode, i.ItemNameAr AS ItemName,
       u.UnitNameAr AS UnitName,
       sod.OrderedQty, ISNULL(sod.DeliveredQty,0) AS DeliveredQty,
       ISNULL(sod.RemainingQty, sod.OrderedQty-ISNULL(sod.DeliveredQty,0)) AS RemainingQty,
       ISNULL(ib.AvailableQty,0) / {UnitFactorSql.Expr("sod", "i")} AS AvailableQty
FROM dbo.SalesOrders so
INNER JOIN dbo.Customers c ON c.CustomerID=so.CustomerID
INNER JOIN dbo.SalesOrderDetails sod ON sod.SalesOrderID=so.SalesOrderID
INNER JOIN dbo.Items i ON i.ItemID=sod.ItemID
INNER JOIN dbo.Units u ON u.UnitID=sod.UnitID
LEFT JOIN dbo.Warehouses w ON w.WarehouseID=so.WarehouseID
LEFT JOIN dbo.InventoryBalance ib ON ib.ItemID=sod.ItemID
    AND ib.WarehouseID=so.WarehouseID
WHERE so.SOStatus IN (3,5,6)
  AND ISNULL(sod.RemainingQty, sod.OrderedQty-ISNULL(sod.DeliveredQty,0)) > 0.00005
ORDER BY so.SODate, so.SalesOrderID, sod.LineNumber", new { });
        }
    }
}
