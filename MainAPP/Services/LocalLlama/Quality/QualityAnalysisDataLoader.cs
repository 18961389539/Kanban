using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Metrics;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>
/// 质量分析数据加载器：所有读取都复用现有单源服务（IQualityService / IHistoryService 家族 /
/// DeviceRepository / KnowledgeBaseService），本地与远程模式一致，不直接拼 SQL、不绕过权限。
/// </summary>
public sealed class QualityAnalysisDataLoader : IQualityAnalysisData
{
    private const int PageBatchSize = 200;
    private const int MaxPagesPerQuery = 100;

    private readonly IQualityService _quality;
    private readonly IProductionHistoryReader _production;
    private readonly IAlarmHistoryService _alarms;
    private readonly IDefectHistoryReader _defects;
    private readonly ISnEventStore? _serials;
    private readonly WorkOrderRepository _orders;
    private readonly DeviceRepository _devices;
    private readonly KnowledgeBaseService? _knowledge;

    public QualityAnalysisDataLoader(
        IQualityService quality,
        IProductionHistoryReader production,
        IAlarmHistoryService alarms,
        IDefectHistoryReader defects,
        WorkOrderRepository orders,
        DeviceRepository devices,
        ISnEventStore? serials = null,
        KnowledgeBaseService? knowledge = null)
    {
        _quality = quality;
        _production = production;
        _alarms = alarms;
        _defects = defects;
        _orders = orders;
        _devices = devices;
        _serials = serials;
        _knowledge = knowledge;
    }

    public QualityRecordSet Load(QualityAnalysisOptions options, DateTime now)
    {
        var devices = _devices.GetDevicesSnapshot().ToList();
        var selected = SelectDevices(devices, options);
        if (selected.Count == 0 && !string.IsNullOrWhiteSpace(options.DeviceName))
        {
            return new QualityRecordSet([], [], [], [], [], [], devices, [], null, [],
                AssistantQualityVocabulary.FormatResult(AssistantQualityVocabulary.UnknownDevice, options.DeviceName!.Trim()));
        }
        var ids = selected.Select(d => d.Id).ToList();
        var deviceId = selected.Count == 1 ? selected[0].Id : null;
        var singleId = options.DeviceId ?? deviceId;

        // 多带 1 天基线：生产日志与缺陷快照均为班次内累计值，窗口差分必须能看到窗口前同实例末条。
        var baselineFrom = options.From.AddDays(-1);
        var logs = ids.Count > 0
            ? _production.QueryProductionLogsBatchStrict(baselineFrom, options.To, ids)
                .Values.SelectMany(x => x).ToList()
            : _production.QueryProductionLogs(baselineFrom, options.To);

        var defectBounds = new List<DefectHistoryPoint>();
        foreach (var device in selected)
        {
            var bounds = _defects.QueryWindowBounds(options.From, options.To, device.Id);
            foreach (var row in bounds)
                defectBounds.Add(new DefectHistoryPoint(
                    row.DefectId, row.DefectName, row.Timestamp, row.Count, row.ShiftName));
        }

        var alarms = _alarms.QueryAlarmEventsStrict(options.From, options.To);
        if (ids.Count > 0)
        {
            var idSet = ids.ToHashSet(StringComparer.Ordinal);
            alarms = alarms.Where(a => idSet.Contains(a.DeviceId)).ToList();
        }

        var (inspections, inspectionsTotal) = LoadAllInspections(options.From, options.To, singleId);
        var (ncrs, ncrsTotal) = LoadAllNcrs(options.From, options.To, singleId);

        var orders = _orders.GetSnapshot().ToList();
        var (snEvents, snTotal) = LoadAllSnEvents(singleId, options.From, options.To);

        var overview = _quality.GetOverviewAsync(new QualityOverviewRequest
        {
            From = options.From,
            To = options.To,
            DeviceId = singleId,
        }).GetAwaiter().GetResult();

        var coverage = new QualityDataCoverage(
            inspectionsTotal,
            inspections.Count,
            ncrsTotal,
            ncrs.Count,
            snTotal,
            snEvents.Count);

        return new QualityRecordSet(
            logs, defectBounds, alarms, inspections, ncrs, orders, devices, snEvents,
            overview, SearchKnowledge(options), Coverage: coverage);
    }

