using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Services;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using Kanban.Contracts.Metrics;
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
    bool DeleteInspection(int id);

    NonconformanceQueryResponse QueryNonconformances(NonconformanceQueryRequest request);
    NonconformanceDto UpsertNonconformance(NonconformanceDto nonconformance);
    NonconformanceDto? UpdateNonconformanceStatus(
        int id,
        NonconformanceStatus status,
        NonconformanceDisposition? disposition,
        string? rootCause,
        string? action);

    QualityOverviewDto GetOverview(QualityOverviewRequest request);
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
        if (string.IsNullOrWhiteSpace(inspection.DeviceId))
            throw new ArgumentException("DeviceId is required.", nameof(inspection));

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

                entity.UpdatedAt = now;
                if (!string.IsNullOrWhiteSpace(inspection.InspectionNo))
                    entity.InspectionNo = inspection.InspectionNo.Trim();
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
                entity = new QualityInspection
                {
                    InspectionNo = string.IsNullOrWhiteSpace(inspection.InspectionNo)
                        ? GenerateDailyNo(ctx.Inspections.Select(x => x.InspectionNo), $"QI-{created:yyyyMMdd}-")
                        : inspection.InspectionNo.Trim(),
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
                : entity.Items.FirstOrDefault(x => x.Measurements.Count > 0)?.Measurements.Count ?? 0;

            ctx.SaveChanges();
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

            var now = DateTime.Now;
            entity.Status = QualityInspectionStatus.Closed;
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
                || (x.Sn != null && x.Sn.Contains(keyword)));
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
                entity.UpdatedAt = now;
                if (!string.IsNullOrWhiteSpace(nonconformance.NcrNo))
                    entity.NcrNo = nonconformance.NcrNo.Trim();
                if (nonconformance.Status == NonconformanceStatus.Closed)
                    entity.ClosedAt ??= now;
                else
                    entity.ClosedAt = null;
            }
            else
            {
                // 与检验单一致：支持仿真/回填携带历史时间戳。
                var created = nonconformance.CreatedAt == default ? now : nonconformance.CreatedAt;
                entity = new NonconformanceRecord
                {
                    NcrNo = string.IsNullOrWhiteSpace(nonconformance.NcrNo)
                        ? GenerateDailyNo(ctx.Nonconformances.Select(x => x.NcrNo), $"NCR-{created:yyyyMMdd}-")
                        : nonconformance.NcrNo.Trim(),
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

            ctx.SaveChanges();
            return ToDto(entity);
        }
    }

    public NonconformanceDto? UpdateNonconformanceStatus(
        int id,
        NonconformanceStatus status,
        NonconformanceDisposition? disposition,
        string? rootCause,
        string? action)
    {
        lock (_writeLock)
        {
            using var ctx = _dbProvider.CreateQualityContext();
            var entity = ctx.Nonconformances.FirstOrDefault(x => x.Id == id);
            if (entity is null)
                return null;

            var now = DateTime.Now;
            entity.Status = status;
            if (disposition.HasValue)
                entity.Disposition = disposition.Value;
            if (rootCause is not null)
                entity.RootCause = TrimToNull(rootCause);
            if (action is not null)
                entity.Action = TrimToNull(action);
            entity.ClosedAt = status == NonconformanceStatus.Closed ? entity.ClosedAt ?? now : null;
            entity.UpdatedAt = now;

            ctx.SaveChanges();
            return ToDto(entity);
        }
    }

    // ──────────── 概览统计 ────────────

    public QualityOverviewDto GetOverview(QualityOverviewRequest request)
    {
        var to = request.To ?? DateTime.Now;
        var from = request.From ?? to.Date.AddDays(-29);
        var deviceId = string.IsNullOrWhiteSpace(request.DeviceId) ? null : request.DeviceId.Trim();

        using var ctx = _dbProvider.CreateQualityContext();
        var inspectionQuery = ctx.Inspections.AsNoTracking()
            .Include(x => x.Items).ThenInclude(x => x.Measurements)
            .Where(x => x.CreatedAt >= from && x.CreatedAt <= to && x.Status != QualityInspectionStatus.Void);
        var ncrQuery = ctx.Nonconformances.AsNoTracking()
            .Where(x => x.CreatedAt >= from && x.CreatedAt <= to);
        if (deviceId is not null)
        {
            inspectionQuery = inspectionQuery.Where(x => x.DeviceId == deviceId);
            ncrQuery = ncrQuery.Where(x => x.DeviceId == deviceId);
        }

        var inspections = inspectionQuery.ToList();
        var ncrs = ncrQuery.ToList();

        var pass = inspections.Count(x => x.Result == QualityInspectionResult.Pass);
        var fail = inspections.Count(x => x.Result == QualityInspectionResult.Fail);
        var pending = inspections.Count(x => x.Result == QualityInspectionResult.Pending);

        // 过程能力：按 设备 + 检验项 + 规格限 分组聚合全部测量值。
        var capabilityRows = inspections
            .SelectMany(insp => insp.Items.SelectMany(item => item.Measurements.Select(m => new
            {
                insp.DeviceId,
                insp.DeviceName,
                item.ItemName,
                item.Unit,
                item.LowerLimit,
                item.UpperLimit,
                m.Value,
            })))
            .GroupBy(x => new { x.DeviceId, x.DeviceName, x.ItemName, x.Unit, x.LowerLimit, x.UpperLimit })
            .Select(g =>
            {
                var capability = SpcCalculator.ComputeCapability(
                    g.Select(x => x.Value).ToList(), g.Key.LowerLimit, g.Key.UpperLimit);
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
            .Take(MaxCapabilityRows)
            .ToList();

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
        var dayCount = (to.Date - from.Date).Days + 1;
        if (dayCount is > 0 and <= 92)
        {
            for (var day = from.Date; day <= to.Date; day = day.AddDays(1))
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
            From = from,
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
            Trend = trend,
        };
    }

    // ──────────── 内部辅助 ────────────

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
