using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Services;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using Kanban.Contracts.Metrics;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kanban.Collector.Core.Data;

/// <summary>
/// 质量体系仓储抽象：检验单 / 检验项 / 测量值 / 不良处置单（NCR）的读写与概览统计。
/// 所有判定与统计口径在服务端集中计算（SPC 走 <see cref="SpcCalculator"/> 单源）。
/// </summary>
public interface IQualityRepository
{
    QualityInspectionQueryResponse QueryInspections(QualityInspectionQueryRequest request);
    QualityInspectionDto? GetInspection(int id);
    QualityInspectionDto UpsertInspection(QualityInspectionDto inspection);
    QualityInspectionDto? CloseInspection(int id);

    /// <summary>作废检验单（置 Void 并写 ClosedAt/UpdatedAt）：保留记录但不再计入统计；Open/Closed 均可作废；不存在返回 null。</summary>
    QualityInspectionDto? VoidInspection(int id);

    /// <summary>删除检验单（仅允许 Open 草稿；级联删除检验项与测量值，并解除关联 NCR 的 InspectionId）。</summary>
    bool DeleteInspection(int id);

    NonconformanceQueryResponse QueryNonconformances(NonconformanceQueryRequest request);
    NonconformanceDto UpsertNonconformance(NonconformanceDto nonconformance);
    NonconformanceDto? UpdateNonconformanceStatus(
        int id,
        NonconformanceStatus status,
        NonconformanceDisposition? disposition,
        string? rootCause,
        string? action,
        string? owner = null);

    QualityOverviewDto GetOverview(QualityOverviewRequest request);

    /// <summary>SPC I-MR 控制图数据（按设备 + 检验项收集非作废检验的测量值，服务端单源计算）；无匹配数据返回 null。</summary>
    QualitySpcChartResponse? GetSpcChart(QualitySpcChartRequest request);
}

/// <summary>
/// <see cref="IQualityRepository"/> 的 EF Core + SQLite（quality.db）实现。
/// 每次操作使用短生命周期 DbContext（与 WorkOrderRepository 同模式）；
/// 写操作经进程内互斥锁串行化，避免多连接同时写 SQLite 触发 database is locked。
/// </summary>
public sealed class QualityRepository : IQualityRepository
{
    private const int MaxPageSize = 200;
    private const int MaxCapabilityRows = 12;

    private readonly DatabaseProvider _dbProvider;
    private readonly ILogger _logger;
    private readonly object _writeLock = new();

    public QualityRepository(DatabaseProvider dbProvider, ILogger<QualityRepository>? logger = null)
    {
        _dbProvider = dbProvider;
        _logger = logger ?? NullLogger<QualityRepository>.Instance;
    }

    // ──────────── 检验单 ────────────

    public QualityInspectionQueryResponse QueryInspections(QualityInspectionQueryRequest request)
    {
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize <= 0 ? 20 : request.PageSize, 1, MaxPageSize);

