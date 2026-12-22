using Dapper;
using ClosedXML.Excel;
using YKCoatings.Models;

namespace YKCoatings.Services
{
    public class PriceListService : BaseDbService
    {
        private const string ModuleCode = "SCR_PRICELISTS";
        private readonly AuditService _audit;
        private readonly ModuleAuthorizationService _authorization;

        public PriceListService(IConfiguration configuration, AuditService audit, ModuleAuthorizationService authorization) : base(configuration)
        {
            _audit = audit;
            _authorization = authorization;
        }

        private Task RequirePriceListPermissionAsync(int userId, Func<ModulePermissionDto, bool> predicate, string deniedMessage) =>
            _authorization.RequireUserPermissionAsync(userId, ModuleCode, predicate, deniedMessage);
        private Task RequireCurrentPriceListPermissionAsync(Func<ModulePermissionDto, bool> predicate, string deniedMessage) =>
            _authorization.RequireCurrentUserPermissionAsync(ModuleCode, predicate, deniedMessage);

        public async Task<List<PriceListHeaderDto>> GetPriceListsAsync()
        {
            await RequireCurrentPriceListPermissionAsync(p => p.CanView, "ليس لديك صلاحية عرض قوائم الأسعار.");
            using var connection = CreateConnection();
            var sql = @"SELECT 
                            pl.PriceListID, pl.PriceListCode, pl.PriceListNameAr, pl.PriceListNameEn,
                            pl.PriceListType, c.CurrencyNameAr AS CurrencyName,
                            ISNULL(pl.DiscountPercent, 0) AS DiscountPercent,
                            pl.IsDefault, pl.IsActive,
                            (SELECT COUNT(*) FROM dbo.PriceListDetails d WHERE d.PriceListID = pl.PriceListID AND d.IsActive = 1) AS ItemCount
                        FROM dbo.PriceLists pl
                        LEFT JOIN dbo.Currencies c ON pl.CurrencyID = c.CurrencyID
                        WHERE pl.IsActive = 1
                        ORDER BY pl.PriceListType, pl.PriceListNameAr";
            var result = await connection.QueryAsync<PriceListHeaderDto>(sql);
            return result.ToList();
        }

        public async Task<PriceListEditDto?> GetPriceListByIdAsync(int priceListId)
        {
            await RequireCurrentPriceListPermissionAsync(p => p.CanView, "ليس لديك صلاحية عرض قوائم الأسعار.");
            using var connection = CreateConnection();
            var sql = @"SELECT PriceListID, PriceListCode, PriceListNameAr, PriceListNameEn,
                               PriceListType, CurrencyID, ISNULL(DiscountPercent, 0) AS DiscountPercent,
                               IsDefault, IsActive, Notes
                        FROM dbo.PriceLists WHERE PriceListID = @PriceListID";
            return await connection.QueryFirstOrDefaultAsync<PriceListEditDto>(sql, new { PriceListID = priceListId });
        }

        public async Task<int> InsertPriceListAsync(PriceListEditDto pl, int userId)
        {
            await RequirePriceListPermissionAsync(userId, p => p.CanAdd, "ليس لديك صلاحية إضافة قوائم الأسعار.");
            using var connection = CreateConnection();

            if (pl.IsDefault)
                await connection.ExecuteAsync("UPDATE dbo.PriceLists SET IsDefault = 0 WHERE IsDefault = 1");

            var sql = @"INSERT INTO dbo.PriceLists 
                        (PriceListCode, PriceListNameAr, PriceListNameEn, PriceListType,
                         CurrencyID, DiscountPercent, IsDefault, IsActive, Notes, CreatedBy, CreatedDate)
                        VALUES
                        (@PriceListCode, @PriceListNameAr, @PriceListNameEn, @PriceListType,
                         NULLIF(@CurrencyID, 0), @DiscountPercent, @IsDefault, 1, @Notes, @UserID, GETDATE());
                        SELECT CAST(SCOPE_IDENTITY() AS INT);";

            var newId = await connection.ExecuteScalarAsync<int>(sql, new
            {
                pl.PriceListCode, pl.PriceListNameAr, pl.PriceListNameEn, pl.PriceListType,
                pl.CurrencyID, pl.DiscountPercent, pl.IsDefault, pl.Notes, UserID = userId
            });

            await _audit.WriteAuditLogAsync(userId, 1, "PriceLists", newId.ToString(),
                moduleName: "SCR_PRICELISTS",
                description: $"إضافة قائمة أسعار: {pl.PriceListNameAr} ({pl.PriceListCode})");

            return newId;
        }

