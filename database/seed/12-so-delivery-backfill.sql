/* ============================================================
   YKweb — معايرة «مسلّم» في أوامر البيع من الفواتير المعتمدة
   يُشغَّل مرة واحدة بعد تطبيق باتش تتبع التسليم الجزئي.
   آمن التكرار: إعادة حساب كاملة لا زيادة تراكمية.
   DeliveredQty = فواتير معتمدة مرتبطة بالسطر − مرتجعات معتمدة،
   بحد أدنى صفر وحد أقصى الكمية المطلوبة.
   حالات الفاتورة المعتمدة: 3 معتمدة، 4 مدفوعة جزئيًا، 5 مدفوعة
   (نفس تعريف التقارير وكشف الحساب). المرتجع المعتمد: 3.
   ============================================================ */
SET NOCOUNT ON;
BEGIN TRANSACTION;

UPDATE sod
SET sod.DeliveredQty = CASE
        WHEN calc.Net < 0 THEN 0
        WHEN calc.Net > sod.OrderedQty THEN sod.OrderedQty
        ELSE calc.Net END
FROM dbo.SalesOrderDetails sod
CROSS APPLY (
    SELECT
        ISNULL((SELECT SUM(d.Quantity)
                FROM dbo.SalesInvoiceDetails d
                INNER JOIN dbo.SalesInvoices si ON si.InvoiceID = d.InvoiceID
                WHERE d.SODetailID = sod.SODetailID AND si.InvoiceStatus IN (3,4,5)), 0)
        - ISNULL((SELECT SUM(rd.Quantity)
                  FROM dbo.SalesReturnDetails rd
                  INNER JOIN dbo.SalesReturns sr ON sr.ReturnID = rd.ReturnID
                  INNER JOIN dbo.SalesInvoiceDetails sid ON sid.InvoiceDetailID = rd.InvoiceDetailID
                  WHERE sid.SODetailID = sod.SODetailID AND sr.ReturnStatus = 3), 0)
        AS Net
) calc;

/* تحديث حالة الأوامر من التسليم (لا تُمس مسودة/انتظار/مرفوض/ملغي) */
UPDATE so
SET so.SOStatus = CASE
        WHEN agg.Remaining <= 0.00005 THEN 8
        WHEN agg.Delivered > 0.00005 THEN 6
        WHEN so.SOStatus = 5 THEN 5
        ELSE 3 END,
    so.ModifiedDate = GETDATE()
FROM dbo.SalesOrders so
CROSS JOIN (
    SELECT 0 AS dummy
) d
CROSS APPLY (
    SELECT ISNULL(SUM(OrderedQty - ISNULL(DeliveredQty,0)),0) AS Remaining,
           ISNULL(SUM(ISNULL(DeliveredQty,0)),0) AS Delivered
    FROM dbo.SalesOrderDetails WHERE SalesOrderID = so.SalesOrderID
) agg
WHERE so.SOStatus IN (3,5,6,8)
  AND EXISTS (SELECT 1 FROM dbo.SalesOrderDetails WHERE SalesOrderID = so.SalesOrderID);

COMMIT TRANSACTION;
PRINT N'تمت معايرة كميات التسليم في أوامر البيع.';
