using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Mapping;
using Kanban.Contracts.Abstractions;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using Kanban.Collector.Core.Localization;
using Kanban.Collector.Core.Services;
using Kanban.Collector.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace Kanban.Collector.Hubs;

/// <summary>
/// 管理域 Hub：仅挂载配置、工单、配方、采集设置和远程审计写入。
/// 与只读 KanbanHub 使用不同路径，监控连接不会暴露这些方法。
/// </summary>
public sealed class KanbanAdminHub : Hub<IKanbanHubClient>, IKanbanAdminServer
{
    private readonly ConfigSyncHandler _configSyncHandler;
    private readonly IAuditService _auditService;
    private readonly ILogger<KanbanAdminHub> _logger;
    private readonly IPlcDataAcquisitionService? _dataAcquisitionService;
    private readonly IQualityRepository? _qualityRepository;

    public KanbanAdminHub(
        ConfigSyncHandler configSyncHandler,
        IAuditService auditService,
        ILogger<KanbanAdminHub> logger,
        IPlcDataAcquisitionService? dataAcquisitionService = null,
        IQualityRepository? qualityRepository = null)
    {
        _configSyncHandler = configSyncHandler;
        _auditService = auditService;
        _logger = logger;
        _dataAcquisitionService = dataAcquisitionService;
        _qualityRepository = qualityRepository;
    }

    public Task RecordAuditAsync(AuditLogRecordRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        _auditService.Record(
            request.Action,
            request.TargetType,
            request.TargetId,
            request.Succeeded,
            request.Detail,
            ResolveOperator(),
            request.BeforeJson,
            request.AfterJson);
        return Task.CompletedTask;
    }

    public async Task SaveDevicesAsync(IReadOnlyList<DeviceConfigDto> devices)
    {
        try
        {
            await _configSyncHandler.SaveDevicesAsync(devices);
            AuditLog.Record("Device.SaveBatch", "Device", null,
                detail: ServerText.Format("Sv_Audit_SaveDevices", "保存 {0} 台设备配置", devices.Count), @operator: ResolveOperator());
        }
        catch (Exception ex)
        {
            AuditLog.Record("Device.SaveBatch", "Device", null, succeeded: false,
                detail: ex.Message, @operator: ResolveOperator());
            throw;
        }
    }

    public Task<bool> HasDeviceBackupAsync()
        => _configSyncHandler.HasDeviceBackupAsync();

    public async Task<IReadOnlyList<DeviceConfigDto>?> RollbackDevicesAsync()
    {
        try
        {
            var restored = await _configSyncHandler.RollbackDevicesAsync();
            AuditLog.Record("Device.Rollback", "Device", null,
                detail: restored is null ? ServerText.Get("Sv_Audit_NoDeviceBackup", "没有可用设备备份") : ServerText.Format("Sv_Audit_RestoreDevices", "恢复 {0} 台设备配置", restored.Count),
                @operator: ResolveOperator());
            return restored;
        }
        catch (Exception ex)
        {
            AuditLog.Record("Device.Rollback", "Device", null, succeeded: false,
                detail: ex.Message, @operator: ResolveOperator());
            throw;
        }
    }

    public async Task<WorkOrderDto> UpsertWorkOrderAsync(WorkOrderDto workOrder)
    {
        try
        {
            var saved = await _configSyncHandler.UpsertWorkOrderAsync(workOrder);
            AuditLog.Record("WorkOrder.Upsert", "WorkOrder", saved.Id > 0 ? saved.Id.ToString() : null,
                after: new { saved.OrderNo, saved.DeviceId, saved.TargetQuantity, saved.Status },
                detail: workOrder.Id > 0 ? ServerText.Get("Sv_Audit_UpdateWorkOrder", "更新工单") : ServerText.Get("Sv_Audit_AddWorkOrder", "新增工单"), @operator: ResolveOperator());
            return saved;
        }
        catch (Exception ex)
        {
            AuditLog.Record("WorkOrder.Upsert", "WorkOrder",
                workOrder.Id > 0 ? workOrder.Id.ToString() : null,
                succeeded: false, detail: ex.Message, @operator: ResolveOperator());
            throw;
        }
    }

    public async Task DeleteWorkOrderAsync(int workOrderId)
    {
        try
        {
            await _configSyncHandler.DeleteWorkOrderAsync(workOrderId);
            AuditLog.Record("WorkOrder.Delete", "WorkOrder", workOrderId.ToString(),
                detail: ServerText.Get("Sv_Audit_DeleteWorkOrder", "删除工单"), @operator: ResolveOperator());
        }
        catch (Exception ex)
        {
            AuditLog.Record("WorkOrder.Delete", "WorkOrder", workOrderId.ToString(),
                succeeded: false, detail: ex.Message, @operator: ResolveOperator());
            throw;
        }
    }

