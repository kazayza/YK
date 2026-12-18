using Dapper;
using Microsoft.Data.SqlClient;
using YKCoatings.Models;

namespace YKCoatings.Services
{
    // Shared, production-safe price-list resolution for sales screens and services.
    // A price is returned only when currency matches and the detail unit can be
    // converted to the document line unit through the item/global conversion data.
    internal static class PriceResolution
    {
        private sealed class Candidate
        {
            public int UnitID { get; set; }
            public decimal UnitPrice { get; set; }
            public decimal DiscountPercent { get; set; }
            public decimal MinSellingPrice { get; set; }
            public decimal? MinQty { get; set; }
            public decimal? MaxQty { get; set; }
            public int PriceDetailID { get; set; }
        }

        private sealed class ItemUnits
        {
            public int PrimaryUnitID { get; set; }
            public int? SecondaryUnitID { get; set; }
            public decimal? ConversionFactor { get; set; }
        }

        private sealed class Conversion
        {
            public int FromUnitID { get; set; }
            public int ToUnitID { get; set; }
            public decimal ConversionFactor { get; set; }
        }

        public static async Task<int?> ResolveCustomerPriceListIdAsync(
            SqlConnection connection, int customerId, System.Data.IDbTransaction? transaction = null)
        {
            if (customerId <= 0) return null;
            return await connection.QueryFirstOrDefaultAsync<int?>(@"
SELECT COALESCE(customerPrice.PriceListID, groupPrice.PriceListID, defaultPrice.PriceListID)
FROM dbo.Customers c
LEFT JOIN dbo.CustomerGroups cg ON c.CustomerGroupID = cg.GroupID
LEFT JOIN dbo.PriceLists customerPrice
    ON customerPrice.PriceListID = c.PriceListID AND ISNULL(customerPrice.IsActive,0) <> 0
LEFT JOIN dbo.PriceLists groupPrice
    ON groupPrice.PriceListID = cg.PriceListID AND ISNULL(groupPrice.IsActive,0) <> 0
OUTER APPLY (SELECT TOP (1) PriceListID FROM dbo.PriceLists
             WHERE ISNULL(IsActive,0) <> 0 AND IsDefault = 1 ORDER BY PriceListID) defaultPrice
WHERE c.CustomerID = @CustomerID",
                new { CustomerID = customerId }, transaction);
        }

