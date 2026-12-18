using System.Data;
using ClosedXML.Excel;
using Dapper;

namespace YKCoatings.Services
{
    public partial class MaterialIssueService : BaseDbService
    {
        private readonly AuditService _audit;
        private readonly NotificationService _notification;
        private readonly ModuleAuthorizationService _authorization;

        private sealed class IssueApproveHeadDto
        {
            public int IssueID { get; set; }
            public string IssueNumber { get; set; } = "";
            public DateTime IssueDate { get; set; }
            public string? Notes { get; set; }
            public int IssueStatus { get; set; }
            public int? ProductionOrderID { get; set; }
            public int? DepartmentID { get; set; }
            public int? CostCenterID { get; set; }
            public int WarehouseID { get; set; }
            public int IssueType { get; set; }
            public int? CreatedBy { get; set; }
        }

        private sealed class IssueApproveDetailDto
        {
            public int IssueDetailID { get; set; }
            public int LineNumber { get; set; }
            public int? POMaterialID { get; set; }
            public int ItemID { get; set; }
            public int UnitID { get; set; }
            public decimal IssuedQty { get; set; }
            public decimal UnitCost { get; set; }
            public string? BatchNumber { get; set; }
            public DateTime? ExpiryDate { get; set; }
            public string? Notes { get; set; }
        }

        private sealed class POMaterialIssueState
        {
            public int POMaterialID { get; set; }
            public int ProductionOrderID { get; set; }
            public int ItemID { get; set; }
            public int UnitID { get; set; }
            public decimal RequiredQty { get; set; }
            public decimal AlreadyIssuedQty { get; set; }
        }

        private sealed class InventoryBalanceDto
        {
            public int BalanceID { get; set; }
            public int ItemID { get; set; }
            public int WarehouseID { get; set; }
            public decimal CurrentQty { get; set; }
            public decimal ReservedQty { get; set; }
            public decimal AvailableQty { get; set; }
            public decimal AverageCost { get; set; }
            public decimal TotalValue { get; set; }
        }

        public MaterialIssueService(
            IConfiguration configuration,
            AuditService audit,
            NotificationService notification,
            ModuleAuthorizationService authorization)
            : base(configuration)
        {
            _audit = audit;
            _notification = notification;
            _authorization = authorization;
        }

        // ==========================================
        // قائمة أذون الصرف
        // ==========================================
        public async Task<List<MaterialIssueListDto>> GetListAsync(
            string? search = null,
            int? statusFilter = null,
            DateTime? fromDate = null,
            DateTime? toDate = null)
        {
            await _authorization.RequireCurrentUserPermissionAsync("SCR_MATISS", p => p.CanView, "لا تملك صلاحية عرض أذون صرف التصنيع.");

            using var connection = CreateConnection();

            var sql = @"
SELECT
    n.IssueID AS MaterialIssueID,
    n.IssueNumber,
    n.IssueDate,
    ISNULL(n.ProductionOrderID, 0) AS ProductionOrderID,
    ISNULL(po.OrderNumber, N'صرف مستقل') AS OrderNumber,
    ISNULL(i.ItemNameAr, ISNULL(dep.DepartmentNameAr, ISNULL(cc.CostCenterNameAr, N''))) AS ProductName,
    n.DepartmentID,
    ISNULL(dep.DepartmentNameAr, N'') AS DepartmentName,
    n.CostCenterID,
    ISNULL(cc.CostCenterNameAr, N'') AS CostCenterName,
    n.WarehouseID AS SourceWarehouseID,
    w.WarehouseNameAr AS WarehouseName,
    n.IssueStatus,
    CASE n.IssueStatus
        WHEN 1 THEN N'مسودة'
        WHEN 2 THEN N'معتمد'
        WHEN 3 THEN N'ملغي'
    END AS StatusName,
    ISNULL(ag.TotalItems, 0) AS TotalItems,
    ISNULL(ag.TotalQty, 0) AS TotalQty,
    ISNULL(ag.TotalCost, 0) AS TotalCost,
    ISNULL(uc.FullName, N'') AS CreatedByName
FROM dbo.MaterialIssueNotes n
LEFT JOIN dbo.ProductionOrders po ON n.ProductionOrderID = po.ProductionOrderID
LEFT JOIN dbo.Items i ON po.ProductItemID = i.ItemID
LEFT JOIN dbo.Departments dep ON n.DepartmentID = dep.DepartmentID
LEFT JOIN dbo.CostCenters cc ON n.CostCenterID = cc.CostCenterID
INNER JOIN dbo.Warehouses w ON n.WarehouseID = w.WarehouseID
LEFT JOIN dbo.SystemUsers uc ON n.CreatedBy = uc.UserID
LEFT JOIN (
    SELECT
        IssueID,
        COUNT(DISTINCT ItemID) AS TotalItems,
        SUM(IssuedQty) AS TotalQty,
        SUM(ISNULL(LineCost, IssuedQty * ISNULL(UnitCost, 0))) AS TotalCost
    FROM dbo.MaterialIssueDetails
    GROUP BY IssueID
) ag ON n.IssueID = ag.IssueID
WHERE 1 = 1
    AND (@StatusFilter IS NULL OR n.IssueStatus = @StatusFilter)
    AND (@FromDate IS NULL OR n.IssueDate >= @FromDate)
    AND (@ToDate IS NULL OR n.IssueDate <= @ToDate)
    AND (
        @Search IS NULL OR @Search = N'' OR
        n.IssueNumber LIKE N'%' + @Search + N'%' OR
        po.OrderNumber LIKE N'%' + @Search + N'%' OR
        i.ItemNameAr LIKE N'%' + @Search + N'%' OR
        dep.DepartmentNameAr LIKE N'%' + @Search + N'%' OR
        cc.CostCenterNameAr LIKE N'%' + @Search + N'%'
    )
ORDER BY n.IssueDate DESC, n.IssueID DESC";

            var result = await connection.QueryAsync<MaterialIssueListDto>(sql, new
            {
                Search = search,
                StatusFilter = statusFilter,
                FromDate = fromDate,
                ToDate = toDate
            });

            return result.ToList();
        }

        // ==========================================
        // جلب إذن صرف واحد
        // ==========================================
        public async Task<MaterialIssueEditDto?> GetByIdAsync(int id)
        {
            await _authorization.RequireCurrentUserPermissionAsync("SCR_MATISS", p => p.CanView, "لا تملك صلاحية عرض أذون صرف التصنيع.");

            using var connection = CreateConnection();

            var sql = @"
SELECT
    n.IssueID AS MaterialIssueID,
    n.IssueNumber,
    n.IssueDate,
    ISNULL(n.ProductionOrderID, 0) AS ProductionOrderID,
    ISNULL(po.OrderNumber, N'صرف مستقل') AS OrderNumber,
    ISNULL(i.ItemNameAr, ISNULL(dep.DepartmentNameAr, ISNULL(cc.CostCenterNameAr, N''))) AS ProductName,
    n.DepartmentID,
    ISNULL(dep.DepartmentNameAr, N'') AS DepartmentName,
    n.CostCenterID,
    ISNULL(cc.CostCenterNameAr, N'') AS CostCenterName,
    n.WarehouseID AS SourceWarehouseID,
    w.WarehouseNameAr AS WarehouseName,
    n.IssueStatus,
    n.IssueType,
    n.IssuedBy,
    n.ReceivedBy,
    n.ApprovedBy,
    n.ApprovedDate,
    n.Notes,
    ISNULL(ag.TotalItems, 0) AS TotalItems,
    ISNULL(ag.TotalQty, 0) AS TotalQty,
    ISNULL(ag.TotalCost, 0) AS TotalCost
FROM dbo.MaterialIssueNotes n
LEFT JOIN dbo.ProductionOrders po ON n.ProductionOrderID = po.ProductionOrderID
LEFT JOIN dbo.Items i ON po.ProductItemID = i.ItemID
LEFT JOIN dbo.Departments dep ON n.DepartmentID = dep.DepartmentID
LEFT JOIN dbo.CostCenters cc ON n.CostCenterID = cc.CostCenterID
INNER JOIN dbo.Warehouses w ON n.WarehouseID = w.WarehouseID
LEFT JOIN (
    SELECT
        IssueID,
        COUNT(DISTINCT ItemID) AS TotalItems,
        SUM(IssuedQty) AS TotalQty,
        SUM(ISNULL(LineCost, IssuedQty * ISNULL(UnitCost, 0))) AS TotalCost
    FROM dbo.MaterialIssueDetails
    GROUP BY IssueID
) ag ON n.IssueID = ag.IssueID
WHERE n.IssueID = @ID";

            return await connection.QueryFirstOrDefaultAsync<MaterialIssueEditDto>(
                sql, new { ID = id });
        }

