namespace YKCoatings.Models
{
    // سطر واحد في كشف حساب طرف (عميل أو مورد)
    public class PartyStatementLineDto
    {
        public DateTime TransDate { get; set; }
        public string TransType { get; set; } = "";
        public string? DocNumber { get; set; }
        public string? StatusName { get; set; }
        public decimal DebitAmount { get; set; }
        public decimal CreditAmount { get; set; }
        public decimal Balance { get; set; }
        public string DocType { get; set; } = "";
        public int DocID { get; set; }
    }

    // كشف حساب تفصيلي لطرف: رصيد أول المدة وحركات مؤرخة ورصيد متحرك
    public class PartyStatementDto
    {
        public string PartyName { get; set; } = "";
        public string? PartyCode { get; set; }
        // الرصيد الافتتاحي المسجل في بيانات الطرف
        public decimal RecordedOpeningBalance { get; set; }
        // الرصيد الحالي المخزن في النظام (Customers/Suppliers.CurrentBalance)
        public decimal SystemCurrentBalance { get; set; }
        // رصيد أول فترة العرض (يشمل الحركات قبل تاريخ البداية)
        public decimal OpeningBalance { get; set; }
        public List<PartyStatementLineDto> Lines { get; set; } = new();
        public decimal TotalDebit { get; set; }
        public decimal TotalCredit { get; set; }
        public decimal ClosingBalance { get; set; }
        public DateTime? FromDate { get; set; }
        public DateTime? ToDate { get; set; }
    }
}
