using Kanban.Client;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Services;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;

namespace MainAPP.Services;

/// <summary>
/// 质量体系数据服务（Local/Remote 双模式）：
/// Local 直连本机 <see cref="IQualityRepository"/>（quality.db）；Remote 经 SignalR（查询走监控连接，写入走管理连接）。
/// ViewModel 只依赖本接口，不感知运行模式差异。
/// </summary>
public interface IQualityService
{
    bool IsRemote { get; }

    Task<QualityOverviewDto> GetOverviewAsync(QualityOverviewRequest request, CancellationToken ct = default);
    Task<QualityInspectionQueryResponse> QueryInspectionsAsync(QualityInspectionQueryRequest request, CancellationToken ct = default);
    Task<QualityInspectionDto?> GetInspectionAsync(int id, CancellationToken ct = default);
    Task<QualityInspectionDto> SaveInspectionAsync(QualityInspectionDto inspection, CancellationToken ct = default);
    Task<QualityInspectionDto?> CloseInspectionAsync(int id, CancellationToken ct = default);
    Task<QualityInspectionDto?> VoidInspectionAsync(int id, CancellationToken ct = default);
    Task DeleteInspectionAsync(int id, CancellationToken ct = default);

    Task<NonconformanceQueryResponse> QueryNonconformancesAsync(NonconformanceQueryRequest request, CancellationToken ct = default);
    Task<QualitySpcChartResponse?> GetSpcChartAsync(QualitySpcChartRequest request, CancellationToken ct = default);
    Task<NonconformanceDto> SaveNonconformanceAsync(NonconformanceDto nonconformance, CancellationToken ct = default);
    Task<NonconformanceDto?> UpdateNonconformanceStatusAsync(
        int id,
        NonconformanceStatus status,
        NonconformanceDisposition? disposition,
        string? rootCause,
        string? action,
        string? owner = null,
        CancellationToken ct = default);
}

/// <summary><see cref="IQualityService"/> 的默认实现。</summary>
public sealed class QualityService : IQualityService
{
    private readonly IQualityRepository _repository;
    private readonly IRuntimeMode _runtimeMode;
    private readonly KanbanDataClient? _monitorClient;
    private readonly KanbanAdminClient? _adminClient;

    public QualityService(
        IQualityRepository repository,
        IRuntimeMode runtimeMode,
        KanbanDataClient? monitorClient = null,
        KanbanAdminClient? adminClient = null)
    {
        _repository = repository;
        _runtimeMode = runtimeMode;
        _monitorClient = monitorClient;
        _adminClient = adminClient;
    }

    public bool IsRemote => _runtimeMode.IsRemote;

    public async Task<QualityOverviewDto> GetOverviewAsync(QualityOverviewRequest request, CancellationToken ct = default)
    {
        if (!IsRemote) return _repository.GetOverview(request);
        await EnsureMonitorConnectedAsync(ct);
        return await _monitorClient!.GetQualityOverviewAsync(request, ct);
    }

    public async Task<QualityInspectionQueryResponse> QueryInspectionsAsync(
        QualityInspectionQueryRequest request, CancellationToken ct = default)
    {
        if (!IsRemote) return _repository.QueryInspections(request);
        await EnsureMonitorConnectedAsync(ct);
        return await _monitorClient!.QueryQualityInspectionsAsync(request, ct);
    }

    public async Task<QualityInspectionDto?> GetInspectionAsync(int id, CancellationToken ct = default)
    {
        if (!IsRemote) return _repository.GetInspection(id);
        await EnsureMonitorConnectedAsync(ct);
        return await _monitorClient!.GetQualityInspectionAsync(id, ct);
    }

    public async Task<QualityInspectionDto> SaveInspectionAsync(
        QualityInspectionDto inspection, CancellationToken ct = default)
    {
        if (!IsRemote) return _repository.UpsertInspection(inspection);
        await EnsureAdminConnectedAsync(ct);
        return await _adminClient!.UpsertQualityInspectionAsync(inspection, ct);
    }

    public async Task<QualityInspectionDto?> CloseInspectionAsync(int id, CancellationToken ct = default)
    {
        if (!IsRemote) return _repository.CloseInspection(id);
        await EnsureAdminConnectedAsync(ct);
        return await _adminClient!.CloseQualityInspectionAsync(id, ct);
    }

    public async Task<QualityInspectionDto?> VoidInspectionAsync(int id, CancellationToken ct = default)
    {
        if (!IsRemote) return _repository.VoidInspection(id);
        await EnsureAdminConnectedAsync(ct);
        return await _adminClient!.VoidQualityInspectionAsync(id, ct);
    }

    public async Task DeleteInspectionAsync(int id, CancellationToken ct = default)
    {
        if (!IsRemote)
        {
            _repository.DeleteInspection(id);
            return;
        }
        await EnsureAdminConnectedAsync(ct);
        await _adminClient!.DeleteQualityInspectionAsync(id, ct);
    }

    public async Task<NonconformanceQueryResponse> QueryNonconformancesAsync(
        NonconformanceQueryRequest request, CancellationToken ct = default)
    {
        if (!IsRemote) return _repository.QueryNonconformances(request);
        await EnsureMonitorConnectedAsync(ct);
        return await _monitorClient!.QueryNonconformancesAsync(request, ct);
    }

    public async Task<QualitySpcChartResponse?> GetSpcChartAsync(
        QualitySpcChartRequest request, CancellationToken ct = default)
    {
        if (!IsRemote) return _repository.GetSpcChart(request);
        await EnsureMonitorConnectedAsync(ct);
        return await _monitorClient!.GetQualitySpcChartAsync(request, ct);
    }

    public async Task<NonconformanceDto> SaveNonconformanceAsync(
        NonconformanceDto nonconformance, CancellationToken ct = default)
    {
        if (!IsRemote) return _repository.UpsertNonconformance(nonconformance);
        await EnsureAdminConnectedAsync(ct);
        return await _adminClient!.UpsertNonconformanceAsync(nonconformance, ct);
    }

    public async Task<NonconformanceDto?> UpdateNonconformanceStatusAsync(
        int id,
        NonconformanceStatus status,
        NonconformanceDisposition? disposition,
        string? rootCause,
        string? action,
        string? owner = null,
        CancellationToken ct = default)
    {
        if (!IsRemote)
            return _repository.UpdateNonconformanceStatus(id, status, disposition, rootCause, action, owner);
        await EnsureAdminConnectedAsync(ct);
        return await _adminClient!.UpdateNonconformanceStatusAsync(id, status, disposition, rootCause, action, owner, ct);
    }

    private async Task EnsureMonitorConnectedAsync(CancellationToken ct)
    {
        if (_monitorClient is null)
            throw new InvalidOperationException("Remote quality query requires KanbanDataClient.");
        if (!_monitorClient.IsConnected)
            await _monitorClient.ConnectAsync(ct);
    }

    private async Task EnsureAdminConnectedAsync(CancellationToken ct)
    {
        if (_adminClient is null)
            throw new InvalidOperationException("Remote quality write requires KanbanAdminClient.");
        if (!_adminClient.IsConnected)
            await _adminClient.ConnectAsync(ct);
    }
}