    public async Task SaveCollectorSettingsAsync(CollectorSettingsDto settings)
    {
        try
        {
            await _configSyncHandler.SaveCollectorSettingsAsync(settings);
            AuditLog.Record("CollectorSettings.Update", "Settings", null,
                after: new { settings.PollingIntervalMs, settings.HistoryWriteIntervalScans, settings.PlcBrand },
                detail: ServerText.Get("Sv_Audit_SaveAcqSettings", "远程保存采集设置"), @operator: ResolveOperator());
        }
        catch (Exception ex)
        {
            AuditLog.Record("CollectorSettings.Update", "Settings", null,
                succeeded: false, detail: ex.Message, @operator: ResolveOperator());
            throw;
        }
    }

    public async Task SaveRecipesAsync(List<RecipeDto> recipes)
    {
        try
        {
            await _configSyncHandler.SaveRecipesAsync(recipes);
            AuditLog.Record("Recipe.SaveBatch", "Recipe", null,
                detail: ServerText.Format("Sv_Audit_SaveRecipes", "保存 {0} 条配方", recipes.Count), @operator: ResolveOperator());
        }
        catch (Exception ex)
        {
            AuditLog.Record("Recipe.SaveBatch", "Recipe", null,
                succeeded: false, detail: ex.Message, @operator: ResolveOperator());
            throw;
        }
    }

    public async Task<RecipeApplyResultDto> ApplyRecipeAsync(string deviceId, string recipeId)
    {
        try
        {
            Action<RecipeApplyProgressDto> progress = item =>
            {
                var send = Clients.Caller.OnRecipeApplyProgress(item);
                _ = send.ContinueWith(task =>
                {
                    if (task.IsFaulted)
                        _logger.LogWarning(task.Exception, "配方下发进度推送失败");
                }, TaskContinuationOptions.OnlyOnFaulted);
            };
            var result = await _configSyncHandler.ApplyRecipeAsync(deviceId, recipeId, progress);
            AuditLog.Record("Recipe.Apply", "Recipe", recipeId,
                detail: ServerText.Format("Sv_Audit_ApplyRecipe", "下发配方到设备 {0}", deviceId),
                after: new { result.Success, result.Message },
                @operator: ResolveOperator());
            return result;
        }
        catch (Exception ex)
        {
            AuditLog.Record("Recipe.Apply", "Recipe", recipeId,
                succeeded: false, detail: ex.Message, @operator: ResolveOperator());
            throw;
        }
    }

    /// <summary>
    /// 一键清零全部设备的 OEE：软件侧（产量/时间/报警累计 + 产量基线）与 PLC 触发位清零都在
    /// Collector 侧完成——只有持有 PLC 连接的进程才能正确清零，故必须经管理 Hub 远程下发。
    /// 危险写操作：二次确认由调用端负责，服务端只做执行与审计留痕。
    /// </summary>
    public Task<OeeResetAllResultDto> ResetAllOeeAsync()
    {
        var service = _dataAcquisitionService
            ?? throw new InvalidOperationException(ServerText.Get("Sv_Audit_PlcUnavailable", "PLC 采集服务不可用，无法执行全部设备 OEE 清零"));

        try
        {
            var (triggered, total) = service.ResetAllDevicesProduction();
            AuditLog.Record("Device.ResetAllOee", "Device", null,
                detail: ServerText.Format("Sv_Audit_ResetAllOee", "远程一键清零全部设备 OEE（{0}/{1} 台 PLC 触发成功）", triggered, total),
                after: new { triggered, total },
                @operator: ResolveOperator());
            return Task.FromResult(new OeeResetAllResultDto(triggered, total));
        }
        catch (Exception ex)
        {
            AuditLog.Record("Device.ResetAllOee", "Device", null, succeeded: false,
                detail: ex.Message, @operator: ResolveOperator());
            throw;
        }
    }

    public async Task<QualityInspectionDto> UpsertQualityInspectionAsync(QualityInspectionDto inspection)
    {
        var repository = RequireQualityRepository();
        try
        {
            var saved = repository.UpsertInspection(inspection);
            AuditLog.Record("Quality.Inspection.Upsert", "QualityInspection", saved.Id.ToString(),
                detail: inspection.Id > 0 ? ServerText.Get("Sv_Audit_UpdateInspection", "更新质量检验单") : ServerText.Get("Sv_Audit_AddInspection", "新增质量检验单"),
                after: new { saved.InspectionNo, saved.Result, saved.DeviceId, ItemCount = saved.Items.Count },
                @operator: ResolveOperator());
            return await Task.FromResult(saved);
        }
        catch (Exception ex)
        {
            AuditLog.Record("Quality.Inspection.Upsert", "QualityInspection",
                inspection.Id > 0 ? inspection.Id.ToString() : null,
                succeeded: false, detail: ex.Message, @operator: ResolveOperator());
            throw;
        }
    }

