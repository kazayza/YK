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

    // عنصر اختيار طرف في شاشات كشف الحساب بالتقارير
    public class PartyPickerItemDto
    {
        public int PartyID { get; set; }
        public string PartyCode { get; set; } = "";
        public string PartyName { get; set; } = "";
        public string? Phone { get; set; }
        public decimal CurrentBalance { get; set; }
    }

    // أعمار ذمم طرف واحد: المتبقي على الفواتير المعتمدة بحسب التأخر عن الاستحقاق
    public class PartyAgingDto
    {
        public decimal NotDue { get; set; }
        public decimal Days1To30 { get; set; }
        public decimal Days31To60 { get; set; }
        public decimal Days61To90 { get; set; }
        public decimal Over90 { get; set; }
        public decimal TotalRemaining => NotDue + Days1To30 + Days31To60 + Days61To90 + Over90;
        public decimal Overdue => Days1To30 + Days31To60 + Days61To90 + Over90;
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
        // رصيد الكشف عن كل الحركات المعتمدة دون التقيد بفترة العرض؛
        // هو الأساس الصحيح للمقارنة بالرصيد الحالي في النظام عند تصفية الفترة.
        public decimal FullStatementBalance { get; set; }
        // فرق التسوية = الرصيد الحالي في النظام - رصيد الكشف عن كل الحركات المعتمدة.
        // الصفر يعني التطابق؛ وأي قيمة أخرى تظهر صراحة ولا تُخفى داخل الحركات.
        public decimal ReconciliationDifference { get; set; }
        // ملاحظات نطاق الكشف: ما يشمله وما لا يشمله، وتظهر على الشاشة وفي الطباعة.
        public List<string> Notes { get; set; } = new();
    }
}