        public async Task UpdatePriceListAsync(PriceListEditDto pl, int userId)
        {
            await RequirePriceListPermissionAsync(userId, p => p.CanEdit, "ليس لديك صلاحية تعديل قوائم الأسعار.");
            using var connection = CreateConnection();

            if (pl.IsDefault)
                await connection.ExecuteAsync(
                    "UPDATE dbo.PriceLists SET IsDefault = 0 WHERE IsDefault = 1 AND PriceListID != @ID",
                    new { ID = pl.PriceListID });

            var sql = @"UPDATE dbo.PriceLists SET
                            PriceListCode=@PriceListCode, PriceListNameAr=@PriceListNameAr,
                            PriceListNameEn=@PriceListNameEn, PriceListType=@PriceListType,
                            CurrencyID=NULLIF(@CurrencyID, 0), DiscountPercent=@DiscountPercent,
                            IsDefault=@IsDefault, Notes=@Notes,
                            ModifiedBy=@UserID, ModifiedDate=GETDATE()
                        WHERE PriceListID=@PriceListID";

            await connection.ExecuteAsync(sql, new
            {
                pl.PriceListID, pl.PriceListCode, pl.PriceListNameAr, pl.PriceListNameEn,
                pl.PriceListType, pl.CurrencyID, pl.DiscountPercent, pl.IsDefault, pl.Notes,
                UserID = userId
            });

            await _audit.WriteAuditLogAsync(userId, 2, "PriceLists", pl.PriceListID.ToString(),
                moduleName: "SCR_PRICELISTS",
                description: $"تعديل قائمة أسعار: {pl.PriceListNameAr}");
        }

        public async Task<(bool Success, string Message)> DeletePriceListAsync(int priceListId, int userId)
        {
            await RequirePriceListPermissionAsync(userId, p => p.CanDelete, "ليس لديك صلاحية حذف قوائم الأسعار.");
            using var connection = CreateConnection();

            var custCount = await connection.QueryFirstOrDefaultAsync<int>(
                "SELECT COUNT(*) FROM dbo.Customers WHERE PriceListID=@ID AND IsActive=1",
                new { ID = priceListId });
            if (custCount > 0)
                return (false, $"لا يمكن حذف القائمة لوجود {custCount} عميل مرتبط بها");

            var isDefault = await connection.QueryFirstOrDefaultAsync<bool>(
                "SELECT IsDefault FROM dbo.PriceLists WHERE PriceListID=@ID",
                new { ID = priceListId });
            if (isDefault)
                return (false, "لا يمكن حذف القائمة الافتراضية");

            var plName = await connection.QueryFirstOrDefaultAsync<string>(
                "SELECT PriceListNameAr FROM dbo.PriceLists WHERE PriceListID=@ID",
                new { ID = priceListId });

            await connection.ExecuteAsync(
                "UPDATE dbo.PriceLists SET IsActive=0, ModifiedBy=@UserID, ModifiedDate=GETDATE() WHERE PriceListID=@ID",
                new { ID = priceListId, UserID = userId });

            await _audit.WriteAuditLogAsync(userId, 3, "PriceLists", priceListId.ToString(),
                moduleName: "SCR_PRICELISTS", description: $"حذف قائمة أسعار: {plName}");

            return (true, "تم حذف القائمة بنجاح");
        }

