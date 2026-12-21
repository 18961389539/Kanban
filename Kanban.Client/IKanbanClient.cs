using Kanban.Contracts.Dtos;

namespace Kanban.Client;

/// <summary>
/// 客户端监控域接口（展示/查询/订阅）：由 <see cref="KanbanDataClient"/> 实现。
/// 与契约 <c>IKanbanHubServer</c>（监控域）一一对应，按能力域拆分管理接口
/// <see cref="IKanbanAdminClient"/>——调用方按需依赖窄接口，新功能按域落位。
/// </summary>
public interface IKanbanMonitoringClient
{
    Task<IReadOnlyList<DeviceSnapshotDto>> GetCurrentSnapshotsAsync(CancellationToken ct = default);
    Task SubscribeSnapshotsAsync(CancellationToken ct = default);
    Task SubscribeAlarmEventsAsync(long afterSeq, CancellationToken ct = default);
    Task SubscribeStatusEventsAsync(long afterSeq, CancellationToken ct = default);
    Task<HistoryQueryResponse> QueryHistoryAsync(HistoryQueryRequest request, CancellationToken ct = default);

    /// <summary>产量窗口服务端分析（KPI + 15 分钟抽样）。旧 Collector 无此方法时由调用方回退分页全量。</summary>
    Task<ProductionWindowAnalysisDto> QueryProductionWindowAnalysisAsync(HistoryQueryRequest request, CancellationToken ct = default);

    /// <summary>报警窗口服务端统计（KPI + Top + 最近事件）。旧 Collector 无此方法时由调用方回退分页全量。</summary>
    Task<AlarmWindowStatsDto> QueryAlarmWindowStatsAsync(HistoryQueryRequest request, CancellationToken ct = default);

    /// <summary>状态窗口服务端分析。旧 Collector 无此方法时由调用方回退分页全量。</summary>
    Task<StatusWindowAnalysisDto> QueryStatusWindowAnalysisAsync(HistoryQueryRequest request, CancellationToken ct = default);

    /// <summary>复盘窗口服务端分析。旧 Collector 无此方法时由调用方回退批量全量。</summary>
    Task<ReviewWindowAnalysisDto> QueryReviewAnalysisAsync(HistoryQueryRequest request, CancellationToken ct = default);

    /// <summary>批量历史查询：多个子查询一次往返。旧 Collector 无此方法时由调用方回退逐条全量。</summary>
    Task<BatchHistoryQueryResponse> QueryHistoryBatchAsync(BatchHistoryQueryRequest request, CancellationToken ct = default);