        // ==========================================
        // تفاصيل إذن الصرف
        // ==========================================
        public async Task<List<MaterialIssueDetailDto>> GetDetailsAsync(int issueId)
        {
            await _authorization.RequireCurrentUserPermissionAsync("SCR_MATISS", p => p.CanView, "لا تملك صلاحية عرض تفاصيل إذن الصرف.");

            using var connection = CreateConnection();

            var sql = @"
SELECT
    d.IssueDetailID,
    d.IssueID AS MaterialIssueID,
    d.LineNumber,
    d.ItemID,
    i.ItemCode,
    i.ItemNameAr AS ItemName,
    d.UnitID,
    u.UnitNameAr AS UnitName,
    CASE WHEN ISNULL(pom.MaterialType, 0) = 1 AND i.ItemType = 4 THEN 3
         WHEN pom.MaterialType IS NOT NULL THEN pom.MaterialType
         WHEN i.ItemType = 1 THEN 1
         WHEN i.ItemType = 2 THEN 2
         WHEN i.ItemType IN (3, 4) THEN 3
         ELSE 0 END AS MaterialType,
    CASE
        WHEN ISNULL(pom.MaterialType, 0) = 1 AND i.ItemType = 4 THEN N'منتج تام'
        WHEN ISNULL(pom.MaterialType, 0) = 1 THEN N'مادة خام'
        WHEN ISNULL(pom.MaterialType, 0) = 2 THEN N'مادة تعبئة'
        WHEN pom.MaterialType IS NULL AND i.ItemType = 1 THEN N'مادة خام'
        WHEN pom.MaterialType IS NULL AND i.ItemType = 2 THEN N'مادة تعبئة'
        WHEN pom.MaterialType IS NULL AND i.ItemType IN (3, 4) THEN N'منتج تام'
        ELSE N'غير معروف'
    END AS MaterialTypeName,
    ISNULL(pom.RequiredQty, d.IssuedQty) AS RequiredQty,
    ISNULL(pom.IssuedQty, 0) AS IssuedQty,
    d.IssuedQty AS IssueQty,
    ISNULL(d.UnitCost, 0) AS UnitCost,
    ISNULL(d.LineCost, 0) AS LineCost,
    d.POMaterialID,
    d.BatchNumber,
    d.ExpiryDate,
    d.Notes,
    ISNULL((SELECT SUM(b.AvailableQty) FROM dbo.InventoryBalance b WHERE b.ItemID = d.ItemID), 0) AS AvailableStock
FROM dbo.MaterialIssueDetails d
INNER JOIN dbo.Items i ON d.ItemID = i.ItemID
INNER JOIN dbo.Units u ON d.UnitID = u.UnitID
LEFT JOIN dbo.ProductionOrderMaterials pom ON d.POMaterialID = pom.POMaterialID
WHERE d.IssueID = @IssueID
ORDER BY d.LineNumber";

            var result = await connection.QueryAsync<MaterialIssueDetailDto>(
                sql, new { IssueID = issueId });

            return result.ToList();
        }

        // ==========================================
        // المواد المعلقة من أمر التصنيع
        // ==========================================
        public async Task<List<PendingMaterialDto>> GetPendingMaterialsAsync(int productionOrderId)
        {
            await _authorization.RequireCurrentUserPermissionAsync("SCR_MATISS", p => p.CanView, "لا تملك صلاحية عرض مواد أمر التصنيع.");

            using var connection = CreateConnection();

            var sql = @"
SELECT
    pom.POMaterialID,
    pom.ItemID,
    i.ItemCode,
    i.ItemNameAr AS ItemName,
    pom.UnitID,
    u.UnitNameAr AS UnitName,
    CASE WHEN pom.MaterialType = 1 AND i.ItemType = 4 THEN 3 ELSE pom.MaterialType END AS MaterialType,
    CASE
        WHEN pom.MaterialType = 1 AND i.ItemType = 4 THEN N'منتج تام'
        WHEN pom.MaterialType = 1 THEN N'مادة خام'
        WHEN pom.MaterialType = 2 THEN N'مادة تعبئة'
        ELSE N'غير معروف'
    END AS MaterialTypeName,
    pom.RequiredQty,
    ISNULL(pom.IssuedQty, 0) AS AlreadyIssuedQty,
    COALESCE(NULLIF(pom.UnitCost, 0), i.AverageCost, 0) AS UnitCost
FROM dbo.ProductionOrderMaterials pom
INNER JOIN dbo.Items i ON pom.ItemID = i.ItemID
INNER JOIN dbo.Units u ON pom.UnitID = u.UnitID
WHERE pom.ProductionOrderID = @OrderID
  AND pom.RequiredQty > ISNULL(pom.IssuedQty, 0)
ORDER BY pom.MaterialType, pom.LineNumber";

            var result = await connection.QueryAsync<PendingMaterialDto>(
                sql, new { OrderID = productionOrderId });

            return result.ToList();
        }

        public async Task<List<int>> GetDraftIssueIdsForOrderAsync(int productionOrderId)
        {
            await _authorization.RequireCurrentUserPermissionAsync("SCR_MATISS", p => p.CanView,
                "لا تملك صلاحية عرض أذون الصرف.");
            if (productionOrderId <= 0) return new List<int>();

            using var connection = CreateConnection();
            var ids = await connection.QueryAsync<int>(@"
SELECT IssueID
FROM dbo.MaterialIssueNotes
WHERE ProductionOrderID=@ProductionOrderID AND IssueStatus=1
ORDER BY IssueID DESC",
                new { ProductionOrderID = productionOrderId });
            return ids.ToList();
        }

        // ==========================================
        // نوع الصرف المقترح
        // ==========================================
        public async Task<int> GetSuggestedIssueTypeAsync(int productionOrderId, int excludeIssueId = 0)
        {
            await _authorization.RequireCurrentUserPermissionAsync("SCR_MATISS", p => p.CanView, "لا تملك صلاحية عرض أذون الصرف.");

            using var connection = CreateConnection();

            var count = await connection.ExecuteScalarAsync<int>(
                @"SELECT COUNT(*)
                  FROM dbo.MaterialIssueNotes
                  WHERE ProductionOrderID = @ProductionOrderID
                    AND IssueStatus <> 3
                    AND IssueID <> @ExcludeIssueID",
                new
                {
                    ProductionOrderID = productionOrderId,
                    ExcludeIssueID = excludeIssueId
                });

            return count > 0 ? 2 : 1;
        }

        // ==========================================
        // إضافة إذن صرف جديد
        // ==========================================
        public async Task<int> InsertAsync(
            MaterialIssueEditDto header,
            List<MaterialIssueDetailDto> details,
            int userId)
        {
            await _authorization.RequireUserPermissionAsync(userId, "SCR_MATISS", p => p.CanAdd,
                "لا تملك صلاحية إنشاء أذون الصرف.");

            using var connection = CreateConnection();
            await connection.OpenAsync();
            using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);

            try
            {
                var isStandalone = header.ProductionOrderID <= 0;
                if (isStandalone)
                    await ValidateStandaloneDraftAsync(connection, transaction, header, details);
                else
                    await ValidateIssueDraftAsync(
                        connection, transaction, header.ProductionOrderID, header.SourceWarehouseID, details,
                        requireSingleDraft: true);
                var issueNumber = await GenerateIssueNumberAsync(connection, transaction);

                var sql = @"
INSERT INTO dbo.MaterialIssueNotes
(
    IssueNumber, IssueDate, ProductionOrderID, DepartmentID, CostCenterID, WarehouseID,
    IssueType, IssueStatus, IssuedBy, ReceivedBy,
    Notes, CreatedBy, CreatedDate
)
VALUES
(
    @IssueNumber, @IssueDate, @ProductionOrderID, @DepartmentID, @CostCenterID, @WarehouseID,
    @IssueType, 1, NULLIF(@IssuedBy, 0), NULLIF(@ReceivedBy, 0),
    @Notes, @UserID, GETDATE()
);
SELECT CAST(SCOPE_IDENTITY() AS INT);";

                var newId = await connection.ExecuteScalarAsync<int>(sql, new
                {
                    IssueNumber = issueNumber,
                    header.IssueDate,
                    ProductionOrderID = isStandalone ? (int?)null : header.ProductionOrderID,
                    DepartmentID = isStandalone ? header.DepartmentID : null,
                    CostCenterID = isStandalone ? header.CostCenterID : null,
                    WarehouseID = header.SourceWarehouseID,
                    IssueType = isStandalone ? 3 : header.IssueType,
                    header.IssuedBy,
                    header.ReceivedBy,
                    header.Notes,
                    UserID = userId
                }, transaction);

                await InsertDetailsAsync(connection, transaction, newId, details);
                await _notification.CreateForPermissionHoldersAsync(
                    connection, transaction, notificationType: 1,
                    title: $"إذن صرف بانتظار الاعتماد #{issueNumber}",
                    message: isStandalone
                        ? $"تم إنشاء إذن صرف مستقل رقم {issueNumber} ويحتاج إلى مراجعة"
                        : $"تم إنشاء إذن صرف مكونات التصنيع رقم {issueNumber} ويحتاج إلى مراجعة",
                    priority: 2, permissionModuleCode: "SCR_MATISS",
                    requiredPermission: ModulePermissionRequirement.Approve,
                    relatedModule: "SCR_MATISS", relatedRecordId: newId, createdBy: userId);

                transaction.Commit();

                await _audit.WriteAuditLogAsync(
                    userId: userId,
                    actionType: 1,
                    tableName: "MaterialIssueNotes",
                    recordId: newId.ToString(),
                    moduleName: "SCR_MATISS",
                    description: isStandalone
                        ? $"إنشاء إذن صرف مستقل: {issueNumber}"
                        : $"إنشاء إذن صرف مكونات تصنيع: {issueNumber}"
                );

                return newId;
            }
            catch
            {
                try { transaction.Rollback(); } catch { }
                throw;
            }
        }