        // ==========================================
        // تفاصيل القائمة (الأصناف والأسعار)
        // ==========================================
        public async Task<List<PriceListDetailDto>> GetPriceListDetailsAsync(int priceListId)
        {
            await RequireCurrentPriceListPermissionAsync(p => p.CanView, "ليس لديك صلاحية عرض تفاصيل قوائم الأسعار.");
            using var connection = CreateConnection();
            var sql = @"SELECT 
                            d.PriceDetailID, d.PriceListID, d.ItemID,
                            i.ItemCode, i.ItemNameAr, d.UnitID, u.UnitNameAr AS UnitName,
                            d.UnitPrice, ISNULL(d.MinQty, 1) AS MinQty,
                            d.MaxQty,
                            ISNULL(d.DiscountPercent, 0) AS DiscountPercent,
                            d.StartDate, d.EndDate,
                            ISNULL(d.MinSellingPrice, 0) AS MinSellingPrice,
                            d.IsActive, d.CreatedDate
                        FROM dbo.PriceListDetails d
                        INNER JOIN dbo.Items i ON d.ItemID = i.ItemID
                        INNER JOIN dbo.Units u ON d.UnitID = u.UnitID
                        WHERE d.PriceListID = @PriceListID
                        ORDER BY i.ItemNameAr, d.MinQty, d.MaxQty";
            var result = await connection.QueryAsync<PriceListDetailDto>(sql, new { PriceListID = priceListId });
            return result.ToList();
        }

        public async Task<int> InsertPriceDetailAsync(PriceListDetailEditDto detail, int userId)
        {
            await RequirePriceListPermissionAsync(userId, p => p.CanAdd, "ليس لديك صلاحية إضافة أسعار إلى القائمة.");
            using var connection = CreateConnection();
            var sql = @"INSERT INTO dbo.PriceListDetails
                        (PriceListID, ItemID, UnitID, UnitPrice, MinQty, MaxQty,
                         DiscountPercent, StartDate, EndDate, MinSellingPrice, IsActive, CreatedDate)
                        VALUES
                        (@PriceListID, @ItemID, @UnitID, @UnitPrice, @MinQty, @MaxQty,
                         @DiscountPercent, @StartDate, @EndDate, @MinSellingPrice, @IsActive, GETDATE());
                        SELECT CAST(SCOPE_IDENTITY() AS INT);";

            var newId = await connection.ExecuteScalarAsync<int>(sql, detail);

            await _audit.WriteAuditLogAsync(userId, 1, "PriceListDetails", newId.ToString(),
                moduleName: "SCR_PRICELISTS",
                description: $"إضافة سعر صنف في قائمة {detail.PriceListID}");

            return newId;
        }

        public async Task UpdatePriceDetailAsync(PriceListDetailEditDto detail, int userId)
        {
            await RequirePriceListPermissionAsync(userId, p => p.CanEdit, "ليس لديك صلاحية تعديل أسعار القائمة.");
            using var connection = CreateConnection();
            var sql = @"UPDATE dbo.PriceListDetails SET
                            ItemID=@ItemID, UnitID=@UnitID,
                            UnitPrice=@UnitPrice, MinQty=@MinQty, MaxQty=@MaxQty,
                            DiscountPercent=@DiscountPercent, StartDate=@StartDate, EndDate=@EndDate,
                            MinSellingPrice=@MinSellingPrice, IsActive=@IsActive
                        WHERE PriceDetailID=@PriceDetailID";

            await connection.ExecuteAsync(sql, detail);

            await _audit.WriteAuditLogAsync(userId, 2, "PriceListDetails", detail.PriceDetailID.ToString(),
                moduleName: "SCR_PRICELISTS",
                description: $"تعديل سعر صنف في قائمة {detail.PriceListID}");
        }

        public async Task DeletePriceDetailAsync(int priceDetailId, int userId)
        {
            await RequirePriceListPermissionAsync(userId, p => p.CanDelete, "ليس لديك صلاحية حذف أسعار القائمة.");
            using var connection = CreateConnection();
            await connection.ExecuteAsync(
                "UPDATE dbo.PriceListDetails SET IsActive=0 WHERE PriceDetailID=@ID",
                new { ID = priceDetailId });

            await _audit.WriteAuditLogAsync(userId, 3, "PriceListDetails", priceDetailId.ToString(),
                moduleName: "SCR_PRICELISTS", description: $"حذف سعر صنف رقم: {priceDetailId}");
        }