        public static async Task<PriceListPriceResultDto?> ResolveAsync(
            SqlConnection connection,
            int itemId,
            int? priceListId,
            decimal quantity,
            int lineUnitId,
            int? documentCurrencyId,
            DateTime? date = null,
            System.Data.IDbTransaction? transaction = null)
        {
            if (itemId <= 0 || priceListId.GetValueOrDefault() <= 0 || lineUnitId <= 0)
                return null;

            var item = await connection.QueryFirstOrDefaultAsync<ItemUnits>(
                "SELECT PrimaryUnitID, SecondaryUnitID, ConversionFactor FROM dbo.Items WHERE ItemID=@ItemID",
                new { ItemID = itemId }, transaction);
            if (item == null || item.PrimaryUnitID <= 0) return null;

            var conversions = (await connection.QueryAsync<Conversion>(@"
SELECT FromUnitID, ToUnitID, ConversionFactor
FROM dbo.UnitConversions
WHERE ISNULL(IsActive,0) <> 0 AND ConversionFactor > 0
  AND (FromUnitID = @PrimaryUnitID OR ToUnitID = @PrimaryUnitID)",
                new { item.PrimaryUnitID }, transaction)).ToList();

            decimal? FactorToPrimary(int unitId)
            {
                if (unitId == item.PrimaryUnitID) return 1m;
                if (item.SecondaryUnitID == unitId && item.ConversionFactor.GetValueOrDefault() > 0)
                    return item.ConversionFactor!.Value;
                var direct = conversions.FirstOrDefault(c =>
                    c.FromUnitID == unitId && c.ToUnitID == item.PrimaryUnitID);
                if (direct != null) return direct.ConversionFactor;
                var reverse = conversions.FirstOrDefault(c =>
                    c.FromUnitID == item.PrimaryUnitID && c.ToUnitID == unitId);
                if (reverse != null && reverse.ConversionFactor > 0)
                    return 1m / reverse.ConversionFactor;
                return null;
            }

            var lineFactor = FactorToPrimary(lineUnitId);
            if (lineFactor.GetValueOrDefault() <= 0) return null;

            var effectiveQty = quantity > 0 ? quantity : 1m;
            var effectiveDate = (date ?? DateTime.Today).Date;
            var candidates = (await connection.QueryAsync<Candidate>(@"
SELECT d.UnitID, d.UnitPrice,
       ISNULL(d.DiscountPercent,0) AS DiscountPercent,
       ISNULL(d.MinSellingPrice,0) AS MinSellingPrice,
       d.MinQty, d.MaxQty, d.PriceDetailID
FROM dbo.PriceListDetails d
INNER JOIN dbo.PriceLists pl
    ON pl.PriceListID = d.PriceListID AND ISNULL(pl.IsActive,0) <> 0
WHERE d.PriceListID = @PriceListID
  AND d.ItemID = @ItemID
  AND ISNULL(d.IsActive,0) <> 0
  AND d.UnitPrice > 0
  AND (d.StartDate IS NULL OR d.StartDate <= @Date)
  AND (d.EndDate IS NULL OR d.EndDate >= @Date)
  AND (
        (@CurrencyID IS NOT NULL AND pl.CurrencyID = @CurrencyID)
        OR (@CurrencyID IS NOT NULL AND pl.CurrencyID IS NULL
            AND EXISTS (SELECT 1 FROM dbo.Currencies cur
                        WHERE cur.CurrencyID = @CurrencyID AND ISNULL(cur.IsDefault,0) <> 0))
        OR (@CurrencyID IS NULL AND (pl.CurrencyID IS NULL
            OR EXISTS (SELECT 1 FROM dbo.Currencies cur
                       WHERE cur.CurrencyID = pl.CurrencyID AND ISNULL(cur.IsDefault,0) <> 0)))
      )",
                new
                {
                    PriceListID = priceListId!.Value,
                    ItemID = itemId,
                    Date = effectiveDate,
                    CurrencyID = documentCurrencyId.GetValueOrDefault() > 0 ? documentCurrencyId : null
                }, transaction)).ToList();

            var matches = new List<(Candidate Row, decimal DetailFactor, decimal QtyInDetailUnit)>();
            foreach (var row in candidates)
            {
                var detailFactor = FactorToPrimary(row.UnitID);
                if (detailFactor.GetValueOrDefault() <= 0) continue;
                var qtyInDetailUnit = effectiveQty * lineFactor!.Value / detailFactor!.Value;
                if (row.MinQty.HasValue && qtyInDetailUnit < row.MinQty.Value) continue;
                if (row.MaxQty.HasValue && qtyInDetailUnit > row.MaxQty.Value) continue;
                matches.Add((row, detailFactor.Value, qtyInDetailUnit));
            }

            var chosen = matches
                .OrderBy(m => m.Row.MaxQty.HasValue ? 0 : 1)
                .ThenBy(m => (m.Row.MaxQty.GetValueOrDefault(999999999m) - m.Row.MinQty.GetValueOrDefault(0m)) * m.DetailFactor)
                .ThenByDescending(m => m.Row.MinQty.GetValueOrDefault(0m) * m.DetailFactor)
                .ThenByDescending(m => m.Row.PriceDetailID)
                .FirstOrDefault();
            if (chosen.Row == null) return null;

            var unitRatio = lineFactor!.Value / chosen.DetailFactor;
            var price = chosen.Row.UnitPrice * unitRatio;
            if (chosen.Row.DiscountPercent > 0)
                price = Math.Round(price * (1m - chosen.Row.DiscountPercent / 100m), 4,
                    MidpointRounding.AwayFromZero);
            var minPrice = chosen.Row.MinSellingPrice > 0
                ? Math.Round(chosen.Row.MinSellingPrice * unitRatio, 4, MidpointRounding.AwayFromZero)
                : 0m;
            if (minPrice > 0 && price < minPrice) price = minPrice;
            price = Math.Round(price, 4, MidpointRounding.AwayFromZero);
            return price > 0
                ? new PriceListPriceResultDto { UnitPrice = price, MinSellingPrice = minPrice }
                : null;
        }

        public sealed record SalesLineForValidation(
            int ItemId, int UnitId, decimal Quantity, decimal UnitPrice, decimal DiscountPercent);

        public static async Task ValidateSalesLinesAsync(
            SqlConnection connection,
            int customerId,
            int? explicitPriceListId,
            int? documentCurrencyId,
            DateTime documentDate,
            IEnumerable<SalesLineForValidation> lines,
            System.Data.IDbTransaction? transaction = null)
        {
            var list = lines.ToList();
            if (list.Any(l => l.UnitPrice <= 0))
                throw new InvalidOperationException(
                    "لا يمكن حفظ مستند بيع بسعر صفر؛ أدخل سعرًا أكبر من صفر لكل سطر.");

            var priceListId = explicitPriceListId.GetValueOrDefault() > 0
                ? explicitPriceListId
                : await ResolveCustomerPriceListIdAsync(connection, customerId, transaction);
            if (priceListId.GetValueOrDefault() <= 0) return;

            foreach (var line in list)
            {
                var resolved = await ResolveAsync(connection, line.ItemId, priceListId,
                    line.Quantity, line.UnitId, documentCurrencyId, documentDate, transaction);
                if (resolved == null || resolved.MinSellingPrice <= 0) continue;
                var netUnitPrice = line.UnitPrice * (1m - line.DiscountPercent / 100m);
                if (netUnitPrice + 0.0001m < resolved.MinSellingPrice)
                    throw new InvalidOperationException(
                        $"صافي سعر أحد السطور ({netUnitPrice:#,##0.####}) أقل من أقل سعر بيع مسجل في قائمة الأسعار ({resolved.MinSellingPrice:#,##0.####}).");
            }
        }
    }
}