    /// <summary>SN 序列号追溯查询（按 SN 精确 / 工单 / 设备+时间范围，服务端分页）。</summary>
    Task<SnEventQueryResponse> QuerySnEventsAsync(SnEventQueryRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<DeviceConfigDto>> GetDevicesAsync(CancellationToken ct = default);
    Task<WorkOrderDto?> GetCurrentWorkOrderAsync(string deviceId, CancellationToken ct = default);
    Task<WorkOrderProductionSummaryDto> GetWorkOrderProductionSummaryAsync(int workOrderId, CancellationToken ct = default);
    Task<ShiftProgressDto> GetShiftProgressAsync(CancellationToken ct = default);
    Task SubscribeMetaAsync(CancellationToken ct = default);
    Task<string> GetServerVersionAsync(CancellationToken ct = default);
    Task<bool> GetDisplayCarouselEnabledAsync(CancellationToken ct = default);
    Task<int> GetLanguageAsync(CancellationToken ct = default);
    Task<string> GetLanguageCodeAsync(CancellationToken ct = default);
    Task<IReadOnlyList<LocalizationOverrideDto>> GetLocalizationOverridesAsync(CancellationToken ct = default);
    void OnLocalizationChanged(Action<LocalizationChangedDto> handler);

    /// <summary>工单列表（只读管理页数据源）。</summary>
    Task<IReadOnlyList<WorkOrderDto>> GetWorkOrdersAsync(CancellationToken ct = default);

    /// <summary>采集设置快照（只读设置页数据源）。</summary>
    Task<CollectorSettingsDto> GetCollectorSettingsAsync(CancellationToken ct = default);

    /// <summary>审计日志分页查询（只读审计页数据源）。</summary>
    Task<AuditLogQueryResponse> QueryAuditLogsAsync(AuditLogQueryRequest request, CancellationToken ct = default);

    /// <summary>核对审计记录链是否连续。</summary>
    Task<AuditChainReportDto> VerifyAuditChainAsync(CancellationToken ct = default);

    /// <summary>配方列表（只读数据源）。</summary>
    Task<IReadOnlyList<RecipeDto>> GetRecipesAsync(CancellationToken ct = default);

    /// <summary>查询当前活跃报警状态快照（活跃报警墙直查真源）。</summary>
    Task<IReadOnlyList<ActiveAlarmStateDto>> QueryActiveAlarmStatesAsync(string? deviceId = null, CancellationToken ct = default);

    /// <summary>质量检验单分页查询（服务端分页 + 过滤）。</summary>
    Task<QualityInspectionQueryResponse> QueryQualityInspectionsAsync(QualityInspectionQueryRequest request, CancellationToken ct = default);

    /// <summary>单张质量检验单明细（含检验项与测量值）。</summary>
    Task<QualityInspectionDto?> GetQualityInspectionAsync(int id, CancellationToken ct = default);

    /// <summary>质量概览（检验合格率、NCR 分布、过程能力 Cp/Cpk、每日趋势）。</summary>
    Task<QualityOverviewDto> GetQualityOverviewAsync(QualityOverviewRequest request, CancellationToken ct = default);

    /// <summary>不良处置单（NCR）分页查询。</summary>
    Task<NonconformanceQueryResponse> QueryNonconformancesAsync(NonconformanceQueryRequest request, CancellationToken ct = default);

    /// <summary>SPC I-MR 控制图数据；无数据返回 null。</summary>
    Task<QualitySpcChartResponse?> GetQualitySpcChartAsync(QualitySpcChartRequest request, CancellationToken ct = default);
}

/// <summary>
/// 客户端管理域接口（Collector 单写者的管理写入口）：由 <see cref="KanbanAdminClient"/> 实现。
/// 与契约 <c>IKanbanAdminServer</c> 对应。
/// </summary>
public interface IKanbanAdminClient
{
    IDisposable OnRecipeApplyProgress(Action<RecipeApplyProgressDto> handler);
    Task RecordAuditAsync(AuditLogRecordRequest request, CancellationToken ct = default);
    Task SaveDevicesAsync(IReadOnlyList<DeviceConfigDto> devices, CancellationToken ct = default);
    Task<bool> HasDeviceBackupAsync(CancellationToken ct = default);
    Task<IReadOnlyList<DeviceConfigDto>?> RollbackDevicesAsync(CancellationToken ct = default);
    Task<WorkOrderDto> UpsertWorkOrderAsync(WorkOrderDto workOrder, CancellationToken ct = default);
    Task DeleteWorkOrderAsync(int workOrderId, CancellationToken ct = default);
    Task SaveCollectorSettingsAsync(CollectorSettingsDto settings, CancellationToken ct = default);
    Task SaveRecipesAsync(List<RecipeDto> recipes, CancellationToken ct = default);
    Task<RecipeApplyResultDto> ApplyRecipeAsync(string deviceId, string recipeId, CancellationToken ct = default);

    /// <summary>
    /// 一键清零全部设备的 OEE（危险写操作，调用方负责二次确认）。
    /// PLC 清零触发位与软件侧产量/时间/报警累计均由持有 PLC 连接的 Collector 执行。
    /// </summary>
    Task<OeeResetAllResultDto> ResetAllOeeAsync(CancellationToken ct = default);

    /// <summary>新增/更新质量检验单（判定结果由服务端按规格限重算）。</summary>
    Task<QualityInspectionDto> UpsertQualityInspectionAsync(QualityInspectionDto inspection, CancellationToken ct = default);

    /// <summary>关闭质量检验单（置 Closed 并写 ClosedAt）。</summary>
    Task<QualityInspectionDto?> CloseQualityInspectionAsync(int id, CancellationToken ct = default);

    /// <summary>作废质量检验单（置 Void 并写 ClosedAt）。</summary>
    Task<QualityInspectionDto?> VoidQualityInspectionAsync(int id, CancellationToken ct = default);

    /// <summary>删除质量检验单（仅允许 Open 草稿；级联删除检验项与测量值）。</summary>
    Task DeleteQualityInspectionAsync(int id, CancellationToken ct = default);

    /// <summary>新增/更新不良处置单（NCR）。</summary>
    Task<NonconformanceDto> UpsertNonconformanceAsync(NonconformanceDto nonconformance, CancellationToken ct = default);

    /// <summary>更新不良处置单状态/处置方式/原因分析/纠正措施/负责人。</summary>
    Task<NonconformanceDto?> UpdateNonconformanceStatusAsync(
        int id,
        Kanban.Contracts.Enums.NonconformanceStatus status,
        Kanban.Contracts.Enums.NonconformanceDisposition? disposition,
        string? rootCause,
        string? action,
        string? owner = null,
        CancellationToken ct = default);
}
