using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using Kanban.Contracts.Metrics;
using LicenseManager.Models;
using LicenseManager.Services;
using MainAPP.Models;
using OfflineCause = Kanban.Contracts.Enums.OfflineCause;
using MainAPP.ViewModels;
using Microsoft.Extensions.Logging;

namespace MainAPP.Services;


public interface IAssistantFactSheet
{
    string ReadSection(
        string kind,
        DateTime now,
        string? selectedDeviceName,
        string? periodText,
        string? deviceName,
        AssistantEvidenceStore? evidence = null);
}

/// <summary>工具调用时按类别查询。</summary>
public sealed partial class AssistantFactSheet : IAssistantFactSheet
{
    /// <summary>审计和条码一次最多带回的行数。其余记录留在原页面里查。</summary>
    public const int MaxListedRows = 40;

    private readonly IProductionHistoryReader _production;
    private readonly IAlarmHistoryService _alarmHistory;
    private readonly IActiveAlarmStateService _activeAlarms;
    private readonly IStatusTransitionHistoryService _status;
    private readonly IDefectHistoryReader _defects;
    private readonly DeviceRepository _devices;
    private readonly WorkOrderRepository _orders;
    private readonly AppSettings _settings;
    private readonly ILogger<AssistantFactSheet> _logger;
    private readonly ISnEventStore? _serials;
    private readonly UserStore? _users;
    private readonly IAuditService? _audit;
    private readonly IRecipeStore? _recipes;
    private readonly LicenseGate? _license;

    public AssistantFactSheet(
        IProductionHistoryReader production,
        IAlarmHistoryService alarmHistory,
        IActiveAlarmStateService activeAlarms,
        IStatusTransitionHistoryService status,
        IDefectHistoryReader defects,
        DeviceRepository devices,
        WorkOrderRepository orders,
        AppSettings settings,
        ILogger<AssistantFactSheet> logger,
        ISnEventStore? serials = null,
        UserStore? users = null,
        IAuditService? audit = null,
        IRecipeStore? recipes = null,
        LicenseGate? license = null)
    {
        _production = production;
        _alarmHistory = alarmHistory;
        _activeAlarms = activeAlarms;
        _status = status;
        _defects = defects;
        _devices = devices;
        _orders = orders;
        _settings = settings;
        _logger = logger;
        _serials = serials;
        _users = users;
        _audit = audit;
        _recipes = recipes;
        _license = license;
    }

    public string ReadSection(
        string kind,
        DateTime now,
        string? selectedDeviceName,
        string? periodText,
        string? deviceName,
        AssistantEvidenceStore? evidence = null)
    {
        try
        {
            if (!TrySelectDevices(selectedDeviceName, deviceName, out var devices, out var problem))
                return problem;
            if (!TryRecordRange(now, string.IsNullOrWhiteSpace(periodText) ? null : periodText, out var from, out var to, out problem))
                return problem;
            var period = $"{from:yyyy-MM-dd HH:mm} 至 {to:yyyy-MM-dd HH:mm}";
            var ids = devices.Select(device => device.Id).ToList();
            if (evidence != null)
            {
                evidence.WindowFrom = from;
                evidence.WindowTo = to;
                evidence.SelectedDeviceName = selectedDeviceName;
                foreach (var device in devices)
                    evidence.RegisterDevice(device.Id, device.Name);
            }

            var lines = kind switch
            {
                "list_alarms" => AlarmSection(now, ids, from, to, period),
                "list_status" => StatusSection(devices, ids, from, to, period),
                "list_snapshots" => SnapshotSection(devices, ids, from, to, period, evidence),
                "list_defects" => DefectSection(devices, from, to, period, evidence),
                "list_work_orders" => OrderSection(now, devices, ids),
                "list_runtime" => RuntimeSection(now, devices, evidence),
                "query_oee" => OeeSection(now, devices, ids, from, to, period, evidence),
                "query_downtime" => DowntimeSection(now, devices, ids, from, to, period, evidence),
                "list_barcodes" => BarcodeSection(from, to, period),
                "list_accounts" => AccountSection(),
                "list_audit" => AuditSection(from, to, period),
                "list_addresses" => string.Join("\n", AddressLines(devices)),
                "list_config" => ConfigSection(),
                "list_device_config" => DeviceConfigSection(devices),
                "list_recipes" => RecipeSection(devices, WantsOneDevice(deviceName)),
                _ => "没有这个查询。",
            };
            return string.IsNullOrWhiteSpace(lines) ? "这次没有查到。" : lines;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (TimeoutException ex)
        {
            _logger.LogWarning(ex, "AI 问答工具 {Kind} 超时", kind);
            return $"{kind} 查询超时，请缩小时间范围后重试。";
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AI 问答工具 {Kind} 失败", kind);
            return $"{kind} 查询失败：{ex.Message}";
        }
    }
    private bool TrySelectDevices(string? selectedDeviceName, string? deviceName, out List<Device> devices, out string problem)
    {
        devices = _devices.GetDevicesSnapshot().ToList();
        problem = "";
        var name = deviceName?.Trim() ?? "";
        if (name is "这台" or "当前设备" or "选中设备" or "this device" or "selected device")
            name = selectedDeviceName?.Trim() ?? "";
        if (name.Length == 0 || name is "全厂" or "whole plant")
            return true;
        var matched = devices.Where(device => string.Equals(device.Name?.Trim(), name, StringComparison.Ordinal)).ToList();
        if (matched.Count == 0)
        {
            problem = $"没有名为 {name} 的设备。";
            return false;
        }

        devices = matched;
        return true;
    }
    private bool TryRecordRange(
        DateTime now,
        string? question,
        out DateTime from,
        out DateTime to,
        out string problem)
    {
        from = now.Date;
        to = now;
        problem = "";
        var text = question?.Trim() ?? "";
        if (text.Length == 0)
            return true;
        var windows = AssistantQuery.ReadWindows(text, now);
        if (windows.Count == 0)
        {
            problem = $"无法识别时间条件「{text}」，请改用今天、昨天或 yyyy-MM-dd 等明确时间；不会回退到今天的数据。";
            return false;
        }

        var resolved = AssistantQuery.ResolveWindows(
            new AssistantAsk(true, false, false, true, [], false, windows),
            now,
            _settings.GetShiftsSnapshot(),
            AssistantQuery.RetentionDays());
        var problems = resolved
            .Where(window => window.Problem != null)
            .Select(window => window.Problem!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (problems.Count > 0)
        {
            problem = string.Join("；", problems) + "不会回退到今天的数据。";
            return false;
        }

        from = resolved.Min(window => window.From);
        to = resolved.Max(window => window.To);
        return true;
    }
}