    private (List<QualityInspectionDto> Items, int Total) LoadAllInspections(DateTime from, DateTime to, string? deviceId)
    {
        var items = new List<QualityInspectionDto>();
        var total = 0;
        for (var page = 1; page <= MaxPagesPerQuery; page++)
        {
            var response = _quality.QueryInspectionsAsync(new QualityInspectionQueryRequest
            {
                From = from,
                To = to,
                DeviceId = deviceId,
                Page = page,
                PageSize = PageBatchSize,
            }).GetAwaiter().GetResult();
            if (page == 1)
                total = response.Total;
            if (response.Items.Count == 0)
                break;
            items.AddRange(response.Items);
            if (items.Count >= response.Total || response.Items.Count < PageBatchSize)
                break;
        }
        return (items, Math.Max(total, items.Count));
    }

    private (List<NonconformanceDto> Items, int Total) LoadAllNcrs(DateTime from, DateTime to, string? deviceId)
    {
        var items = new List<NonconformanceDto>();
        var total = 0;
        for (var page = 1; page <= MaxPagesPerQuery; page++)
        {
            var response = _quality.QueryNonconformancesAsync(new NonconformanceQueryRequest
            {
                From = from,
                To = to,
                DeviceId = deviceId,
                Page = page,
                PageSize = PageBatchSize,
            }).GetAwaiter().GetResult();
            if (page == 1)
                total = response.Total;
            if (response.Items.Count == 0)
                break;
            items.AddRange(response.Items);
            if (items.Count >= response.Total || response.Items.Count < PageBatchSize)
                break;
        }
        return (items, Math.Max(total, items.Count));
    }

    private (List<SnEventRecord> Items, int Total) LoadAllSnEvents(string? deviceId, DateTime from, DateTime to)
    {
        if (_serials is null)
            return ([], 0);
        var items = new List<SnEventRecord>();
        var total = 0;
        for (var page = 1; page <= MaxPagesPerQuery; page++)
        {
            var response = _serials.QueryByTimeRange(deviceId, from, to, page, PageBatchSize);
            if (page == 1)
                total = response.Total;
            if (response.Items.Count == 0)
                break;
            items.AddRange(response.Items);
            if (items.Count >= response.Total || response.Items.Count < PageBatchSize)
                break;
        }
        return (items, Math.Max(total, items.Count));
    }

    /// <summary>检索带原因分析的历史 NCR（不限时间窗，用于追溯相似历史质量问题）。</summary>
    public IReadOnlyList<NonconformanceDto> LoadHistoricalNcrs(string? keyword, string? deviceId, int limit)
    {
        var response = _quality.QueryNonconformancesAsync(new NonconformanceQueryRequest
        {
            Keyword = keyword,
            DeviceId = deviceId,
            PageSize = Math.Clamp(limit <= 0 ? 20 : limit, 1, PageBatchSize),
        }).GetAwaiter().GetResult();
        return response.Items;
    }

    private IReadOnlyList<string> SearchKnowledge(QualityAnalysisOptions options)
    {
        if (_knowledge is null)
            return [];
        var query = options.DefectName ?? options.ProductCode ?? options.BatchNo;
        if (string.IsNullOrWhiteSpace(query))
            return [];
        var result = _knowledge.Search(new KnowledgeSearchRequest(
            query, "", options.DeviceName ?? "", options.ProductCode ?? "", "", null));
        return result.Hits.Take(2).Select(hit => hit.Document.Title).ToList();
    }

    private static List<Device> SelectDevices(IReadOnlyList<Device> devices, QualityAnalysisOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.DeviceId))
        {
            var id = options.DeviceId.Trim();
            var byId = devices.Where(d => string.Equals(d.Id, id, StringComparison.Ordinal)).ToList();
            return byId.Count > 0 ? byId : [];
        }
        if (!string.IsNullOrWhiteSpace(options.DeviceName))
        {
            var name = options.DeviceName.Trim();
            return devices.Where(d => string.Equals(d.Name?.Trim(), name, StringComparison.Ordinal)).ToList();
        }
        return devices.ToList();
    }
}