        // ==========================================
        // تعديل إذن صرف قائم
        // ==========================================
        public async Task UpdateAsync(
            MaterialIssueEditDto header,
            List<MaterialIssueDetailDto> details,
            int userId)
        {
            await _authorization.RequireUserPermissionAsync(userId, "SCR_MATISS", p => p.CanEdit,
                "لا تملك صلاحية تعديل أذون الصرف.");

            using var connection = CreateConnection();
            await connection.OpenAsync();
            using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);

            try
            {
                var current = await connection.QueryFirstOrDefaultAsync<IssueApproveHeadDto>(
                    @"SELECT IssueID,IssueNumber,IssueDate,Notes,IssueStatus,ProductionOrderID,DepartmentID,CostCenterID,WarehouseID,IssueType,CreatedBy
                      FROM dbo.MaterialIssueNotes WITH (UPDLOCK,HOLDLOCK)
                      WHERE IssueID=@IssueID",
                    new { IssueID = header.MaterialIssueID }, transaction);

                if (current is null)
                    throw new InvalidOperationException("إذن الصرف غير موجود");
                if (current.IssueStatus != 1)
                    throw new InvalidOperationException("لا يمكن تعديل إذن صرف غير مسودة");
                var isStandalone = !current.ProductionOrderID.HasValue;
                if (isStandalone != (header.ProductionOrderID <= 0))
                    throw new InvalidOperationException("لا يمكن تغيير نوع إذن قائم بين صرف بأمر تصنيع وصرف مستقل");
                if (!isStandalone && header.ProductionOrderID != current.ProductionOrderID!.Value)
                    throw new InvalidOperationException("لا يمكن تغيير أمر التصنيع المرتبط بإذن قائم");

                if (isStandalone)
                    await ValidateStandaloneDraftAsync(connection, transaction, header, details);
                else
                    await ValidateIssueDraftAsync(
                        connection, transaction, current.ProductionOrderID!.Value, header.SourceWarehouseID, details);

                var changed = await connection.ExecuteAsync(@"
UPDATE dbo.MaterialIssueNotes SET
    IssueDate = @IssueDate,
    DepartmentID = @DepartmentID,
    CostCenterID = @CostCenterID,
    WarehouseID = @WarehouseID,
    IssueType = @IssueType,
    IssuedBy = NULLIF(@IssuedBy, 0),
    ReceivedBy = NULLIF(@ReceivedBy, 0),
    Notes = @Notes,
    ModifiedBy = @UserID,
    ModifiedDate = GETDATE()
WHERE IssueID = @IssueID AND IssueStatus=1",
                    new
                    {
                        IssueID = header.MaterialIssueID,
                        header.IssueDate,
                        DepartmentID = isStandalone ? header.DepartmentID : current.DepartmentID,
                        CostCenterID = isStandalone ? header.CostCenterID : current.CostCenterID,
                        WarehouseID = header.SourceWarehouseID,
                        IssueType = isStandalone ? 3 : header.IssueType,
                        header.IssuedBy,
                        header.ReceivedBy,
                        header.Notes,
                        UserID = userId
                    }, transaction);
                if (changed != 1)
                    throw new InvalidOperationException("تغيرت حالة الإذن؛ أعد تحميله قبل التعديل");

                await connection.ExecuteAsync(
                    @"DELETE FROM dbo.MaterialIssueDetails WHERE IssueID=@IssueID",
                    new { IssueID = header.MaterialIssueID }, transaction);
                await InsertDetailsAsync(connection, transaction, header.MaterialIssueID, details);
                transaction.Commit();

                await _audit.WriteAuditLogAsync(
                    userId: userId,
                    actionType: 2,
                    tableName: "MaterialIssueNotes",
                    recordId: header.MaterialIssueID.ToString(),
                    moduleName: "SCR_MATISS",
                    description: $"تعديل إذن صرف مكونات تصنيع: {header.IssueNumber}"
                );
            }
            catch
            {
                try { transaction.Rollback(); } catch { }
                throw;
            }
        }

        // ==========================================
        // اعتماد إذن الصرف
        // ==========================================
        public async Task<(bool Success, string Message)> ApproveAsync(int issueId, int userId)
        {
            await _authorization.RequireUserPermissionAsync(userId, "SCR_MATISS", p => p.CanApprove,
                "لا تملك صلاحية اعتماد أذون الصرف.");

            using var connection = CreateConnection();
            await connection.OpenAsync();
            using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
            IssueApproveHeadDto? approvedIssue = null;

            try
            {
                approvedIssue = await connection.QueryFirstOrDefaultAsync<IssueApproveHeadDto>(
                    @"SELECT IssueID,IssueNumber,IssueDate,Notes,IssueStatus,ProductionOrderID,DepartmentID,CostCenterID,WarehouseID,IssueType,CreatedBy
                      FROM dbo.MaterialIssueNotes WITH (UPDLOCK,HOLDLOCK)
                      WHERE IssueID=@ID",
                    new { ID = issueId }, transaction);
                if (approvedIssue is null)
                    return (false, "إذن الصرف غير موجود");
                if (approvedIssue.IssueStatus != 1)
                    return (false, "لا يمكن اعتماد إذن غير مسودة");
                var isStandalone = !approvedIssue.ProductionOrderID.HasValue;

                var approverEmployeeId = await connection.ExecuteScalarAsync<int?>(
                    "SELECT EmployeeID FROM dbo.SystemUsers WITH (UPDLOCK,HOLDLOCK) WHERE UserID=@UserID",
                    new { UserID = userId }, transaction);
                if (!approverEmployeeId.HasValue || approverEmployeeId.Value <= 0)
                    return (false, "لا يمكن اعتماد إذن الصرف لأن المستخدم الحالي غير مرتبط بموظف.");

                if (!isStandalone)
                {
                    var orderStatus = await connection.ExecuteScalarAsync<int?>(
                        @"SELECT OrderStatus
                          FROM dbo.ProductionOrders WITH (UPDLOCK,HOLDLOCK)
                          WHERE ProductionOrderID=@ProductionOrderID",
                        new { approvedIssue.ProductionOrderID }, transaction);
                    if (!orderStatus.HasValue || orderStatus.Value is < 2 or > 4)
                        return (false, "لا يمكن صرف مواد لأمر تصنيع غير نشط أو ملغى");
                }

                var warehouseIsActive = await connection.ExecuteScalarAsync<int>(
                    @"SELECT COUNT(*) FROM dbo.Warehouses WITH (UPDLOCK,HOLDLOCK)
                      WHERE WarehouseID=@WarehouseID AND IsActive=1",
                    new { approvedIssue.WarehouseID }, transaction);
                if (warehouseIsActive != 1)
                    return (false, "مخزن الصرف غير موجود أو غير نشط");

                if (isStandalone)
                {
                    // إعادة تحقق عند الاعتماد: قد يُعطَّل القسم أو مركز التكلفة بعد إنشاء المسودة.
                    if (approvedIssue.IssueDate.Date > DateTime.Today)
                        return (false, "تاريخ إذن الصرف المستقل في المستقبل؛ صحّح التاريخ قبل الاعتماد.");
                    if (string.IsNullOrWhiteSpace(approvedIssue.Notes))
                        return (false, "سبب الصرف المستقل غير مكتوب؛ اكتبه في المسودة قبل الاعتماد.");
                    if ((!approvedIssue.DepartmentID.HasValue || approvedIssue.DepartmentID.Value <= 0) &&
                        (!approvedIssue.CostCenterID.HasValue || approvedIssue.CostCenterID.Value <= 0))
                        return (false, "حدد القسم أو مركز التكلفة للصرف المستقل قبل الاعتماد.");
                    if (approvedIssue.DepartmentID.HasValue && approvedIssue.DepartmentID.Value > 0)
                    {
                        var activeDepartment = await connection.ExecuteScalarAsync<int>(
                            @"SELECT COUNT(*) FROM dbo.Departments WITH (UPDLOCK,HOLDLOCK)
                              WHERE DepartmentID=@DepartmentID AND ISNULL(IsActive,1)=1",
                            new { approvedIssue.DepartmentID }, transaction);
                        if (activeDepartment != 1)
                            return (false, "قسم الصرف المستقل غير موجود أو لم يعد نشطاً؛ حدّث المسودة قبل الاعتماد.");
                    }
                    if (approvedIssue.CostCenterID.HasValue && approvedIssue.CostCenterID.Value > 0)
                    {
                        var activeCostCenter = await connection.ExecuteScalarAsync<int>(
                            @"SELECT COUNT(*) FROM dbo.CostCenters WITH (UPDLOCK,HOLDLOCK)
                              WHERE CostCenterID=@CostCenterID AND ISNULL(IsActive,1)=1",
                            new { approvedIssue.CostCenterID }, transaction);
                        if (activeCostCenter != 1)
                            return (false, "مركز تكلفة الصرف المستقل غير موجود أو لم يعد نشطاً؛ حدّث المسودة قبل الاعتماد.");
                    }
                }

                var details = (await connection.QueryAsync<IssueApproveDetailDto>(
                    @"SELECT IssueDetailID,LineNumber,POMaterialID,ItemID,UnitID,IssuedQty,
                             ISNULL(UnitCost,0) AS UnitCost,BatchNumber,ExpiryDate,Notes
                      FROM dbo.MaterialIssueDetails WITH (UPDLOCK,HOLDLOCK)
                      WHERE IssueID=@IssueID
                      ORDER BY ItemID,LineNumber,IssueDetailID",
                    new { IssueID = issueId }, transaction)).ToList();
                if (details.Count == 0)
                    return (false, "لا يمكن اعتماد إذن صرف بدون مواد");

                var priorMovements = await connection.ExecuteScalarAsync<int>(
                    @"SELECT COUNT(*)
                      FROM dbo.InventoryTransactions WITH (UPDLOCK,HOLDLOCK)
                      WHERE SourceDocType=@SourceDocType AND SourceDocID=@IssueID
                        AND TransactionType=@TransactionType",
                    new
                    {
                        SourceDocType = "MI",
                        IssueID = issueId,
                        TransactionType = (byte)2
                    }, transaction);
                if (priorMovements != 0)
                    return (false, "يوجد ترحيل مخزني سابق لهذا الإذن؛ راجع سجل الحركة قبل إعادة الاعتماد");

                foreach (var detail in details)
                {
                    if (detail.IssuedQty <= 0 || (!isStandalone && !detail.POMaterialID.HasValue))
                        return (false, $"سطر الصرف {detail.LineNumber} غير صالح أو غير مرتبط بمادة أمر التصنيع");
                }

                foreach (var group in isStandalone
                    ? Enumerable.Empty<IGrouping<int, IssueApproveDetailDto>>()
                    : details.GroupBy(x => x.POMaterialID!.Value))
                {
                    var material = await connection.QueryFirstOrDefaultAsync<POMaterialIssueState>(
                        @"SELECT POMaterialID,ProductionOrderID,ItemID,UnitID,RequiredQty,
                                 ISNULL(IssuedQty,0) AS AlreadyIssuedQty
                          FROM dbo.ProductionOrderMaterials WITH (UPDLOCK,HOLDLOCK)
                          WHERE POMaterialID=@POMaterialID AND ProductionOrderID=@ProductionOrderID",
                        new { POMaterialID = group.Key, approvedIssue.ProductionOrderID }, transaction);
                    if (material is null)
                        return (false, "إحدى مواد الصرف لا تتبع أمر التصنيع المحدد");
                    if (group.Any(x => x.ItemID != material.ItemID || x.UnitID != material.UnitID))
                        return (false, $"الصنف أو الوحدة في تفاصيل مادة الأمر {group.Key} لا يطابقان الوصفة");
                    if (material.RequiredQty - material.AlreadyIssuedQty + 0.0001m < group.Sum(x => x.IssuedQty))
                        return (false, $"كمية الصرف تتجاوز المتبقي لمادة الأمر رقم {group.Key}");
                }

                // Allocation, batch balances, inventory balance and cost ledger are one transaction.
                await PostIssueStockFifoAsync(connection, transaction, approvedIssue, userId, details);

                foreach (var group in isStandalone
                    ? Enumerable.Empty<IGrouping<int, IssueApproveDetailDto>>()
                    : details.GroupBy(x => x.POMaterialID!.Value))
                {
                    var first = group.First();
                    var quantity = group.Sum(x => x.IssuedQty);
                    var affected = await connection.ExecuteAsync(
                        @"UPDATE dbo.ProductionOrderMaterials
                          SET IssuedQty=ISNULL(IssuedQty,0)+@IssuedQty,
                              LineStatus=CASE
                                  WHEN RequiredQty-(ISNULL(IssuedQty,0)+@IssuedQty)<=0.0001 THEN 2
                                  ELSE 3
                              END
                          WHERE POMaterialID=@POMaterialID
                            AND ProductionOrderID=@ProductionOrderID
                            AND ItemID=@ItemID AND UnitID=@UnitID
                            AND ISNULL(IssuedQty,0)+@IssuedQty<=RequiredQty+0.0001",
                        new
                        {
                            IssuedQty = quantity,
                            POMaterialID = group.Key,
                            approvedIssue.ProductionOrderID,
                            first.ItemID,
                            first.UnitID
                        }, transaction);
                    if (affected != 1)
                        throw new InvalidOperationException($"تغير رصيد صرف مادة الأمر {group.Key}؛ أُلغيت العملية كاملة.");
                }

                var issueUpdated = await connection.ExecuteAsync(
                    @"UPDATE dbo.MaterialIssueNotes
                      SET IssueStatus=2,ApprovedBy=@EmployeeID,ApprovedDate=GETDATE(),
                          ModifiedBy=@UserID,ModifiedDate=GETDATE()
                      WHERE IssueID=@IssueID AND IssueStatus=1",
                    new { IssueID = issueId, UserID = userId, EmployeeID = approverEmployeeId.Value }, transaction);
                if (issueUpdated != 1)
                    throw new InvalidOperationException("تغيرت حالة إذن الصرف أثناء الاعتماد؛ أُلغيت العملية كاملة.");

                await _notification.MarkRelatedAsActionedAsync(
                    connection, transaction, "SCR_MATISS", issueId);

                // The order has exact FIFO issue costs, but the schema has no link from an issue
                // line to a production batch. Store the order-level issued cost only when no
                // returned quantity exists; never spread it over batches or load it onto rejects.
                if (!isStandalone)
                {
                var hasMaterialReturns = await connection.ExecuteScalarAsync<int>(
                    @"SELECT COUNT(*) FROM dbo.ProductionOrderMaterials WITH (UPDLOCK,HOLDLOCK)
                      WHERE ProductionOrderID=@ProductionOrderID AND ISNULL(ReturnedQty,0)>0",
                    new { approvedIssue.ProductionOrderID }, transaction);
                if (hasMaterialReturns == 0)
                {
                    var actualIssuedMaterialCost = await connection.ExecuteScalarAsync<decimal>(
                        @"SELECT ISNULL(SUM(ISNULL(mid.LineCost,mid.IssuedQty*ISNULL(mid.UnitCost,0))),0)
                          FROM dbo.MaterialIssueNotes mi
                          INNER JOIN dbo.MaterialIssueDetails mid ON mid.IssueID=mi.IssueID
                          WHERE mi.ProductionOrderID=@ProductionOrderID AND mi.IssueStatus=2",
                        new { approvedIssue.ProductionOrderID }, transaction);
                    await connection.ExecuteAsync(
                        @"UPDATE dbo.ProductionOrders
                          SET ActualMaterialCost=@ActualMaterialCost,
                              ActualTotalCost=@ActualMaterialCost+ISNULL(ActualLaborCost,0)+ISNULL(ActualOverheadCost,0),
                              ModifiedBy=@UserID,ModifiedDate=GETDATE()
                          WHERE ProductionOrderID=@ProductionOrderID",
                        new
                        {
                            approvedIssue.ProductionOrderID,
                            ActualMaterialCost = actualIssuedMaterialCost,
                            UserID = userId
                        }, transaction);
                }

                var orderPrepared = await connection.ExecuteAsync(
                    @"UPDATE dbo.ProductionOrders
                      SET OrderStatus=3,ModifiedBy=@UserID,ModifiedDate=GETDATE()
                      WHERE ProductionOrderID=@ProductionOrderID AND OrderStatus=2",
                    new { approvedIssue.ProductionOrderID, UserID = userId }, transaction);
                if (orderPrepared == 1)
                {
                    await _notification.CreateForPermissionHoldersAsync(
                        connection, transaction, notificationType: 1,
                        title: "صرف مواد معتمد؛ التصنيع متاح",
                        message: $"تم اعتماد إذن الصرف {approvedIssue.IssueNumber} وبدأ تجهيز أمر التصنيع؛ يمكن إنشاء دفعة إنتاج.",
                        priority: 2, permissionModuleCode: "SCR_BATCH",
                        requiredPermission: ModulePermissionRequirement.Add,
                        relatedModule: "SCR_BATCH", relatedRecordId: 0, createdBy: userId,
                        excludeUserId: userId);
                }
                }

                if (approvedIssue.CreatedBy.HasValue)
                {
                    await _notification.CreateForAuthorizedUserAsync(
                        connection, transaction, notificationType: 3,
                        title: $"اعتماد إذن صرف #{approvedIssue.IssueNumber}",
                        message: isStandalone
                            ? $"تم اعتماد إذن صرف مستقل رقم {approvedIssue.IssueNumber}"
                            : $"تم اعتماد إذن صرف مكونات التصنيع رقم {approvedIssue.IssueNumber}",
                        priority: 2, targetUserId: approvedIssue.CreatedBy.Value,
                        permissionModuleCode: "SCR_MATISS", relatedModule: "SCR_MATISS",
                        relatedRecordId: issueId, createdBy: userId);
                }

                // القيد المحاسبي للتصنيع (مدين تشغيل تحت التصنيع / دائن مخزون) بقيمة FIFO الفعلية
                // لهذا الإذن تحديدًا — يعمل فقط عند تهيئة حسابي التصنيع في الإعدادات.
                var issueCost = await connection.ExecuteScalarAsync<decimal>(
                    @"SELECT ISNULL(SUM(ISNULL(LineCost, IssuedQty*ISNULL(UnitCost,0))),0)
                      FROM dbo.MaterialIssueDetails WHERE IssueID=@IssueID",
                    new { IssueID = issueId }, transaction);
                var issueDate = await connection.ExecuteScalarAsync<DateTime>(
                    "SELECT IssueDate FROM dbo.MaterialIssueNotes WHERE IssueID=@IssueID",
                    new { IssueID = issueId }, transaction);
                if (isStandalone)
                {
                    await PostManufacturingJournalIfConfiguredAsync(
                        connection, transaction, "MFGEXP", issueId, approvedIssue.IssueNumber,
                        issueDate, $"صرف مستقل — إذن صرف {approvedIssue.IssueNumber}",
                        debitIsWip: false, amount: issueCost, userId: userId,
                        isStandaloneIssue: true,
                        standaloneCostCenterId: approvedIssue.CostCenterID);
                }
                else
                {
                    await PostManufacturingJournalIfConfiguredAsync(
                        connection, transaction, "MFGISSUE", issueId, approvedIssue.IssueNumber,
                        issueDate, $"صرف مواد لأمر تصنيع — إذن صرف {approvedIssue.IssueNumber}",
                        debitIsWip: true, amount: issueCost, userId: userId);
                }

                transaction.Commit();
            }
            catch (Exception ex)
            {
                try { transaction.Rollback(); } catch { }
                return (false, ex.Message);
            }

            await _audit.WriteAuditLogAsync(
                userId: userId,
                actionType: 2,
                tableName: "MaterialIssueNotes",
                recordId: issueId.ToString(),
                changedColumns: "IssueStatus,InventoryTransactions,InventoryBatchBalance,InventoryBalance,ProductionOrderMaterials",
                moduleName: "SCR_MATISS",
                description: $"اعتماد إذن صرف FIFO: {approvedIssue!.IssueNumber}"
            );

            return (true, "تم اعتماد إذن الصرف وترحيل حركات FIFO وتحديث أرصدة المخزون داخل معاملة واحدة");
        }

        // ==========================================
        // القيد المحاسبي للتصنيع — يعمل عند تهيئة حسابي الإعدادات فقط
        // ==========================================
        private async Task PostManufacturingJournalIfConfiguredAsync(
            IDbConnection connection, IDbTransaction transaction,
            string sourceDocType, int sourceDocId, string sourceDocNumber,
            DateTime journalDate, string description, bool debitIsWip, decimal amount, int userId,
            bool isStandaloneIssue = false, int? standaloneCostCenterId = null)
        {
            if (amount <= 0) return;
            var wipCode = (await connection.QueryFirstOrDefaultAsync<string>(
                "SELECT SettingValue FROM dbo.SystemSettings WITH (UPDLOCK,HOLDLOCK) WHERE SettingKey='MfgWipAccountCode'",
                null, transaction))?.Trim();
            var inventoryCode = (await connection.QueryFirstOrDefaultAsync<string>(
                "SELECT SettingValue FROM dbo.SystemSettings WITH (UPDLOCK,HOLDLOCK) WHERE SettingKey='MfgMaterialsInventoryAccountCode'",
                null, transaction))?.Trim();
            var expenseCode = isStandaloneIssue
                ? (await connection.QueryFirstOrDefaultAsync<string>(
                    "SELECT SettingValue FROM dbo.SystemSettings WITH (UPDLOCK,HOLDLOCK) WHERE SettingKey='MfgConsumptionExpenseAccountCode'",
                    null, transaction))?.Trim()
                : null;

            if (isStandaloneIssue)
            {
                // الصرف المستقل: مدين مصروف/تكلفة الاستهلاك، دائن مخزون المواد.
                if (string.IsNullOrWhiteSpace(expenseCode) && string.IsNullOrWhiteSpace(inventoryCode))
                    return; // المحاسبة الصناعية غير مهيأة بعد؛ يستمر المسار المخزني كما هو دون قيد.
                if (string.IsNullOrWhiteSpace(expenseCode))
                    throw new InvalidOperationException("حساب مخزون المواد مهيأ لكن حساب مصروف استهلاك الصرف المستقل غير مهيأ: املأ الإعداد MfgConsumptionExpenseAccountCode في شاشة الإعدادات (مجموعة التصنيع) بكود حساب تكلفة (5) أو مصروفات (6) تفصيلي نشط قبل اعتماد صرف مستقل.");
                if (string.IsNullOrWhiteSpace(inventoryCode))
                    throw new InvalidOperationException("تهيئة حسابات التصنيع ناقصة: املأ الإعدادين MfgConsumptionExpenseAccountCode وMfgMaterialsInventoryAccountCode معًا في شاشة الإعدادات (مجموعة التصنيع) أو أفرغهما معًا.");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(wipCode) && string.IsNullOrWhiteSpace(inventoryCode))
                    return; // المحاسبة الصناعية غير مهيأة بعد؛ يستمر المسار المخزني كما هو دون قيد.
                if (string.IsNullOrWhiteSpace(wipCode) || string.IsNullOrWhiteSpace(inventoryCode))
                    throw new InvalidOperationException("تهيئة حسابات التصنيع ناقصة: املأ الإعدادين MfgWipAccountCode وMfgMaterialsInventoryAccountCode معًا في شاشة الإعدادات (مجموعة التصنيع) أو أفرغهما معًا.");
            }

            async Task<(int AccountID, bool CostCenterRequired)> ResolveAccountAsync(
                string code, string label, params int[] allowedTypes)
            {
                var account = await connection.QueryFirstOrDefaultAsync<(
                    int AccountID, int AccountType, bool IsDetail, bool IsActive, bool CostCenterRequired)>(
                    @"SELECT AccountID, AccountType,
                             CONVERT(bit,ISNULL(IsDetailAccount,0)) AS IsDetail,
                             CONVERT(bit,ISNULL(IsActive,0)) AS IsActive,
                             CONVERT(bit,ISNULL(CostCenterRequired,0)) AS CostCenterRequired
                      FROM dbo.ChartOfAccounts WITH (UPDLOCK,HOLDLOCK) WHERE AccountCode=@Code",
                    new { Code = code }, transaction);
                if (account.AccountID <= 0)
                    throw new InvalidOperationException($"حساب {label} {code} المثبت في الإعدادات غير موجود في دليل الحسابات.");
                if (!account.IsActive || !account.IsDetail || !allowedTypes.Contains(account.AccountType))
                    throw new InvalidOperationException($"حساب {label} {code} يجب أن يكون حسابًا تفصيليًا نشطًا من النوع المسموح ({string.Join(" أو ", allowedTypes)}).");
                return (account.AccountID, account.CostCenterRequired);
            }

            int debitAccountId;
            int creditAccountId;
            if (isStandaloneIssue)
            {
                var expense = await ResolveAccountAsync(expenseCode!, "مصروف استهلاك الصرف المستقل", 5, 6);
                var inventory = await ResolveAccountAsync(inventoryCode!, "المخزون", 1);
                if (inventory.CostCenterRequired)
                    throw new InvalidOperationException($"حساب المخزون {inventoryCode} يجب أن يكون حساب أصول (النوع 1) تفصيليًا نشطًا لا يتطلب مركز تكلفة.");
                if (expense.CostCenterRequired && !standaloneCostCenterId.HasValue)
                    throw new InvalidOperationException("حساب مصروف الاستهلاك يتطلب مركز تكلفة؛ حدد مركز تكلفة في إذن الصرف المستقل قبل الاعتماد.");
                if (expense.AccountID == inventory.AccountID)
                    throw new InvalidOperationException("حسابا مصروف الاستهلاك والمخزون في الإعدادات متطابقان؛ صححهما قبل الاعتماد.");
                debitAccountId = expense.AccountID;
                creditAccountId = inventory.AccountID;
            }
            else
            {
                var wip = await ResolveAccountAsync(wipCode!, "التشغيل تحت التصنيع", 1);
                var inventory = await ResolveAccountAsync(inventoryCode!, "المخزون", 1);
                if (wip.CostCenterRequired || inventory.CostCenterRequired)
                    throw new InvalidOperationException("حسابا التشغيل تحت التصنيع والمخزون يجب أن يكونا حسابي أصول (النوع 1) تفصيليين نشطين لا يتطلبان مركز تكلفة.");
                if (wip.AccountID == inventory.AccountID)
                    throw new InvalidOperationException("حسابا التشغيل تحت التصنيع والمخزون في الإعدادات متطابقان؛ صححهما قبل الاعتماد.");
                debitAccountId = debitIsWip ? wip.AccountID : inventory.AccountID;
                creditAccountId = debitIsWip ? inventory.AccountID : wip.AccountID;
            }

            var existingJournal = await connection.ExecuteScalarAsync<int>(
                @"SELECT COUNT(*) FROM dbo.JournalEntries WITH (UPDLOCK,HOLDLOCK)
                  WHERE SourceDocType=@SourceDocType AND SourceDocID=@SourceDocID AND JournalStatus=2",
                new { SourceDocType = sourceDocType, SourceDocID = sourceDocId }, transaction);
            if (existingJournal > 0) return; // قيد هذا المستند موجود؛ لا تكرار.

            var openPeriods = (await connection.QueryAsync<(int FiscalYearID, int PeriodID)>(
                @"SELECT fy.FiscalYearID, ap.PeriodID
                  FROM dbo.FiscalYears fy WITH (UPDLOCK,HOLDLOCK)
                  INNER JOIN dbo.AccountingPeriods ap WITH (UPDLOCK,HOLDLOCK) ON ap.FiscalYearID=fy.FiscalYearID
                  WHERE @JournalDate BETWEEN CAST(fy.StartDate AS date) AND CAST(fy.EndDate AS date)
                    AND @JournalDate BETWEEN CAST(ap.StartDate AS date) AND CAST(ap.EndDate AS date)
                    AND fy.YearStatus=1 AND ap.PeriodStatus=1
                  ORDER BY fy.FiscalYearID DESC, ap.PeriodNumber",
                new { JournalDate = journalDate.Date }, transaction)).ToList();
            if (openPeriods.Count != 1)
                throw new InvalidOperationException("لا توجد فترة محاسبية مفتوحة واحدة تغطي تاريخ مستند التصنيع؛ لم يُنشأ القيد المحاسبي وأُلغيت العملية.");
            var period = openPeriods[0];

            var journalNumber = await connection.QueryFirstOrDefaultAsync<string>(
                "DECLARE @Next NVARCHAR(50); EXEC sp_GetNextNumber N'JV', @Next OUTPUT; SELECT @Next;",
                transaction: transaction);
            if (string.IsNullOrWhiteSpace(journalNumber))
                throw new InvalidOperationException("تعذر توليد رقم قيد التصنيع؛ أُلغيت العملية.");

            var employeeId = await connection.ExecuteScalarAsync<int?>(
                "SELECT EmployeeID FROM dbo.SystemUsers WITH (UPDLOCK,HOLDLOCK) WHERE UserID=@UserID",
                new { UserID = userId }, transaction);

            var roundedAmount = decimal.Round(amount, 2, MidpointRounding.AwayFromZero);

            var journalId = await connection.ExecuteScalarAsync<int>(
                @"INSERT INTO dbo.JournalEntries(JournalNumber, JournalDate, Description, Reference, SourceDocType, SourceDocID, SourceDocNumber, TotalDebit, TotalCredit, FiscalYearID, PeriodID, JournalType, JournalStatus, IsAutoGenerated, CreatedBy, CreatedDate, PostedBy, PostedDate)
                  VALUES(@Number, @Date, @Description, @Reference, @SourceDocType, @SourceDocID, @SourceDocNumber, @Amount, @Amount, @FiscalYearID, @PeriodID, 1, 2, 1, @UserID, GETDATE(), @PostedBy, GETDATE());
                  SELECT CAST(SCOPE_IDENTITY() AS INT);",
                new
                {
                    Number = journalNumber,
                    Date = journalDate.Date,
                    Description = description,
                    Reference = sourceDocNumber,
                    SourceDocType = sourceDocType,
                    SourceDocID = sourceDocId,
                    SourceDocNumber = sourceDocNumber,
                    Amount = roundedAmount,
                    period.FiscalYearID,
                    period.PeriodID,
                    UserID = userId,
                    PostedBy = employeeId
                }, transaction);

            await connection.ExecuteAsync(
                "INSERT INTO dbo.JournalEntryDetails(JournalID, LineNumber, AccountID, DebitAmount, CreditAmount, CostCenterID, Description) VALUES(@JID, 1, @AccID, @Amount, 0, @CostCenterID, @Desc)",
                new
                {
                    JID = journalId,
                    AccID = debitAccountId,
                    Amount = roundedAmount,
                    CostCenterID = isStandaloneIssue ? standaloneCostCenterId : null,
                    Desc = description
                }, transaction);
            await connection.ExecuteAsync(
                "INSERT INTO dbo.JournalEntryDetails(JournalID, LineNumber, AccountID, DebitAmount, CreditAmount, Description) VALUES(@JID, 2, @AccID, 0, @Amount, @Desc)",
                new { JID = journalId, AccID = creditAccountId, Amount = roundedAmount, Desc = description }, transaction);

            foreach (var (accountId, delta) in new[] { (debitAccountId, roundedAmount), (creditAccountId, -roundedAmount) })
            {
                await connection.ExecuteAsync(
                    "UPDATE dbo.ChartOfAccounts SET CurrentBalance=ISNULL(CurrentBalance,0)+@Delta WHERE AccountID=@AccountID",
                    new { Delta = delta, AccountID = accountId }, transaction);
                int? current = accountId;
                for (var depth = 0; depth < 10; depth++)
                {
                    var parentId = await connection.ExecuteScalarAsync<int?>(
                        "SELECT ParentAccountID FROM dbo.ChartOfAccounts WHERE AccountID=@ID",
                        new { ID = current }, transaction);
                    if (!parentId.HasValue || parentId.Value <= 0) break;
                    await connection.ExecuteAsync(
                        "UPDATE dbo.ChartOfAccounts SET CurrentBalance=ISNULL(CurrentBalance,0)+@Delta WHERE AccountID=@ID",
                        new { Delta = delta, ID = parentId.Value }, transaction);
                    current = parentId.Value;
                }
            }
        }

        // ==========================================
        // إلغاء إذن الصرف
        // ==========================================
        public async Task<(bool Success, string Message)> CancelAsync(int issueId, int userId)
        {
            await _authorization.RequireUserPermissionAsync(userId, "SCR_MATISS", p => p.CanCancel,
                "لا تملك صلاحية إلغاء أذون الصرف.");

            using var connection = CreateConnection();
            await connection.OpenAsync();
            using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
            IssueApproveHeadDto? issue = null;
            try
            {
                issue = await connection.QueryFirstOrDefaultAsync<IssueApproveHeadDto>(
                    @"SELECT IssueID,IssueNumber,IssueStatus,ProductionOrderID,WarehouseID,IssueType,CreatedBy
                      FROM dbo.MaterialIssueNotes WITH (UPDLOCK,HOLDLOCK)
                      WHERE IssueID=@ID",
                    new { ID = issueId }, transaction);
                if (issue is null) return (false, "إذن الصرف غير موجود");
                if (issue.IssueStatus == 2) return (false, "لا يمكن إلغاء إذن معتمد؛ استخدم مستند عكسي معتمد");
                if (issue.IssueStatus == 3) return (false, "الإذن ملغي بالفعل");
                if (issue.IssueStatus != 1) return (false, "لا يمكن إلغاء الإذن من حالته الحالية");

                var changed = await connection.ExecuteAsync(
                    @"UPDATE dbo.MaterialIssueNotes
                      SET IssueStatus=3,ModifiedBy=@UserID,ModifiedDate=GETDATE()
                      WHERE IssueID=@ID AND IssueStatus=1",
                    new { ID = issueId, UserID = userId }, transaction);
                if (changed != 1) throw new InvalidOperationException("تغيرت حالة الإذن؛ أعد تحميله قبل الإلغاء.");

                await _notification.MarkRelatedAsActionedAsync(
                    connection, transaction, "SCR_MATISS", issueId);

                if (issue.CreatedBy.HasValue)
                {
                    await _notification.CreateForAuthorizedUserAsync(
                        connection, transaction, notificationType: 3,
                        title: $"إلغاء إذن صرف #{issue.IssueNumber}",
                        message: $"تم إلغاء إذن الصرف رقم {issue.IssueNumber}",
                        priority: 2, targetUserId: issue.CreatedBy.Value,
                        permissionModuleCode: "SCR_MATISS", relatedModule: "SCR_MATISS",
                        relatedRecordId: issueId, createdBy: userId);
                }

                transaction.Commit();
            }
            catch (Exception ex)
            {
                try { transaction.Rollback(); } catch { }
                return (false, ex.Message);
            }

            await _audit.WriteAuditLogAsync(
                userId: userId,
                actionType: 3,
                tableName: "MaterialIssueNotes",
                recordId: issueId.ToString(),
                moduleName: "SCR_MATISS",
                description: $"إلغاء مسودة إذن صرف: {issue!.IssueNumber}"
            );
            return (true, "تم إلغاء مسودة إذن الصرف بنجاح");
        }

        // ==========================================
        // Lookups
        // ==========================================
        public async Task<List<ProductionLookupDto>> GetProductionOrdersForIssueAsync()
        {
            await _authorization.RequireCurrentUserPermissionAsync("SCR_MATISS", p => p.CanView, "لا تملك صلاحية عرض أوامر التصنيع لأذون الصرف.");

            using var connection = CreateConnection();

            var sql = @"
SELECT
    po.ProductionOrderID AS Id,
    (po.OrderNumber + N' - ' + i.ItemNameAr) AS Name
FROM dbo.ProductionOrders po
INNER JOIN dbo.Items i ON po.ProductItemID = i.ItemID
WHERE po.OrderStatus IN (2, 3, 4)
ORDER BY po.OrderDate DESC";

            return (await connection.QueryAsync<ProductionLookupDto>(sql)).ToList();
        }

        public async Task<List<ProductionLookupDto>> GetWarehousesLookupAsync()
        {
            await _authorization.RequireCurrentUserPermissionAsync("SCR_MATISS", p => p.CanView, "لا تملك صلاحية عرض المخازن لأذون الصرف.");

            using var connection = CreateConnection();

            var sql = @"
SELECT
    WarehouseID AS Id,
    (WarehouseCode + N' - ' + WarehouseNameAr) AS Name
FROM dbo.Warehouses
WHERE IsActive = 1
ORDER BY WarehouseNameAr";

            return (await connection.QueryAsync<ProductionLookupDto>(sql)).ToList();
        }

        public async Task<List<ProductionLookupDto>> GetEmployeesLookupAsync()
        {
            await _authorization.RequireCurrentUserPermissionAsync("SCR_MATISS", p => p.CanView, "لا تملك صلاحية عرض الموظفين لأذون الصرف.");

            using var connection = CreateConnection();

            var sql = @"
SELECT
    EmployeeID AS Id,
    FullNameAr AS Name
FROM dbo.Employees
WHERE IsActive = 1
ORDER BY FullNameAr";

            return (await connection.QueryAsync<ProductionLookupDto>(sql)).ToList();
        }

        public async Task<List<ProductionLookupDto>> GetDepartmentsLookupAsync()
        {
            await _authorization.RequireCurrentUserPermissionAsync("SCR_MATISS", p => p.CanView, "لا تملك صلاحية عرض الأقسام لأذون الصرف.");

            using var connection = CreateConnection();

            var sql = @"
SELECT
    DepartmentID AS Id,
    (DepartmentCode + N' - ' + DepartmentNameAr) AS Name
FROM dbo.Departments
WHERE ISNULL(IsActive, 1) = 1
ORDER BY DepartmentNameAr";

            return (await connection.QueryAsync<ProductionLookupDto>(sql)).ToList();
        }

        public async Task<List<ProductionLookupDto>> GetCostCentersLookupAsync()
        {
            await _authorization.RequireCurrentUserPermissionAsync("SCR_MATISS", p => p.CanView, "لا تملك صلاحية عرض مراكز التكلفة لأذون الصرف.");

            using var connection = CreateConnection();

            var sql = @"
SELECT
    CostCenterID AS Id,
    (CostCenterCode + N' - ' + CostCenterNameAr) AS Name
FROM dbo.CostCenters
WHERE ISNULL(IsActive, 1) = 1
ORDER BY CostCenterNameAr";

            return (await connection.QueryAsync<ProductionLookupDto>(sql)).ToList();
        }

        public async Task<List<StandaloneIssueItemDto>> GetStandaloneItemsLookupAsync()
        {
            await _authorization.RequireCurrentUserPermissionAsync("SCR_MATISS", p => p.CanView, "لا تملك صلاحية عرض الأصناف لأذون الصرف.");

            using var connection = CreateConnection();

            var sql = @"
SELECT
    i.ItemID,
    i.ItemCode,
    i.ItemNameAr AS ItemName,
    i.ItemType,
    i.PrimaryUnitID AS UnitID,
    u.UnitNameAr AS UnitName,
    CASE
        WHEN ISNULL(i.LastPurchasePrice, 0) > 0 THEN i.LastPurchasePrice
        WHEN ISNULL(i.AverageCost, 0) > 0 THEN i.AverageCost
        ELSE ISNULL(i.StandardCost, 0)
    END AS UnitCost
FROM dbo.Items i
INNER JOIN dbo.Units u ON u.UnitID = i.PrimaryUnitID
WHERE i.IsActive = 1
  AND i.ItemType IN (1, 2, 3, 4)
ORDER BY i.ItemNameAr";

            return (await connection.QueryAsync<StandaloneIssueItemDto>(sql)).ToList();
        }

        // ==========================================
        // توليد رقم الإذن
        // ==========================================
        private async Task<string> GenerateIssueNumberAsync(
            System.Data.IDbConnection connection,
            System.Data.IDbTransaction transaction)
        {
            try
            {
                var sql = @"
DECLARE @NextNum NVARCHAR(50);
EXEC dbo.sp_GetNextNumber 'MI', @NextNum OUTPUT;
SELECT @NextNum;";

                var result = await connection.QueryFirstOrDefaultAsync<string>(
                    sql, transaction: transaction);
                if (string.IsNullOrWhiteSpace(result))
                    throw new InvalidOperationException("لم يُرجع إجراء sp_GetNextNumber رقماً لإذن صرف الخامات.");

                return result;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "تعذر توليد رقم إذن صرف الخامات (MI). لم يُنشأ رقم بديل؛ راجع إعداد التسلسل MI والإجراء المخزن.", ex);
            }
        }

        private async Task ValidateStandaloneDraftAsync(
            System.Data.IDbConnection connection,
            System.Data.IDbTransaction transaction,
            MaterialIssueEditDto header,
            List<MaterialIssueDetailDto> details)
        {
            if (header.SourceWarehouseID <= 0)
                throw new InvalidOperationException("حدد مخزن الصرف.");
            if (header.IssueDate.Date > DateTime.Today)
                throw new InvalidOperationException("تاريخ إذن الصرف المستقل لا يمكن أن يكون في المستقبل.");
            if ((!header.DepartmentID.HasValue || header.DepartmentID.Value <= 0) &&
                (!header.CostCenterID.HasValue || header.CostCenterID.Value <= 0))
                throw new InvalidOperationException("حدد القسم أو مركز التكلفة للصرف المستقل.");
            if (string.IsNullOrWhiteSpace(header.Notes))
                throw new InvalidOperationException("اكتب سبب الصرف المستقل في خانة سبب الصرف.");
            if (details is null || details.Count == 0 || details.Any(x => x.IssueQty <= 0))
                throw new InvalidOperationException("أدخل كمية موجبة لمادة واحدة على الأقل.");

            var activeWarehouse = await connection.ExecuteScalarAsync<int>(
                @"SELECT COUNT(*) FROM dbo.Warehouses WITH (UPDLOCK,HOLDLOCK)
                  WHERE WarehouseID=@WarehouseID AND IsActive=1",
                new { WarehouseID = header.SourceWarehouseID }, transaction);
            if (activeWarehouse != 1)
                throw new InvalidOperationException("مخزن الصرف غير موجود أو غير نشط.");

            if (header.DepartmentID.HasValue && header.DepartmentID.Value > 0)
            {
                var activeDepartment = await connection.ExecuteScalarAsync<int>(
                    @"SELECT COUNT(*) FROM dbo.Departments WITH (UPDLOCK,HOLDLOCK)
                      WHERE DepartmentID=@DepartmentID AND ISNULL(IsActive,1)=1",
                    new { header.DepartmentID }, transaction);
                if (activeDepartment != 1)
                    throw new InvalidOperationException("القسم المحدد غير موجود أو غير نشط.");
            }
            else
            {
                header.DepartmentID = null;
            }

            if (header.CostCenterID.HasValue && header.CostCenterID.Value > 0)
            {
                var activeCostCenter = await connection.ExecuteScalarAsync<int>(
                    @"SELECT COUNT(*) FROM dbo.CostCenters WITH (UPDLOCK,HOLDLOCK)
                      WHERE CostCenterID=@CostCenterID AND ISNULL(IsActive,1)=1",
                    new { header.CostCenterID }, transaction);
                if (activeCostCenter != 1)
                    throw new InvalidOperationException("مركز التكلفة المحدد غير موجود أو غير نشط.");
            }
            else
            {
                header.CostCenterID = null;
            }

            foreach (var detail in details)
            {
                if (detail.ItemID <= 0 || detail.UnitID <= 0 || detail.IssueQty <= 0)
                    throw new InvalidOperationException("توجد بيانات صنف أو وحدة أو كمية غير صالحة في تفاصيل الإذن.");
                detail.POMaterialID = null;

                var item = await connection.QueryFirstOrDefaultAsync<dynamic>(
                    @"SELECT PrimaryUnitID, SecondaryUnitID,
                             CASE
                                 WHEN ISNULL(LastPurchasePrice,0) > 0 THEN LastPurchasePrice
                                 WHEN ISNULL(AverageCost,0) > 0 THEN AverageCost
                                 ELSE ISNULL(StandardCost,0)
                             END AS UnitCost
                      FROM dbo.Items WITH (UPDLOCK,HOLDLOCK)
                      WHERE ItemID=@ItemID AND IsActive=1",
                    new { detail.ItemID }, transaction);
                if (item is null)
                    throw new InvalidOperationException("أحد أصناف الصرف غير موجود أو غير نشط.");
                int primaryUnitId = item.PrimaryUnitID;
                int? secondaryUnitId = item.SecondaryUnitID;
                if (detail.UnitID != primaryUnitId && detail.UnitID != secondaryUnitId)
                    throw new InvalidOperationException("وحدة سطر الصرف يجب أن تكون الوحدة الأساسية أو الثانوية للصنف.");
                if (detail.UnitCost <= 0)
                    detail.UnitCost = (decimal)item.UnitCost;
            }
        }

        private async Task ValidateIssueDraftAsync(
            System.Data.IDbConnection connection,
            System.Data.IDbTransaction transaction,
            int productionOrderId,
            int warehouseId,
            List<MaterialIssueDetailDto> details,
            bool requireSingleDraft = false)
        {
            if (productionOrderId <= 0 || warehouseId <= 0)
                throw new InvalidOperationException("حدد أمر التصنيع ومخزن الصرف.");
            if (details is null || details.Count == 0 || details.Any(x => x.IssueQty <= 0))
                throw new InvalidOperationException("أدخل كمية موجبة لمادة واحدة على الأقل.");

            var orderStatus = await connection.ExecuteScalarAsync<int?>(
                @"SELECT OrderStatus FROM dbo.ProductionOrders WITH (UPDLOCK,HOLDLOCK)
                  WHERE ProductionOrderID=@ProductionOrderID",
                new { ProductionOrderID = productionOrderId }, transaction);
            if (!orderStatus.HasValue || orderStatus.Value is < 2 or > 4)
                throw new InvalidOperationException("لا يمكن إنشاء إذن صرف لأمر تصنيع غير نشط أو ملغى.");

            if (requireSingleDraft)
            {
                var existingDrafts = await connection.ExecuteScalarAsync<int>(
                    @"SELECT COUNT(*)
                      FROM dbo.MaterialIssueNotes WITH (UPDLOCK,HOLDLOCK)
                      WHERE ProductionOrderID=@ProductionOrderID AND IssueStatus=1",
                    new { ProductionOrderID = productionOrderId }, transaction);
                if (existingDrafts > 0)
                    throw new InvalidOperationException("يوجد إذن صرف مسودة لهذا الأمر بالفعل؛ افتحه وعدّله بدل إنشاء إذن مكرر.");
            }

            var activeWarehouse = await connection.ExecuteScalarAsync<int>(
                @"SELECT COUNT(*) FROM dbo.Warehouses WITH (UPDLOCK,HOLDLOCK)
                  WHERE WarehouseID=@WarehouseID AND IsActive=1",
                new { WarehouseID = warehouseId }, transaction);
            if (activeWarehouse != 1)
                throw new InvalidOperationException("مخزن الصرف غير موجود أو غير نشط.");

            foreach (var group in details.GroupBy(x => x.POMaterialID))
            {
                if (!group.Key.HasValue || group.Key.Value <= 0)
                    throw new InvalidOperationException("يجب ربط كل سطر بمادة من مواد أمر التصنيع.");
                if (group.Any(x => x.ItemID <= 0 || x.UnitID <= 0 || x.IssueQty <= 0))
                    throw new InvalidOperationException("توجد بيانات صنف أو وحدة أو كمية غير صالحة في تفاصيل الإذن.");

                var material = await connection.QueryFirstOrDefaultAsync<POMaterialIssueState>(
                    @"SELECT POMaterialID,ProductionOrderID,ItemID,UnitID,RequiredQty,
                             ISNULL(IssuedQty,0) AS AlreadyIssuedQty
                      FROM dbo.ProductionOrderMaterials WITH (UPDLOCK,HOLDLOCK)
                      WHERE POMaterialID=@POMaterialID AND ProductionOrderID=@ProductionOrderID",
                    new { POMaterialID = group.Key.Value, ProductionOrderID = productionOrderId }, transaction);
                if (material is null)
                    throw new InvalidOperationException("إحدى مواد الصرف لا تتبع أمر التصنيع المحدد.");
                if (group.Any(x => x.ItemID != material.ItemID || x.UnitID != material.UnitID))
                    throw new InvalidOperationException($"الصنف أو الوحدة لا يطابقان مادة الأمر {group.Key.Value}.");
                if (material.RequiredQty - material.AlreadyIssuedQty + 0.0001m < group.Sum(x => x.IssueQty))
                    throw new InvalidOperationException($"كمية الصرف تتجاوز المتبقي لمادة الأمر رقم {group.Key.Value}.");
            }
        }

        // ==========================================
        // إدراج التفاصيل
        // ==========================================
        private async Task InsertDetailsAsync(
            System.Data.IDbConnection connection,
            System.Data.IDbTransaction transaction,
            int issueId,
            List<MaterialIssueDetailDto> details)
        {
            int lineNum = 0;

            foreach (var d in details.Where(x => x.IssueQty > 0))
            {
                lineNum++;

                await connection.ExecuteAsync(@"
INSERT INTO dbo.MaterialIssueDetails
(
    IssueID, LineNumber, POMaterialID, ItemID, UnitID,
    IssuedQty, UnitCost, BatchNumber, ExpiryDate, Notes
)
VALUES
(
    @IssueID, @LineNumber, @POMaterialID, @ItemID, @UnitID,
    @IssuedQty, @UnitCost, NULLIF(@BatchNumber, N''), @ExpiryDate, @Notes
)",
                    new
                    {
                        IssueID = issueId,
                        LineNumber = lineNum,
                        d.POMaterialID,
                        d.ItemID,
                        d.UnitID,
                        IssuedQty = d.IssueQty,
                        d.UnitCost,
                        d.BatchNumber,
                        d.ExpiryDate,
                        d.Notes
                    }, transaction);
            }
        }

        // ==========================================
        // تصدير إكسيل
        // ==========================================
        public async Task<byte[]> ExportToExcelAsync(
            List<MaterialIssueListDto> items, int userId)
        {
            await _authorization.RequireUserPermissionAsync(userId, "SCR_MATISS", p => p.CanExport, "لا تملك صلاحية تصدير أذون الصرف.");

            using var workbook = new XLWorkbook();
            var ws = workbook.Worksheets.Add("أذون الصرف");

            ws.RightToLeft = true;
            ws.Style.Font.FontName = "Cairo";
            ws.Style.Font.FontSize = 11;

            ws.Cell(1, 1).Value = "تقرير أذون صرف مكونات التصنيع — مصنع واي كي كوتينج";
            ws.Range(1, 1, 1, 9).Merge().Style.Font.Bold = true;
            ws.Range(1, 1, 1, 9).Style.Font.FontSize = 14;
            ws.Range(1, 1, 1, 9).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            int headerRow = 3;
            var headers = new[]
            {
                "#", "رقم الإذن", "التاريخ", "أمر التصنيع",
                "المنتج", "المخزن", "عدد الأصناف",
                "الكمية", "التكلفة"
            };

            for (int i = 0; i < headers.Length; i++)
            {
                var cell = ws.Cell(headerRow, i + 1);
                cell.Value = headers[i];
                cell.Style.Font.Bold = true;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#0A0F1E");
                cell.Style.Font.FontColor = XLColor.FromHtml("#F5E6C8");
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            }

            int row = headerRow + 1;
            int num = 0;

            foreach (var item in items)
            {
                num++;
                ws.Cell(row, 1).Value = num;
                ws.Cell(row, 2).Value = item.IssueNumber;
                ws.Cell(row, 3).Value = item.IssueDate.ToString("dd/MM/yyyy");
                ws.Cell(row, 4).Value = item.OrderNumber;
                ws.Cell(row, 5).Value = item.ProductName;
                ws.Cell(row, 6).Value = item.WarehouseName;
                ws.Cell(row, 7).Value = item.TotalItems;
                ws.Cell(row, 8).Value = item.TotalQty;
                ws.Cell(row, 8).Style.NumberFormat.Format = "#,##0.####";
                ws.Cell(row, 9).Value = item.TotalCost;
                ws.Cell(row, 9).Style.NumberFormat.Format = "#,##0.00";

                for (int i = 1; i <= 9; i++)
                {
                    ws.Cell(row, i).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                    ws.Cell(row, i).Style.Border.OutsideBorderColor = XLColor.FromHtml("#e8e2d0");
                }

                if (num % 2 == 0)
                    ws.Range(row, 1, row, 9).Style.Fill.BackgroundColor = XLColor.FromHtml("#fcfaf6");

                row++;
            }

            ws.Columns().AdjustToContents();

            using var stream = new MemoryStream();
            workbook.SaveAs(stream);

            await _audit.WriteAuditLogAsync(
                userId: userId,
                actionType: 5,
                tableName: "MaterialIssueNotes",
                moduleName: "SCR_MATISS",
                description: $"تصدير {items.Count} إذن صرف إلى Excel"
            );

            return stream.ToArray();
        }
    }
}