        // شبكة كل المنتجات التامة النشطة مع سعرها الحالي في القائمة (إن وجد).
        // تُحرَّر في الشبكة السعر الأساسي بالوحدة الأساسية فقط؛ شرائح الكمية
        // والوحدات الأخرى تبقى من شاشة التفاصيل ولا تمسها الشبكة.
        public async Task<List<PriceListProductGridDto>> GetPriceListProductGridAsync(int priceListId)
        {
            await RequireCurrentPriceListPermissionAsync(p => p.CanView, "ليس لديك صلاحية عرض أسعار القائمة.");
            using var connection = CreateConnection();
            var sql = @"
SELECT
    ISNULL(d.PriceDetailID, 0) AS PriceDetailID,
    i.ItemID, i.ItemCode, i.ItemNameAr,
    i.CategoryID, ISNULL(c.CategoryNameAr, N'بدون تصنيف') AS CategoryName,
    i.PrimaryUnitID AS UnitID, ISNULL(u.UnitNameAr, N'') AS UnitName,
    ISNULL(i.DefaultSellingPrice, 0) AS DefaultSellingPrice,
    d.UnitPrice,
    ISNULL(d.DiscountPercent, 0) AS DiscountPercent,
    ISNULL(d.MinSellingPrice, 0) AS MinSellingPrice
FROM dbo.Items i
LEFT JOIN dbo.ItemCategories c ON c.CategoryID = i.CategoryID
LEFT JOIN dbo.Units u ON u.UnitID = i.PrimaryUnitID
OUTER APPLY
(
    SELECT TOP (1) pd.PriceDetailID, pd.UnitPrice, pd.DiscountPercent, pd.MinSellingPrice
    FROM dbo.PriceListDetails pd
    WHERE pd.PriceListID = @PriceListID
      AND pd.ItemID = i.ItemID
      AND pd.UnitID = i.PrimaryUnitID
      AND ISNULL(pd.IsActive, 0) <> 0
      AND ISNULL(pd.MinQty, 1) <= 1
      AND (pd.MaxQty IS NULL OR pd.MaxQty >= 1)
      AND (pd.StartDate IS NULL OR CONVERT(date, pd.StartDate) <= CONVERT(date, GETDATE()))
      AND (pd.EndDate IS NULL OR CONVERT(date, pd.EndDate) >= CONVERT(date, GETDATE()))
    ORDER BY ISNULL(pd.MinQty, 1) DESC, pd.PriceDetailID DESC
) d
WHERE i.IsActive = 1 AND i.ItemType = 4
ORDER BY c.CategoryNameAr, i.ItemNameAr";
            return (await connection.QueryAsync<PriceListProductGridDto>(
                sql, new { PriceListID = priceListId })).ToList();
        }

