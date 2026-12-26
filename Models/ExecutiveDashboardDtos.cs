namespace YKCoatings.Models
{
    /// <summary>
    /// بيانات لوحة القيادة التنفيذية في استدعاء واحد. القيم التي لا يملك
    /// المستخدم صلاحية مصدرها لا تُرسل أصلًا (قوائم فارغة وبطاقات مقفلة).
    /// </summary>
    public sealed class ExecutiveDashboardDto
    {
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public DateTime PreviousFrom { get; set; }
        public DateTime PreviousTo { get; set; }
        public DateTime UpdatedAt { get; set; }

        public bool CanSales { get; set; }
        public bool CanSalesItem { get; set; }
        public bool CanPurchases { get; set; }
        public bool CanPurchaseItem { get; set; }
        public bool CanCash { get; set; }
        public bool CanCustomerAging { get; set; }
        public bool CanSupplierAging { get; set; }
        public bool CanProduction { get; set; }
        public bool CanReorder { get; set; }
        public bool CanCheques { get; set; }
        public bool CanPending { get; set; }
        public bool CanPendingDeliveries { get; set; }
        public bool CanLatestDocuments { get; set; }

        public List<ExecutiveKpiDto> Kpis { get; set; } = new();
        public List<string> MonthLabels { get; set; } = new();
        public List<decimal> MonthlySales { get; set; } = new();
        public List<decimal> MonthlyPurchases { get; set; } = new();

        public ExecutiveAgingDto SupplierAging { get; set; } = new();
        public ExecutiveAgingDto CustomerAging { get; set; } = new();

        public List<string> CashflowLabels { get; set; } = new();
        public List<decimal> CashReceipts { get; set; } = new();
        public List<decimal> CashPayments { get; set; } = new();

        public ExecutiveSalesTargetDto SalesTarget { get; set; } = new();
        public List<ExecutiveNameValueDto> TopItems { get; set; } = new();
        public List<ExecutiveNameValueDto> TopCustomers { get; set; } = new();
        public List<ExecutiveNameValueDto> PurchaseMix { get; set; } = new();
        public ExecutiveAlertsDto Alerts { get; set; } = new();
        public List<ExecutiveLatestDocumentDto> LatestDocuments { get; set; } = new();
    }

    public sealed class ExecutiveKpiDto
    {
        public string Key { get; set; } = "";
        public string Label { get; set; } = "";
        public decimal Value { get; set; }
        public decimal? PreviousValue { get; set; }
        /// <summary>نسبة التغير، أو نقاط مئوية لبطاقة الهامش.</summary>
        public decimal? Delta { get; set; }
        public bool DeltaIsPoints { get; set; }
        /// <summary>true حين يكون الارتفاع سلبيًا (مشتريات/ذمم).</summary>
        public bool InvertDelta { get; set; }
        public string Unit { get; set; } = "ج.م";
        public string Hint { get; set; } = "";
        public string Color { get; set; } = "#16305a";
        public bool Locked { get; set; }
        public List<decimal> Spark { get; set; } = new();
    }

    public sealed class ExecutiveAgingDto
    {
        /// <summary>غير مستحق، 1-30، 31-60، 61-90، أكثر من 90.</summary>
        public List<decimal> Buckets { get; set; } = new() { 0, 0, 0, 0, 0 };
        public decimal Total => Buckets.Sum();
        public decimal Overdue => Buckets.Skip(1).Sum();
        public decimal Over90 => Buckets.Count > 4 ? Buckets[4] : 0;
        public int InvoiceCount { get; set; }
    }

    public sealed class ExecutiveSalesTargetDto
    {
        public string MonthLabel { get; set; } = "";
        public decimal MonthlyTarget { get; set; }
        public decimal Achieved { get; set; }
        public decimal Percent { get; set; }
        public decimal GaugePercent => Math.Min(Math.Max(Percent, 0), 100);
        public decimal Remaining { get; set; }
        public int DaysRemaining { get; set; }
    }

    public sealed class ExecutiveNameValueDto
    {
        public string Name { get; set; } = "";
        public decimal Value { get; set; }
    }

    public sealed class ExecutiveAlertsDto
    {
        public int ReorderCount { get; set; }
        public List<ExecutiveShortageDto> TopShortages { get; set; } = new();
        public int PendingCount { get; set; }
        public string PendingDetail { get; set; } = "";
        public int PendingDeliveryLines { get; set; }
        public int PendingDeliveryReadyLines { get; set; }
        public int ChequesDueCount { get; set; }
        public decimal ChequesDueAmount { get; set; }
    }

    public sealed class ExecutiveShortageDto
    {
        public string ItemName { get; set; } = "";
        public decimal Shortage { get; set; }
        public string? UnitName { get; set; }
    }

    public sealed class ExecutiveLatestDocumentDto
    {
        public string DocType { get; set; } = "";
        public string Number { get; set; } = "";
        public string Party { get; set; } = "";
        public DateTime DocDate { get; set; }
        public decimal? Amount { get; set; }
        public string Status { get; set; } = "";
        /// <summary>ok / wait / info / bad — لون شريحة الحالة.</summary>
        public string StatusKind { get; set; } = "info";
    }
}
