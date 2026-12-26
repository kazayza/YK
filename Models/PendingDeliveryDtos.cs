namespace YKCoatings.Models
{
    /// <summary>
    /// سطر أمر بيع مفتوح له كمية متبقية لم تُسلَّم بعد (الصرف على مراحل):
    /// العميل يأخذ المتاح الآن، والمتبقي يبقى حقًا له على الأمر حتى
    /// يتوفر مخزون فيُفوتر الباقي.
    /// </summary>
    public sealed class PendingDeliveryLineDto
    {
        public int SalesOrderID { get; set; }
        public string? OrderNumber { get; set; }
        public DateTime OrderDate { get; set; }
        public int OrderStatus { get; set; }
        public int CustomerID { get; set; }
        public string? CustomerName { get; set; }
        public int? WarehouseID { get; set; }
        public string? WarehouseName { get; set; }
        public int LineNumber { get; set; }
        public int ItemID { get; set; }
        public string? ItemCode { get; set; }
        public string? ItemName { get; set; }
        public string? UnitName { get; set; }
        public decimal OrderedQty { get; set; }
        public decimal DeliveredQty { get; set; }
        public decimal RemainingQty { get; set; }
        /// <summary>المتاح الآن بوحدة السطر في مخزن الأمر (بعد المحجوز).</summary>
        public decimal AvailableQty { get; set; }

        public string Readiness =>
            AvailableQty >= RemainingQty - 0.00005m ? "جاهز للتسليم"
            : AvailableQty > 0.00005m ? "متاح جزئيًا"
            : "بانتظار مخزون";

        public string ReadinessKind =>
            AvailableQty >= RemainingQty - 0.00005m ? "ok"
            : AvailableQty > 0.00005m ? "wait"
            : "bad";

        public string OrderStatusName => OrderStatus switch
        {
            3 => "معتمد",
            5 => "قيد التجهيز",
            6 => "تم التسليم جزئيًا",
            _ => "غير محدد"
        };
    }
}