        public async Task<(int Saved, int Cleared)> SavePriceListProductGridAsync(
            int priceListId, List<PriceListProductGridDto> rows, int userId)
        {
            rows ??= new();
            if (rows.Any(r => r.UnitPrice is < 0 || r.DiscountPercent < 0 || r.DiscountPercent > 100 || r.MinSellingPrice < 0))
                throw new InvalidOperationException("راجع الأسعار: لا سعر سالب، والخصم بين 0 و100، وأقل سعر بيع لا يكون سالبًا.");

            var inserts = rows.Where(r => r.PriceDetailID <= 0 && r.UnitPrice is > 0).ToList();
            var updates = rows.Where(r => r.PriceDetailID > 0).ToList();
            if (inserts.Any())
                await RequirePriceListPermissionAsync(userId, p => p.CanAdd, "ليس لديك صلاحية إضافة أسعار إلى القائمة.");
            if (updates.Any())
                await RequirePriceListPermissionAsync(userId, p => p.CanEdit, "ليس لديك صلاحية تعديل أسعار القائمة.");
            if (!inserts.Any() && !updates.Any()) return (0, 0);

            using var connection = CreateConnection();
            await connection.OpenAsync();
            using var transaction = connection.BeginTransaction();
            try
            {
                var listActive = await connection.QueryFirstOrDefaultAsync<int?>(
                    "SELECT CASE WHEN IsActive = 1 THEN 1 ELSE 0 END FROM dbo.PriceLists WHERE PriceListID = @ID",
                    new { ID = priceListId }, transaction);
                if (listActive != 1)
                    throw new InvalidOperationException("قائمة الأسعار غير موجودة أو غير نشطة.");

                var saved = 0;
                var cleared = 0;
                foreach (var row in rows)
                {
                    var validItem = await connection.QueryFirstOrDefaultAsync<int?>(
                        @"SELECT CASE WHEN IsActive = 1 AND ItemType = 4 AND PrimaryUnitID = @UnitID THEN 1 ELSE 0 END
                          FROM dbo.Items WHERE ItemID = @ItemID",
                        new { row.ItemID, row.UnitID }, transaction);
                    if (validItem != 1)
                        throw new InvalidOperationException($"المنتج {row.ItemNameAr} غير صالح أو تغيرت وحدته الأساسية؛ أعد فتح الشبكة.");

                    if (row.PriceDetailID > 0)
                    {
                        if (row.UnitPrice is > 0)
                        {
                            saved += await connection.ExecuteAsync(@"
UPDATE dbo.PriceListDetails
SET UnitPrice = @UnitPrice, DiscountPercent = @DiscountPercent,
    MinSellingPrice = @MinSellingPrice, IsActive = 1
WHERE PriceDetailID = @PriceDetailID AND PriceListID = @PriceListID AND ItemID = @ItemID",
                                new { row.PriceDetailID, PriceListID = priceListId, row.ItemID, row.UnitPrice, row.DiscountPercent, row.MinSellingPrice },
                                transaction);
                        }
                        else
                        {
                            cleared += await connection.ExecuteAsync(@"
UPDATE dbo.PriceListDetails SET IsActive = 0
WHERE PriceDetailID = @PriceDetailID AND PriceListID = @PriceListID AND ItemID = @ItemID",
                                new { row.PriceDetailID, PriceListID = priceListId, row.ItemID }, transaction);
                        }
                    }
                    else if (row.UnitPrice is > 0)
                    {
                        saved += await connection.ExecuteAsync(@"
INSERT INTO dbo.PriceListDetails
    (PriceListID, ItemID, UnitID, UnitPrice, MinQty, MaxQty,
     DiscountPercent, StartDate, EndDate, MinSellingPrice, IsActive, CreatedDate)
VALUES
    (@PriceListID, @ItemID, @UnitID, @UnitPrice, 1, NULL,
     @DiscountPercent, NULL, NULL, @MinSellingPrice, 1, GETDATE())",
                            new { PriceListID = priceListId, row.ItemID, row.UnitID, row.UnitPrice, row.DiscountPercent, row.MinSellingPrice },
                            transaction);
                    }
                }

                transaction.Commit();
                await _audit.WriteAuditLogAsync(userId, 2, "PriceListDetails", priceListId.ToString(),
                    moduleName: "SCR_PRICELISTS",
                    description: $"إدخال أسعار منتجات قائمة {priceListId}: حُفظ {saved} وأُلغي {cleared}");
                return (saved, cleared);
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }

        // ==========================================
        // جلب الأصناف التامة للقائمة المنسدلة
        // ==========================================
        public async Task<List<LookupDto>> GetFinishedItemsAsync()
        {
            await RequireCurrentPriceListPermissionAsync(p => p.CanView, "ليس لديك صلاحية عرض بيانات قوائم الأسعار.");
            using var connection = CreateConnection();
            var sql = @"SELECT ItemID AS Id, ItemNameAr + ' (' + ItemCode + ')' AS Name
                        FROM dbo.Items WHERE IsActive = 1 AND ItemType = 4
                        ORDER BY ItemNameAr";
            var result = await connection.QueryAsync<LookupDto>(sql);
            return result.ToList();
        }

        public static string GetPriceListTypeName(int type)
        {
            return type switch
            {
                1 => "جملة",
                2 => "نص جملة",
                3 => "تجزئة",
                4 => "خاص",
                _ => "غير محدد"
            };
        }
    }
}