    public async Task<QualityInspectionDto?> CloseQualityInspectionAsync(int id)
    {
        var repository = RequireQualityRepository();
        try
        {
            var closed = repository.CloseInspection(id);
            AuditLog.Record("Quality.Inspection.Close", "QualityInspection", id.ToString(),
                detail: closed is null ? ServerText.Get("Sv_Audit_CloseInspectionMissing", "关闭质量检验单（不存在）") : ServerText.Get("Sv_Audit_CloseInspection", "关闭质量检验单"),
                after: closed is null ? null : new { closed.Status, closed.Result },
                @operator: ResolveOperator());
            return await Task.FromResult(closed);
        }
        catch (Exception ex)
        {
            AuditLog.Record("Quality.Inspection.Close", "QualityInspection", id.ToString(),
                succeeded: false, detail: ex.Message, @operator: ResolveOperator());
            throw;
        }
    }

    public async Task<QualityInspectionDto?> VoidQualityInspectionAsync(int id)
    {
        var repository = RequireQualityRepository();
        try
        {
            var voided = repository.VoidInspection(id);
            AuditLog.Record("Quality.Inspection.Void", "QualityInspection", id.ToString(),
                detail: voided is null ? ServerText.Get("Sv_Audit_VoidInspectionMissing", "作废质量检验单（不存在）") : ServerText.Get("Sv_Audit_VoidInspection", "作废质量检验单"),
                after: voided is null ? null : new { voided.Status, voided.Result },
                @operator: ResolveOperator());
            return await Task.FromResult(voided);
        }
        catch (Exception ex)
        {
            AuditLog.Record("Quality.Inspection.Void", "QualityInspection", id.ToString(),
                succeeded: false, detail: ex.Message, @operator: ResolveOperator());
            throw;
        }
    }

    public async Task DeleteQualityInspectionAsync(int id)
    {
        var repository = RequireQualityRepository();
        try
        {
            repository.DeleteInspection(id);
            AuditLog.Record("Quality.Inspection.Delete", "QualityInspection", id.ToString(),
                detail: ServerText.Get("Sv_Audit_DeleteInspection", "删除质量检验单"), @operator: ResolveOperator());
            await Task.CompletedTask;
        }
        catch (Exception ex)
        {
            AuditLog.Record("Quality.Inspection.Delete", "QualityInspection", id.ToString(),
                succeeded: false, detail: ex.Message, @operator: ResolveOperator());
            throw;
        }
    }

    public async Task<NonconformanceDto> UpsertNonconformanceAsync(NonconformanceDto nonconformance)
    {
        var repository = RequireQualityRepository();
        try
        {
            var saved = repository.UpsertNonconformance(nonconformance);
            AuditLog.Record("Quality.Ncr.Upsert", "Nonconformance", saved.Id.ToString(),
                detail: nonconformance.Id > 0 ? ServerText.Get("Sv_Audit_UpdateNonconformance", "更新不良处置单") : ServerText.Get("Sv_Audit_AddNonconformance", "新增不良处置单"),
                after: new { saved.NcrNo, saved.DefectName, saved.Severity, saved.Disposition, saved.Status },
                @operator: ResolveOperator());
            return await Task.FromResult(saved);
        }
        catch (Exception ex)
        {
            AuditLog.Record("Quality.Ncr.Upsert", "Nonconformance",
                nonconformance.Id > 0 ? nonconformance.Id.ToString() : null,
                succeeded: false, detail: ex.Message, @operator: ResolveOperator());
            throw;
        }
    }

    public async Task<NonconformanceDto?> UpdateNonconformanceStatusAsync(
        int id,
        NonconformanceStatus status,
        NonconformanceDisposition? disposition,
        string? rootCause,
        string? action,
        string? owner)
    {
        var repository = RequireQualityRepository();
        try
        {
            var updated = repository.UpdateNonconformanceStatus(id, status, disposition, rootCause, action, owner);
            AuditLog.Record("Quality.Ncr.UpdateStatus", "Nonconformance", id.ToString(),
                detail: ServerText.Format("Sv_Audit_UpdateNonconformanceStatus", "更新不良处置单状态为 {0}", status),
                after: updated is null ? null : new { updated.Status, updated.Disposition },
                @operator: ResolveOperator());
            return await Task.FromResult(updated);
        }
        catch (Exception ex)
        {
            AuditLog.Record("Quality.Ncr.UpdateStatus", "Nonconformance", id.ToString(),
                succeeded: false, detail: ex.Message, @operator: ResolveOperator());
            throw;
        }
    }

    private IQualityRepository RequireQualityRepository()
        => _qualityRepository
           ?? throw new InvalidOperationException(ServerText.Get("Sv_Audit_QualityStoreUnavailable", "质量体系仓储不可用，无法执行质量写操作"));

    private string ResolveOperator()
    {
        try
        {
            var identityName = Context.User?.Identity?.Name;
            if (!string.IsNullOrWhiteSpace(identityName)) return identityName;
            var http = Context.GetHttpContext();
            var fromQuery = http?.Request.Query["operator"].ToString();
            return string.IsNullOrWhiteSpace(fromQuery) ? string.Empty : fromQuery;
        }
        catch
        {
            return string.Empty;
        }
    }
}