        using var ctx = _dbProvider.CreateQualityContext();
        var query = ctx.Inspections.AsNoTracking()
            .Include(x => x.Items).ThenInclude(x => x.Measurements)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(request.DeviceId))
        {
            var deviceId = request.DeviceId.Trim();
            query = query.Where(x => x.DeviceId == deviceId);
        }
        if (request.Type.HasValue)
            query = query.Where(x => x.Type == request.Type.Value);
        if (request.UnclosedOnly)
            query = query.Where(x => x.Status == QualityInspectionStatus.Open);
        if (request.Status.HasValue)
            query = query.Where(x => x.Status == request.Status.Value);
        if (request.From.HasValue)
            query = query.Where(x => x.CreatedAt >= request.From.Value);
        if (request.To.HasValue)
            query = query.Where(x => x.CreatedAt <= request.To.Value);
        if (!string.IsNullOrWhiteSpace(request.Keyword))
        {
            var keyword = request.Keyword.Trim();
            query = query.Where(x =>
                x.InspectionNo.Contains(keyword)
                || x.ProductCode.Contains(keyword)
                || (x.BatchNo != null && x.BatchNo.Contains(keyword))
                || (x.Sn != null && x.Sn.Contains(keyword))
                || x.Inspector.Contains(keyword)
                || x.DeviceName.Contains(keyword));
        }

        var total = query.Count();
        var items = query
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList()
            .Select(ToDto)
            .ToList();

        return new QualityInspectionQueryResponse
        {
            Total = total,
            Page = page,
            PageSize = pageSize,
            Items = items,
        };
    }

    public QualityInspectionDto? GetInspection(int id)
    {
        using var ctx = _dbProvider.CreateQualityContext();
        var entity = ctx.Inspections.AsNoTracking()
            .Include(x => x.Items).ThenInclude(x => x.Measurements)
            .FirstOrDefault(x => x.Id == id);
        return entity is null ? null : ToDto(entity);
    }

    public QualityInspectionDto UpsertInspection(QualityInspectionDto inspection)
    {
        ArgumentNullException.ThrowIfNull(inspection);
        // 设备/追溯/规格限/数量上限等录入规则单源校验（与对话框同口径）。
        QualityValidation.ValidateInspection(inspection);

        lock (_writeLock)
        {
            using var ctx = _dbProvider.CreateQualityContext();
            var now = DateTime.Now;
            QualityInspection entity;

            if (inspection.Id > 0)
            {
                entity = ctx.Inspections
                    .Include(x => x.Items).ThenInclude(x => x.Measurements)
                    .FirstOrDefault(x => x.Id == inspection.Id)
                    ?? throw new KeyNotFoundException($"Quality inspection {inspection.Id} not found.");

                // 已关闭 / 已作废为终态：禁止通过通用保存改写已判定归档的检验单（数据完整性要求）。
                if (entity.Status != QualityInspectionStatus.Open)
                    throw new InvalidOperationException(
                        $"Quality inspection {entity.Id} is {entity.Status} and cannot be edited.");

                // 乐观并发：客户端携带的 UpdatedAt 与库内当前值不一致，说明期间被他人修改，拒绝静默覆盖。
                if (inspection.UpdatedAt != default && inspection.UpdatedAt != entity.UpdatedAt)
                    throw new InvalidOperationException(
                        $"Quality inspection {entity.Id} was modified by another user; reload and retry.");

                entity.UpdatedAt = now;
                if (!string.IsNullOrWhiteSpace(inspection.InspectionNo))
                {
                    var newInspectionNo = inspection.InspectionNo.Trim();
                    if (!string.Equals(newInspectionNo, entity.InspectionNo, StringComparison.Ordinal))
                        EnsureInspectionNoAvailable(ctx, newInspectionNo, entity.Id);
                    entity.InspectionNo = newInspectionNo;
                }
                entity.Status = inspection.Status;
                entity.ClosedAt = inspection.Status == QualityInspectionStatus.Closed
                    ? entity.ClosedAt ?? now
                    : null;
            }
            else
            {
                // 仿真/回填场景可携带历史时间戳（CreatedAt 非 default 时按其落库并按该日期编号）；
                // 正常录入不传时间戳，行为不变（now）。
                var created = inspection.CreatedAt == default ? now : inspection.CreatedAt;
                var inspectionNo = string.IsNullOrWhiteSpace(inspection.InspectionNo)
                    ? GenerateDailyNo(ctx.Inspections.Select(x => x.InspectionNo), $"QI-{created:yyyyMMdd}-")
                    : inspection.InspectionNo.Trim();
                EnsureInspectionNoAvailable(ctx, inspectionNo, 0);
                entity = new QualityInspection
                {
                    InspectionNo = inspectionNo,
                    CreatedAt = created,
                    UpdatedAt = inspection.UpdatedAt == default ? created : inspection.UpdatedAt,
                    Status = inspection.Status,
                    ClosedAt = inspection.Status == QualityInspectionStatus.Closed
                        ? inspection.ClosedAt ?? created
                        : null,
                };
                ctx.Inspections.Add(entity);
            }

            entity.Type = inspection.Type;
            entity.DeviceId = inspection.DeviceId.Trim();
            entity.DeviceName = inspection.DeviceName?.Trim() ?? string.Empty;
            entity.WorkOrderId = inspection.WorkOrderId;
            entity.ProductCode = inspection.ProductCode?.Trim() ?? string.Empty;
            entity.BatchNo = TrimToNull(inspection.BatchNo);
            entity.Sn = TrimToNull(inspection.Sn);
            entity.Inspector = inspection.Inspector?.Trim() ?? string.Empty;
            entity.Remark = TrimToNull(inspection.Remark);

            // 检验项与测量值整体替换（编辑场景旧项可能被删除/新增，逐项 diff 收益低）。
            var newItems = BuildItems(inspection.Items);
            if (inspection.Id > 0)
            {
                ctx.Measurements.RemoveRange(entity.Items.SelectMany(x => x.Measurements));
                ctx.InspectionItems.RemoveRange(entity.Items);
                entity.Items.Clear();
            }
            for (var i = 0; i < newItems.Count; i++)
            {
                newItems[i].SortOrder = i;
            }
            foreach (var item in newItems)
            {
                entity.Items.Add(item);
            }

            entity.Result = QualityEvaluation.EvaluateInspection(
                entity.Items.Select(x => x.Result).ToList());
            entity.SampleSize = inspection.SampleSize > 0
                ? inspection.SampleSize
                : newItems.Count == 0
                    ? 0
                    : newItems.Max(x => x.Measurements.Count);
            entity.LotSize = inspection.LotSize;
            entity.Aql = inspection.Aql;
            entity.AcceptanceNumber = inspection.AcceptanceNumber;
            entity.RejectionNumber = inspection.RejectionNumber;

            try
            {
                ctx.SaveChanges();
            }
            catch (DbUpdateException ex) when (IsUniqueConstraint(ex))
            {
                throw new InvalidOperationException(
                    $"Inspection number '{entity.InspectionNo}' already exists.", ex);
            }
            var saved = ctx.Inspections.AsNoTracking()
                .Include(x => x.Items).ThenInclude(x => x.Measurements)
                .First(x => x.Id == entity.Id);
            return ToDto(saved);
        }
    }

    public QualityInspectionDto? CloseInspection(int id)
    {
        lock (_writeLock)
        {
            using var ctx = _dbProvider.CreateQualityContext();
            var entity = ctx.Inspections
                .Include(x => x.Items).ThenInclude(x => x.Measurements)
                .FirstOrDefault(x => x.Id == id);
            if (entity is null)
                return null;
            if (entity.Status == QualityInspectionStatus.Void)
                throw new InvalidOperationException($"Quality inspection {id} is Void and cannot be closed.");
            if (entity.Status == QualityInspectionStatus.Closed)
                return ToDto(entity);
            // 待判定（无有效测量值）不允许关单，避免"无结论即归档"。
            if (entity.Result == QualityInspectionResult.Pending)
                throw new InvalidOperationException(
                    $"Quality inspection {id} is Pending (no measurements) and cannot be closed.");

            var now = DateTime.Now;
            entity.Status = QualityInspectionStatus.Closed;
            entity.ClosedAt ??= now;
            entity.UpdatedAt = now;
            ctx.SaveChanges();
            return ToDto(entity);
        }
    }

    public QualityInspectionDto? VoidInspection(int id)
    {
        lock (_writeLock)
        {
            using var ctx = _dbProvider.CreateQualityContext();
            var entity = ctx.Inspections
                .Include(x => x.Items).ThenInclude(x => x.Measurements)
                .FirstOrDefault(x => x.Id == id);
            if (entity is null)
                return null;
            if (entity.Status == QualityInspectionStatus.Void)
                return ToDto(entity); // 幂等：重复作废不报错、不改时间戳

            var now = DateTime.Now;
            entity.Status = QualityInspectionStatus.Void;
            entity.ClosedAt ??= now;
            entity.UpdatedAt = now;
            ctx.SaveChanges();
            return ToDto(entity);
        }
    }

    public bool DeleteInspection(int id)
    {
        lock (_writeLock)
        {
            using var ctx = _dbProvider.CreateQualityContext();
            var entity = ctx.Inspections
                .Include(x => x.Items).ThenInclude(x => x.Measurements)
                .FirstOrDefault(x => x.Id == id);
            if (entity is null)
                return false;
            // 仅允许物理删除未关闭的草稿；已关闭 / 已作废记录须保留可追溯，改走作废或保留。
            if (entity.Status != QualityInspectionStatus.Open)
                throw new InvalidOperationException(
                    $"Quality inspection {id} is {entity.Status} and cannot be deleted; void it instead.");

            // 解除引用该检验单的 NCR 关联，避免留下悬空 InspectionId。
            foreach (var ncr in ctx.Nonconformances.Where(x => x.InspectionId == id))
                ncr.InspectionId = null;

            ctx.Measurements.RemoveRange(entity.Items.SelectMany(x => x.Measurements));
            ctx.InspectionItems.RemoveRange(entity.Items);
            ctx.Inspections.Remove(entity);
            ctx.SaveChanges();
            return true;
        }
    }

    // ──────────── 不良处置单（NCR） ────────────

    public NonconformanceQueryResponse QueryNonconformances(NonconformanceQueryRequest request)
    {
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize <= 0 ? 20 : request.PageSize, 1, MaxPageSize);

        using var ctx = _dbProvider.CreateQualityContext();
        var query = ctx.Nonconformances.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(request.DeviceId))
        {
            var deviceId = request.DeviceId.Trim();
            query = query.Where(x => x.DeviceId == deviceId);
        }
        if (request.InspectionId.HasValue)
            query = query.Where(x => x.InspectionId == request.InspectionId.Value);
        if (request.UnclosedOnly)
            query = query.Where(x => x.Status != NonconformanceStatus.Closed);
        if (request.Status.HasValue)
            query = query.Where(x => x.Status == request.Status.Value);
        if (request.Disposition.HasValue)
            query = query.Where(x => x.Disposition == request.Disposition.Value);
        if (request.From.HasValue)
            query = query.Where(x => x.CreatedAt >= request.From.Value);
        if (request.To.HasValue)
            query = query.Where(x => x.CreatedAt <= request.To.Value);
        if (!string.IsNullOrWhiteSpace(request.Keyword))
        {
            var keyword = request.Keyword.Trim();
            query = query.Where(x =>
                x.NcrNo.Contains(keyword)
                || x.DefectName.Contains(keyword)
                || x.DeviceName.Contains(keyword)
                || (x.BatchNo != null && x.BatchNo.Contains(keyword))
                || (x.Sn != null && x.Sn.Contains(keyword))
                || (x.ItemName != null && x.ItemName.Contains(keyword)));
        }

        var total = query.Count();
        var items = query
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList()
            .Select(ToDto)
            .ToList();

        return new NonconformanceQueryResponse
        {
            Total = total,
            Page = page,
            PageSize = pageSize,
            Items = items,
        };
    }

    public NonconformanceDto UpsertNonconformance(NonconformanceDto nonconformance)
    {
        ArgumentNullException.ThrowIfNull(nonconformance);
        if (string.IsNullOrWhiteSpace(nonconformance.DefectName))
            throw new ArgumentException("DefectName is required.", nameof(nonconformance));

        lock (_writeLock)
        {
            using var ctx = _dbProvider.CreateQualityContext();
            var now = DateTime.Now;
            NonconformanceRecord entity;

            if (nonconformance.Id > 0)
            {
                entity = ctx.Nonconformances.FirstOrDefault(x => x.Id == nonconformance.Id)
                    ?? throw new KeyNotFoundException($"Nonconformance {nonconformance.Id} not found.");
                // 已关闭的 NCR 锁定：需先重新打开（UpdateNonconformanceStatus → Open）再编辑。
                if (entity.Status == NonconformanceStatus.Closed)
                    throw new InvalidOperationException(
                        $"Nonconformance {entity.Id} is Closed and cannot be edited; reopen it first.");
                // 乐观并发：UpdatedAt 不一致说明期间被他人修改。
                if (nonconformance.UpdatedAt != default && nonconformance.UpdatedAt != entity.UpdatedAt)
                    throw new InvalidOperationException(
                        $"Nonconformance {entity.Id} was modified by another user; reload and retry.");
                // 编辑路径若同时置为 Closed，同样走关闭必填校验（不因走保存入口而绕过）。
                if (nonconformance.Status == NonconformanceStatus.Closed)
                    EnsureClosable(
                        nonconformance.Disposition, nonconformance.RootCause,
                        nonconformance.Action, nonconformance.Owner);
                entity.UpdatedAt = now;
                if (!string.IsNullOrWhiteSpace(nonconformance.NcrNo))
                {
                    var newNcrNo = nonconformance.NcrNo.Trim();
                    if (!string.Equals(newNcrNo, entity.NcrNo, StringComparison.Ordinal))
                        EnsureNcrNoAvailable(ctx, newNcrNo, entity.Id);
                    entity.NcrNo = newNcrNo;
                }
                if (nonconformance.Status == NonconformanceStatus.Closed)
                    entity.ClosedAt ??= now;
                else
                    entity.ClosedAt = null;
            }
            else
            {
                // 与检验单一致：支持仿真/回填携带历史时间戳。
                // 说明：新增入口允许直接落 Closed/Void 记录（历史数据回填/仿真样本），关闭必填校验仅约束
                // 存量记录的关闭流转（UpdateNonconformanceStatus 与编辑入口置 Closed）。
                var created = nonconformance.CreatedAt == default ? now : nonconformance.CreatedAt;
                var ncrNo = string.IsNullOrWhiteSpace(nonconformance.NcrNo)
                    ? GenerateDailyNo(ctx.Nonconformances.Select(x => x.NcrNo), $"NCR-{created:yyyyMMdd}-")
                    : nonconformance.NcrNo.Trim();
                EnsureNcrNoAvailable(ctx, ncrNo, 0);
                entity = new NonconformanceRecord
                {
                    NcrNo = ncrNo,
                    CreatedAt = created,
                    UpdatedAt = nonconformance.UpdatedAt == default ? created : nonconformance.UpdatedAt,
                    CreatedBy = TrimToNull(nonconformance.CreatedBy),
                    ClosedAt = nonconformance.Status == NonconformanceStatus.Closed
                        ? nonconformance.ClosedAt ?? created
                        : null,
                };
                ctx.Nonconformances.Add(entity);
            }

            entity.InspectionId = nonconformance.InspectionId;
            entity.ItemName = TrimToNull(nonconformance.ItemName);
            entity.DeviceId = nonconformance.DeviceId?.Trim() ?? string.Empty;
            entity.DeviceName = nonconformance.DeviceName?.Trim() ?? string.Empty;
            entity.Sn = TrimToNull(nonconformance.Sn);
            entity.BatchNo = TrimToNull(nonconformance.BatchNo);
            entity.ProductCode = TrimToNull(nonconformance.ProductCode);
            entity.DefectName = nonconformance.DefectName.Trim();
            entity.Description = TrimToNull(nonconformance.Description);
            entity.Severity = nonconformance.Severity;
            entity.Qty = Math.Max(1, nonconformance.Qty);
            entity.Disposition = nonconformance.Disposition;
            entity.Status = nonconformance.Status;
            entity.Owner = TrimToNull(nonconformance.Owner);
            entity.RootCause = TrimToNull(nonconformance.RootCause);
            entity.Action = TrimToNull(nonconformance.Action);

            try
            {
                ctx.SaveChanges();
            }
            catch (DbUpdateException ex) when (IsUniqueConstraint(ex))
            {
                throw new InvalidOperationException($"NCR number '{entity.NcrNo}' already exists.", ex);
            }
            return ToDto(entity);
        }
    }

    public NonconformanceDto? UpdateNonconformanceStatus(
        int id,
        NonconformanceStatus status,
        NonconformanceDisposition? disposition,
        string? rootCause,
        string? action,
        string? owner = null)
    {
        lock (_writeLock)
        {
            using var ctx = _dbProvider.CreateQualityContext();
            var entity = ctx.Nonconformances.FirstOrDefault(x => x.Id == id);
            if (entity is null)
                return null;

            // 先按"目标值"校验，再落库，避免部分字段被提前修改。
            var targetDisposition = disposition ?? entity.Disposition;
            var targetRootCause = rootCause is not null ? TrimToNull(rootCause) : entity.RootCause;
            var targetAction = action is not null ? TrimToNull(action) : entity.Action;
            var targetOwner = owner is not null ? TrimToNull(owner) : entity.Owner;

            // 状态机守卫：已关闭单不可直接转处理中（须先重新打开为 Open）；关闭须满足必填校验。
            if (entity.Status == NonconformanceStatus.Closed && status == NonconformanceStatus.InProgress)
                throw new InvalidOperationException(
                    "Closed nonconformance must be reopened to Open before it can be set to InProgress.");
            if (status == NonconformanceStatus.Closed)
                EnsureClosable(targetDisposition, targetRootCause, targetAction, targetOwner);

            var now = DateTime.Now;
            entity.Status = status;
            entity.Disposition = targetDisposition;
            entity.RootCause = targetRootCause;
            entity.Action = targetAction;
            entity.Owner = targetOwner;
            entity.ClosedAt = status == NonconformanceStatus.Closed ? entity.ClosedAt ?? now : null;
            entity.UpdatedAt = now;

            ctx.SaveChanges();
            return ToDto(entity);
        }
    }

    /// <summary>NCR 关闭前置校验（单源）：处置方式不得为待定，且原因分析、纠正措施、负责人必填。</summary>
    private static void EnsureClosable(
        NonconformanceDisposition disposition,
        string? rootCause,
        string? action,
        string? owner)
    {
        if (disposition == NonconformanceDisposition.Pending)
            throw new InvalidOperationException("Cannot close nonconformance: disposition must not be Pending.");
        if (string.IsNullOrWhiteSpace(rootCause))
            throw new InvalidOperationException("Cannot close nonconformance: root cause is required.");
        if (string.IsNullOrWhiteSpace(action))
            throw new InvalidOperationException("Cannot close nonconformance: corrective action is required.");
        if (string.IsNullOrWhiteSpace(owner))
            throw new InvalidOperationException("Cannot close nonconformance: owner is required.");
    }

    // ──────────── 概览统计 ────────────

    public QualityOverviewDto GetOverview(QualityOverviewRequest request)
    {
        var to = request.To ?? DateTime.Now;
        var rangeStart = request.From ?? to.Date.AddDays(-29);
        var deviceId = string.IsNullOrWhiteSpace(request.DeviceId) ? null : request.DeviceId.Trim();

        using var ctx = _dbProvider.CreateQualityContext();
        // 基础统计与趋势：仅投影轻量列，不再加载检验项/测量值实体图（窗口较大时内存不再随测量值数量膨胀）。
        var inspectionQuery = ctx.Inspections.AsNoTracking()
            .Where(x => x.CreatedAt >= rangeStart && x.CreatedAt <= to && x.Status != QualityInspectionStatus.Void);
        var ncrQuery = ctx.Nonconformances.AsNoTracking()
            .Where(x => x.CreatedAt >= rangeStart && x.CreatedAt <= to);
        if (deviceId is not null)
        {
            inspectionQuery = inspectionQuery.Where(x => x.DeviceId == deviceId);
            ncrQuery = ncrQuery.Where(x => x.DeviceId == deviceId);
        }

        var inspections = inspectionQuery
            .Select(x => new InspectionHeadRow(x.CreatedAt, x.Result, x.Status))
            .ToList();
        var ncrs = ncrQuery
            .Select(x => new NcrStatRow(x.CreatedAt, x.Status, x.Disposition, x.DefectName, x.Qty))
            .ToList();

        var pass = inspections.Count(x => x.Result == QualityInspectionResult.Pass);
        var fail = inspections.Count(x => x.Result == QualityInspectionResult.Fail);
        var pending = inspections.Count(x => x.Result == QualityInspectionResult.Pending);

        // 过程能力：只读取计算所需的测量值列，按 设备 + 检验项 + 规格限 流式分组，
        // 内存中仅保留各组测量值（仍由 SpcCalculator.ComputeCapability 单源计算，口径不变）。
        var capabilityGroups = new Dictionary<CapabilityKey, List<double>>();
        var measurementQuery =
            from insp in ctx.Inspections.AsNoTracking()
            join item in ctx.InspectionItems.AsNoTracking() on insp.Id equals item.InspectionId
            join m in ctx.Measurements.AsNoTracking() on item.Id equals m.ItemId
            where insp.CreatedAt >= rangeStart && insp.CreatedAt <= to
                  && insp.Status != QualityInspectionStatus.Void
                  && (deviceId == null || insp.DeviceId == deviceId)
            select new
            {
                insp.DeviceId,
                insp.DeviceName,
                item.ItemName,
                item.Unit,
                item.LowerLimit,
                item.UpperLimit,
                m.Value,
            };
        foreach (var row in measurementQuery.AsEnumerable())
        {
            var key = new CapabilityKey(
                row.DeviceId, row.DeviceName, row.ItemName, row.Unit, row.LowerLimit, row.UpperLimit);
            if (!capabilityGroups.TryGetValue(key, out var values))
            {
                values = new List<double>();
                capabilityGroups.Add(key, values);
            }
            values.Add(row.Value);
        }
        var capabilityRowsAll = capabilityGroups
            .Select(g =>
            {
                var capability = SpcCalculator.ComputeCapability(
                    g.Value, g.Key.LowerLimit, g.Key.UpperLimit);
                return new QualityCapabilityRowDto
                {
                    DeviceId = g.Key.DeviceId,
                    DeviceName = g.Key.DeviceName,
                    ItemName = g.Key.ItemName,
                    Unit = g.Key.Unit,
                    LowerLimit = g.Key.LowerLimit,
                    UpperLimit = g.Key.UpperLimit,
                    SampleCount = capability.SampleCount,
                    Mean = capability.Mean,
                    StdDev = capability.StdDev,
                    Cp = capability.Cp,
                    Cpk = capability.Cpk,
                    OutOfSpecCount = capability.OutOfSpecCount,
                    EstimatedPpm = capability.EstimatedPpm,
                };
            })
            .OrderBy(x => x.Cpk.HasValue ? 0 : 1)
            .ThenBy(x => x.Cpk ?? double.MaxValue)
            .ThenByDescending(x => x.SampleCount)
            .ThenBy(x => x.ItemName, StringComparer.Ordinal)
            .ToList();
        var capabilityTotal = capabilityRowsAll.Count;
        var capabilityRows = capabilityRowsAll.Take(MaxCapabilityRows).ToList();

        // 每日趋势：短窗口补零成连续日期；长窗口只输出有数据的日期（防稀疏窗口生成巨大数组）。
        var byDay = inspections.GroupBy(x => x.CreatedAt.Date).ToDictionary(
            g => g.Key,
            g => (
                Total: g.Count(),
                Passed: g.Count(x => x.Result == QualityInspectionResult.Pass),
                Failed: g.Count(x => x.Result == QualityInspectionResult.Fail)));
        var ncrByDay = ncrs.GroupBy(x => x.CreatedAt.Date)
            .ToDictionary(g => g.Key, g => g.Count());
        var trend = new List<QualityTrendPointDto>();
        var dayCount = (to.Date - rangeStart.Date).Days + 1;
        if (dayCount is > 0 and <= 92)
        {
            for (var day = rangeStart.Date; day <= to.Date; day = day.AddDays(1))
            {
                byDay.TryGetValue(day, out var stats);
                ncrByDay.TryGetValue(day, out var ncrCount);
                trend.Add(new QualityTrendPointDto
                {
                    Date = day,
                    Inspections = stats.Total,
                    Passed = stats.Passed,
                    Failed = stats.Failed,
                    Nonconformances = ncrCount,
                });
            }
        }
        else
        {
            foreach (var day in byDay.Keys.Union(ncrByDay.Keys).OrderBy(x => x))
            {
                byDay.TryGetValue(day, out var stats);
                ncrByDay.TryGetValue(day, out var ncrCount);
                trend.Add(new QualityTrendPointDto
                {
                    Date = day,
                    Inspections = stats.Total,
                    Passed = stats.Passed,
                    Failed = stats.Failed,
                    Nonconformances = ncrCount,
                });
            }
        }

        return new QualityOverviewDto
        {
            From = rangeStart,
            To = to,
            InspectionCount = inspections.Count,
            PassCount = pass,
            FailCount = fail,
            PendingCount = pending,
            OpenInspectionCount = inspections.Count(x => x.Status == QualityInspectionStatus.Open),
            PassRate = pass + fail > 0 ? (double)pass / (pass + fail) : 0,
            NonconformanceCount = ncrs.Count,
            OpenNonconformanceCount = ncrs.Count(x => x.Status != NonconformanceStatus.Closed),
            NonconformanceQty = ncrs.Sum(x => x.Qty),
            DispositionStats = ncrs
                .GroupBy(x => x.Disposition)
                .Select(g => new QualityCountStatDto { Name = g.Key.ToString(), Count = g.Count() })
                .OrderByDescending(x => x.Count)
                .ThenBy(x => x.Name, StringComparer.Ordinal)
                .ToList(),
            TopDefects = ncrs
                .GroupBy(x => x.DefectName)
                .Select(g => new QualityCountStatDto { Name = g.Key, Count = g.Sum(x => x.Qty) })
                .OrderByDescending(x => x.Count)
                .ThenBy(x => x.Name, StringComparer.Ordinal)
                .Take(5)
                .ToList(),
            Capabilities = capabilityRows,
            CapabilityTotal = capabilityTotal,
            Trend = trend,
        };
    }

    public QualitySpcChartResponse? GetSpcChart(QualitySpcChartRequest request)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.DeviceId) || string.IsNullOrWhiteSpace(request.ItemName))
            return null;
        var deviceId = request.DeviceId.Trim();
        var itemName = request.ItemName.Trim();

        using var ctx = _dbProvider.CreateQualityContext();
        var query = ctx.Inspections.AsNoTracking()
            .Include(x => x.Items).ThenInclude(x => x.Measurements)
            .Where(x => x.DeviceId == deviceId
                        && x.Status != QualityInspectionStatus.Void
                        && x.Items.Any(item => item.ItemName == itemName));
        if (request.From.HasValue)
            query = query.Where(x => x.CreatedAt >= request.From.Value);
        if (request.To.HasValue)
            query = query.Where(x => x.CreatedAt <= request.To.Value);

        var inspections = query
            .OrderBy(x => x.CreatedAt)
            .ThenBy(x => x.Id)
            .ToList();
        if (inspections.Count == 0)
            return null;

        var values = new List<double>();
        QualityInspectionItem? latestItem = null;
        string? deviceName = null;
        foreach (var inspection in inspections)
        {
            var matched = inspection.Items
                .Where(item => item.ItemName == itemName)
                .OrderBy(item => item.SortOrder)
                .ToList();
            foreach (var item in matched)
            {
                latestItem = item;
                deviceName ??= inspection.DeviceName;
                foreach (var measurement in item.Measurements.OrderBy(m => m.Seq))
                {
                    if (double.IsFinite(measurement.Value))
                        values.Add(measurement.Value);
                }
            }
        }
        if (values.Count == 0 || latestItem is null)
            return null;

        var chart = SpcCalculator.BuildControlChart(values);
        return new QualitySpcChartResponse
        {
            DeviceId = deviceId,
            DeviceName = string.IsNullOrWhiteSpace(deviceName) ? deviceId : deviceName!,
            ItemName = itemName,
            Unit = latestItem.Unit,
            LowerLimit = latestItem.LowerLimit,
            UpperLimit = latestItem.UpperLimit,
            SampleCount = chart.SampleCount,
            CenterLine = chart.CenterLine,
            UpperControlLimit = chart.UpperControlLimit,
            LowerControlLimit = chart.LowerControlLimit,
            MovingRangeAverage = chart.MovingRangeAverage,
            MovingRangeUpperControlLimit = chart.MovingRangeUpperControlLimit,
            Values = values,
            Points = chart.Points.Select(p => new QualitySpcPointDto
            {
                Index = p.Index,
                Value = p.Value,
                IsOutOfControl = p.IsOutOfControl,
            }).ToList(),
            Violations = chart.Violations.Select(v => new QualitySpcViolationDto
            {
                Rule = (int)v.Rule,
                Index = v.Index,
            }).ToList(),
        };
    }

    // ──────────── 内部辅助 ────────────

    private readonly record struct InspectionHeadRow(
        DateTime CreatedAt, QualityInspectionResult Result, QualityInspectionStatus Status);

    private readonly record struct NcrStatRow(
        DateTime CreatedAt, NonconformanceStatus Status, NonconformanceDisposition Disposition, string DefectName, int Qty);

    private readonly record struct CapabilityKey(
        string DeviceId, string DeviceName, string ItemName, string Unit, double? LowerLimit, double? UpperLimit);

    private static void EnsureInspectionNoAvailable(QualityDbContext ctx, string inspectionNo, int excludeId)
    {
        if (ctx.Inspections.Any(x => x.InspectionNo == inspectionNo && x.Id != excludeId))
            throw new InvalidOperationException($"Inspection number '{inspectionNo}' already exists.");
    }

    private static void EnsureNcrNoAvailable(QualityDbContext ctx, string ncrNo, int excludeId)
    {
        if (ctx.Nonconformances.Any(x => x.NcrNo == ncrNo && x.Id != excludeId))
            throw new InvalidOperationException($"NCR number '{ncrNo}' already exists.");
    }

    /// <summary>是否是 SQLite 唯一/主键约束失败（跨进程并发写兜底由数据库唯一索引拦截）。</summary>
    private static bool IsUniqueConstraint(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqliteException { SqliteErrorCode: 19 })
                return true;
        }
        return false;
    }

    private static List<QualityInspectionItem> BuildItems(IReadOnlyList<QualityInspectionItemDto>? items)
    {
        var result = new List<QualityInspectionItem>();
        if (items is null) return result;

        foreach (var dto in items)
        {
            if (string.IsNullOrWhiteSpace(dto.ItemName))
                continue;

            var values = (dto.Measurements ?? []).Where(double.IsFinite).ToList();
            var item = new QualityInspectionItem
            {
                ItemName = dto.ItemName.Trim(),
                Unit = dto.Unit?.Trim() ?? string.Empty,
                Nominal = dto.Nominal,
                LowerLimit = dto.LowerLimit,
                UpperLimit = dto.UpperLimit,
                Remark = TrimToNull(dto.Remark),
                Result = QualityEvaluation.EvaluateItem(values, dto.LowerLimit, dto.UpperLimit),
            };
            for (var seq = 0; seq < values.Count; seq++)
            {
                item.Measurements.Add(new QualityMeasurement { Seq = seq, Value = values[seq] });
            }
            result.Add(item);
        }
        return result;
    }

    private static string GenerateDailyNo(IQueryable<string> existingNumbers, string prefix)
    {
        var existing = existingNumbers.Where(x => x.StartsWith(prefix)).ToList();
        var max = 0;
        foreach (var number in existing)
        {
            var suffix = number[prefix.Length..];
            if (int.TryParse(suffix, out var seq) && seq > max)
                max = seq;
        }
        return prefix + (max + 1).ToString("D3");
    }

    private static string? TrimToNull(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static QualityInspectionDto ToDto(QualityInspection entity) => new()
    {
        Id = entity.Id,
        InspectionNo = entity.InspectionNo,
        Type = entity.Type,
        DeviceId = entity.DeviceId,
        DeviceName = entity.DeviceName,
        WorkOrderId = entity.WorkOrderId,
        ProductCode = entity.ProductCode,
        BatchNo = entity.BatchNo,
        Sn = entity.Sn,
        SampleSize = entity.SampleSize,
        LotSize = entity.LotSize,
        Aql = entity.Aql,
        AcceptanceNumber = entity.AcceptanceNumber,
        RejectionNumber = entity.RejectionNumber,
        Status = entity.Status,
        Result = entity.Result,
        Inspector = entity.Inspector,
        Remark = entity.Remark,
        CreatedAt = entity.CreatedAt,
        UpdatedAt = entity.UpdatedAt,
        ClosedAt = entity.ClosedAt,
        Items = entity.Items
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Id)
            .Select(item => new QualityInspectionItemDto
            {
                Id = item.Id,
                ItemName = item.ItemName,
                Unit = item.Unit,
                Nominal = item.Nominal,
                LowerLimit = item.LowerLimit,
                UpperLimit = item.UpperLimit,
                Result = item.Result,
                Remark = item.Remark,
                Measurements = item.Measurements.OrderBy(m => m.Seq).Select(m => m.Value).ToList(),
            })
            .ToList(),
    };

    private static NonconformanceDto ToDto(NonconformanceRecord entity) => new()
    {
        Id = entity.Id,
        NcrNo = entity.NcrNo,
        InspectionId = entity.InspectionId,
        ItemName = entity.ItemName,
        DeviceId = entity.DeviceId,
        DeviceName = entity.DeviceName,
        Sn = entity.Sn,
        BatchNo = entity.BatchNo,
        ProductCode = entity.ProductCode,
        DefectName = entity.DefectName,
        Description = entity.Description,
        Severity = entity.Severity,
        Qty = entity.Qty,
        Disposition = entity.Disposition,
        Status = entity.Status,
        Owner = entity.Owner,
        RootCause = entity.RootCause,
        Action = entity.Action,
        CreatedBy = entity.CreatedBy,
        CreatedAt = entity.CreatedAt,
        UpdatedAt = entity.UpdatedAt,
        ClosedAt = entity.ClosedAt,
    };
}
