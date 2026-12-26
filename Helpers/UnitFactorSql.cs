namespace YKCoatings.Helpers
{
    /// <summary>
    /// معامل تحويل وحدة سطر إلى الوحدة الأساسية للصنف بصيغة SQL:
    /// الكمية بالوحدة الأساسية = كمية السطر × المعامل، والمتاح بوحدة
    /// السطر = المتاح الأساسي ÷ المعامل. نفس قواعد ترحيل فاتورة
    /// المبيعات وتكلفة الوصفة الحية: الوحدة الأساسية، ثم الثانوية
    /// بمعامل الصنف، ثم جدول تحويلات الوحدات مباشرة أو عكسيًا.
    /// </summary>
    public static class UnitFactorSql
    {
        public static string Expr(string detailAlias, string itemAlias) => $@"
(CASE
    WHEN {detailAlias}.UnitID = {itemAlias}.PrimaryUnitID THEN 1
    WHEN {itemAlias}.SecondaryUnitID = {detailAlias}.UnitID
         AND ISNULL({itemAlias}.ConversionFactor, 0) > 0 THEN {itemAlias}.ConversionFactor
    WHEN EXISTS (SELECT 1 FROM dbo.UnitConversions uc
                 WHERE uc.FromUnitID = {detailAlias}.UnitID
                   AND uc.ToUnitID = {itemAlias}.PrimaryUnitID
                   AND ISNULL(uc.IsActive, 1) = 1 AND uc.ConversionFactor > 0)
        THEN (SELECT TOP (1) uc.ConversionFactor FROM dbo.UnitConversions uc
              WHERE uc.FromUnitID = {detailAlias}.UnitID
                AND uc.ToUnitID = {itemAlias}.PrimaryUnitID
                AND ISNULL(uc.IsActive, 1) = 1 AND uc.ConversionFactor > 0
              ORDER BY uc.ConversionID DESC)
    WHEN EXISTS (SELECT 1 FROM dbo.UnitConversions uc
                 WHERE uc.FromUnitID = {itemAlias}.PrimaryUnitID
                   AND uc.ToUnitID = {detailAlias}.UnitID
                   AND ISNULL(uc.IsActive, 1) = 1 AND uc.ConversionFactor > 0)
        THEN 1.0 / (SELECT TOP (1) uc.ConversionFactor FROM dbo.UnitConversions uc
                    WHERE uc.FromUnitID = {itemAlias}.PrimaryUnitID
                      AND uc.ToUnitID = {detailAlias}.UnitID
                      AND ISNULL(uc.IsActive, 1) = 1 AND uc.ConversionFactor > 0
                    ORDER BY uc.ConversionID DESC)
    ELSE 1
END)";
    }
}
