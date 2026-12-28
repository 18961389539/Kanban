using System.Globalization;
using System.Text.Json;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using Kanban.Contracts.Metrics;
using MainAPP.Resources;
using MainAPP.ViewModels;
using Serilog;

namespace MainAPP.Services;

/// <summary>一个已结束的班次实例（含绝对起止时刻与报告 Key）。</summary>
public sealed record AssistantShiftInstance(
    ShiftConfig Shift,
    DateTime Start,
    DateTime End,
    string Key);

/// <summary>窗口内单台设备统计（用于规则提炼问题与关注点）。</summary>
public sealed class AssistantDeviceWindowStats
{
    public string DeviceId { get; set; } = "";
    public string DeviceName { get; set; } = "";
    public int Ok { get; set; }
    public int Ng { get; set; }
    public double PassRate { get; set; }
    public int AlarmCount { get; set; }
    public Dictionary<string, int> AlarmCounts { get; set; } = new(StringComparer.Ordinal);
    public int TargetCycle { get; set; }
}

/// <summary>一次窗口统计的完整结果。</summary>
public sealed class AssistantWindowStats
{
    public AssistantReportMetrics Metrics { get; set; } = new();
    public bool HasData { get; set; }
    public List<AssistantDeviceWindowStats> Devices { get; set; } = [];
    public List<string> WorkOrderIssues { get; set; } = [];
}

/// <summary>
/// 班次交接报告核心服务（P0-06）：
/// 自动读取现有班次配置（含跨天班次）、按历史库计算指标、规则提炼问题与关注点，
/// 可选调用大模型润色；大模型不可用时始终产出基础统计报告。
/// </summary>
public sealed class AssistantShiftReportService
{
    private readonly AppSettings _settings;
    private readonly DeviceRepository _devices;
    private readonly IHistoryService _history;
    private readonly AssistantReportRepository _repository;
    private readonly WorkOrderRepository? _workOrders;
    private readonly ILocalLlamaChatClient? _chat;
    private readonly TimeSpan _llmTimeout;

    public AssistantShiftReportService(
        AppSettings settings,
        DeviceRepository devices,
        IHistoryService history,
        AssistantReportRepository repository,
        WorkOrderRepository? workOrders = null,
        ILocalLlamaChatClient? chat = null,
        TimeSpan? llmTimeout = null)
    {
        _settings = settings;
        _devices = devices;
        _history = history;
        _repository = repository;
        _workOrders = workOrders;
        _chat = chat;
        _llmTimeout = llmTimeout ?? TimeSpan.FromSeconds(12);
    }

    public AssistantReportRepository Repository => _repository;

    /// <summary>现有班次配置的安全快照（自动读取，跨线程安全）。</summary>
    public IReadOnlyList<ShiftConfig> Shifts => _settings.GetShiftsSnapshot();

    /// <summary>
    /// 枚举 [now - lookbackDays, now] 内已结束的班次实例；跨天班次通过 ShiftConfig.ResolveRange 正确处理。
    /// </summary>
    public IReadOnlyList<AssistantShiftInstance> GetCompletedShifts(DateTime now, int lookbackDays = 7)
    {
        var shifts = Shifts;
        if (shifts.Count == 0)
            return [];

        var fromDate = now.Date.AddDays(-Math.Max(1, lookbackDays));
        var toDate = now.Date;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<AssistantShiftInstance>();
        foreach (var shift in shifts)
        {
            var startTod = TimeSpan.FromTicks(shift.StartTime.Ticks % TimeSpan.TicksPerDay);
            for (var date = fromDate; date <= toDate; date = date.AddDays(1))
            {
                var (start, end) = shift.ResolveRange(date + startTod);
                if (end > now || end <= start)
                    continue;
                var key = AssistantReportRepository.ShiftKey(start, shift.Name);
                if (!seen.Add(key))
                    continue;
                result.Add(new AssistantShiftInstance(shift, start, end, key));
            }
        }
        return result.OrderBy(item => item.Start).ThenBy(item => item.End).ToList();
    }

    /// <summary>定位当前班次之前最近结束的一个班次实例（可能是不同班次名）。</summary>
    public AssistantShiftInstance? FindPreviousShift(
        AssistantShiftInstance current,
        IReadOnlyList<AssistantShiftInstance>? candidates = null,
        int lookbackDays = 10)
    {
        var list = candidates ?? GetCompletedShifts(current.Start.AddDays(lookbackDays), lookbackDays + 1);
        return list
            .Where(item => item.End <= current.Start && item.Key != current.Key)
            .OrderByDescending(item => item.End)
            .FirstOrDefault();
    }

    /// <summary>
    /// 为一个已结束班次生成正式报告。已存在时直接返回既有报告（每班仅一次）。
    /// </summary>
    public async Task<AssistantShiftReport?> GenerateAsync(
        AssistantShiftInstance instance,
        bool backfill = false,
        CancellationToken cancellationToken = default)
    {
        var existing = _repository.GetByKey(instance.Key);
        if (existing is { IsOfficial: true })
            return existing;

        var current = ComputeWindow(instance.Start, instance.End);
        if (!current.HasData)
            return null;

        var prevInstance = FindPreviousShift(instance);
        var previous = prevInstance is null ? null : _repository.GetByKey(prevInstance.Key);
        AssistantWindowStats? previousStats = previous is not null
            ? new AssistantWindowStats { Metrics = previous.Metrics, Devices = [] }
            : prevInstance is not null
                ? ComputeWindow(prevInstance.Start, prevInstance.End)
                : null;

        var issues = BuildIssues(current, previousStats);
        var focus = BuildFocus(current, previousStats);
        var report = new AssistantShiftReport
        {
            Key = instance.Key,
            Type = AssistantReportType.Shift,
            ShiftName = instance.Shift.Name,
            PeriodStart = instance.Start,
            PeriodEnd = instance.End,
            GeneratedAt = DateTime.Now,
            IsOfficial = true,
            IsBackfill = backfill,
            UsedLlm = false,
            Metrics = current.Metrics,
            PreviousMetrics = previousStats?.Metrics,
            Issues = issues,
            FocusPoints = focus,
        };
        report.Content = AssistantShiftReportVocabulary.FormatReport(report);

        var enriched = await EnrichWithLlmAsync(report, cancellationToken).ConfigureAwait(false);
        if (enriched)
            report.Content = AssistantShiftReportVocabulary.FormatReport(report);

        var saved = _repository.AddOfficial(report);
        Log.Information("交接班报告已生成：Shift={Shift} From={From:yyyy-MM-dd HH:mm} To={To:HH:mm} Backfill={Backfill} Llm={Llm}",
            saved.ShiftName, saved.PeriodStart, saved.PeriodEnd, saved.IsBackfill, saved.UsedLlm);
        return saved;
    }

    /// <summary>按完整时间窗计算指标（供班次/日报/周报复用）。</summary>
    public AssistantWindowStats ComputeWindow(DateTime from, DateTime to)
    {
        var stats = new AssistantWindowStats();
        if (to <= from)
            return stats;

        var devices = _devices.GetDevicesSnapshot();
        var deviceOeeInputs = new List<Kanban.Analysis.DeviceOeeInput>(devices.Count);
        var ok = 0;
        var ng = 0;
        var alarmCount = 0;

        if (devices.Count == 0)
        {
            var logs = _history.QueryProductionLogs(from.AddDays(-1), to);
            var inWindow = logs.Where(log => log.Timestamp >= from && log.Timestamp <= to).ToList();
            var baseline = logs.Where(log => log.Timestamp < from).ToList();
            (ok, ng) = HistoryQueryHelper.SumWindowProduction(inWindow, baseline, from);
            var alarms = _history.QueryAlarmEvents(from, to);
            alarmCount = alarms.Count(item => item.EventType == AlarmEventType.Triggered);
            stats.HasData = inWindow.Count > 0 || alarms.Count > 0;
        }
        else
        {
            foreach (var device in devices)
            {
                var deviceStats = new AssistantDeviceWindowStats
                {
                    DeviceId = device.Id,
                    DeviceName = device.Name,
                    TargetCycle = device.TargetCycle,
                };

                var logs = _history.QueryProductionLogs(from.AddDays(-1), to, device.Id);
                var inWindow = logs.Where(log => log.Timestamp >= from && log.Timestamp <= to).ToList();
                var baseline = logs.Where(log => log.Timestamp < from).ToList();
                var (deviceOk, deviceNg) = HistoryQueryHelper.SumWindowProduction(inWindow, baseline, from);
                deviceStats.Ok = deviceOk;
                deviceStats.Ng = deviceNg;
                deviceStats.PassRate = OeeCalculator.CalculateQualityRate(deviceOk, deviceNg);

                var transitions = _history.QueryStatusTransitions(device.Id, from, to);
                var initialState = _history.GetLatestStatusBefore(device.Id, from)?.CurrentState
                    ?? (int)DeviceStatus.Offline;
                var durations = OeeCalculator.CalculateStateDurations(transitions, from, to, initialState);
                deviceOeeInputs.Add(new Kanban.Analysis.DeviceOeeInput(
                    deviceOk,
                    deviceNg,
                    device.TargetCycle,
                    durations.RunTime,
                    durations.AlarmTime,
                    durations.PausedTime));

                var alarms = _history.QueryAlarmEvents(from, to, device.Id);
                var triggered = alarms.Where(item => item.EventType == AlarmEventType.Triggered).ToList();
                deviceStats.AlarmCount = triggered.Count;
                foreach (var group in triggered.GroupBy(item => item.AlarmName, StringComparer.Ordinal))
                {
                    if (!string.IsNullOrWhiteSpace(group.Key))
                        deviceStats.AlarmCounts[group.Key.Trim()] = group.Count();
                }
                alarmCount += triggered.Count;
                stats.Devices.Add(deviceStats);

                // 边界上的单条状态切换（上一班结束/本班开始）不足以说明本班有生产，
                // 只有窗口内部的生产、报警或状态变化才触发正式报告生成。
                if (inWindow.Count > 0
                    || alarms.Count > 0
                    || transitions.Any(item => item.EventTime > from && item.EventTime < to))
                    stats.HasData = true;
            }
        }

        var groupOee = devices.Count == 0
            ? new Kanban.Analysis.GroupOeeResult(
                ok, ng, ok + ng, 0, 0, 0, 0,
                OeeCalculator.CalculateQualityRate(ok, ng), 0, 0, 0)
            : OeeCalculator.CalculateGroupOee(deviceOeeInputs, _settings.LineTopology);
        stats.Metrics = new AssistantReportMetrics
        {
            Output = groupOee.Output,
            OkCount = groupOee.Ok,
            NgCount = groupOee.Ng,
            IdealOutput = groupOee.IdealOutput,
            PassRate = groupOee.QualityRate,
            Oee = groupOee.Oee,
            DowntimeMinutes = (groupOee.AlarmTimeSeconds + groupOee.PausedTimeSeconds) / 60.0,
            AlarmCount = alarmCount,
            RunMinutes = groupOee.RunTimeSeconds / 60.0,
            AlarmMinutes = groupOee.AlarmTimeSeconds / 60.0,
            PausedMinutes = groupOee.PausedTimeSeconds / 60.0,
        };
        stats.WorkOrderIssues = BuildWorkOrderIssues(
            from,
            to,
            groupOee.QualityRate,
            groupOee.RunTimeSeconds,
            groupOee.AlarmTimeSeconds + groupOee.PausedTimeSeconds);
        if (stats.WorkOrderIssues.Count > 0)
            stats.HasData = true;
        return stats;
    }

    /// <summary>规则提炼「本班主要问题」：报警高频、停机、良率/产量/OEE 下降、工单延期。</summary>
    public static List<string> BuildIssues(AssistantWindowStats current, AssistantWindowStats? previous)
    {
        var issues = new List<string>();
        var cur = current.Metrics;
        var prev = previous?.Metrics;

        foreach (var device in current.Devices
            .SelectMany(device => device.AlarmCounts.Select(pair => (Device: device, Alarm: pair.Key, Count: pair.Value)))
            .OrderByDescending(item => item.Count)
            .Take(3))
        {
            if (device.Count >= 3)
                issues.Add(string.Format(CultureInfo.InvariantCulture,
                    AssistantShiftReportVocabulary.IssueAlarmRepeated,
                    device.Device.DeviceName, device.Alarm, device.Count));
        }

        if (prev is not null)
        {
            var downtimeDelta = cur.DowntimeMinutes - prev.DowntimeMinutes;
            if (downtimeDelta >= 10)
                issues.Add(string.Format(CultureInfo.InvariantCulture,
                    AssistantShiftReportVocabulary.IssueDowntimeHigh,
                    Math.Round(cur.DowntimeMinutes), Math.Round(downtimeDelta)));

            var alarmDelta = cur.AlarmCount - prev.AlarmCount;
            if (alarmDelta >= 5)
                issues.Add(string.Format(CultureInfo.InvariantCulture,
                    AssistantShiftReportVocabulary.IssueAlarmCountHigh,
                    cur.AlarmCount, alarmDelta));

            var passDrop = (prev.PassRate - cur.PassRate) * 100;
            if (passDrop >= 0.3)
            {
                var worst = current.Devices
                    .Where(item => item.Ok + item.Ng >= 10)
                    .OrderBy(item => item.PassRate)
                    .FirstOrDefault();
                if (worst is not null)
                    issues.Add(string.Format(CultureInfo.InvariantCulture,
                        AssistantShiftReportVocabulary.IssueQualityDrop,
                        worst.DeviceName, worst.PassRate, passDrop, worst.Ng));
            }

            if (prev.Output > 0 && (prev.Output - cur.Output) / (double)prev.Output >= 0.05)
                issues.Add(string.Format(CultureInfo.InvariantCulture,
                    AssistantShiftReportVocabulary.IssueOutputDrop,
                    cur.Output, (prev.Output - cur.Output) / (double)prev.Output));

            var oeeDrop = (prev.Oee - cur.Oee) * 100;
            if (oeeDrop >= 3)
                issues.Add(string.Format(CultureInfo.InvariantCulture,
                    AssistantShiftReportVocabulary.IssueOeeDrop,
                    cur.Oee, oeeDrop));
        }

        issues.AddRange(current.WorkOrderIssues.Take(2));
        return issues.Take(5).ToList();
    }

    /// <summary>规则提炼「下一班重点关注」：未确认的报警、连续不良、工单交期、停机。</summary>
    public static List<string> BuildFocus(AssistantWindowStats current, AssistantWindowStats? previous)
    {
        var focus = new List<string>();
        foreach (var top in current.Devices
            .SelectMany(device => device.AlarmCounts.Select(pair => (Device: device, Alarm: pair.Key, Count: pair.Value)))
            .OrderByDescending(item => item.Count)
            .Take(2))
        {
            if (top.Count >= 3)
                focus.Add(string.Format(CultureInfo.InvariantCulture,
                    AssistantShiftReportVocabulary.FocusAlarmUnresolved,
                    top.Device.DeviceName, top.Alarm));
        }

        foreach (var device in current.Devices
            .Where(item => item.Ng >= 5 && item.PassRate < 0.98)
            .OrderByDescending(item => item.Ng)
            .Take(2))
        {
            focus.Add(string.Format(CultureInfo.InvariantCulture,
                AssistantShiftReportVocabulary.FocusConsecutiveNg, device.DeviceName));
        }

        if (previous is not null && current.Metrics.DowntimeMinutes - previous.Metrics.DowntimeMinutes >= 10)
            focus.Add(AssistantShiftReportVocabulary.FocusDowntime);

        foreach (var order in current.WorkOrderIssues.Take(2))
        {
            // 复用工单延期文案里的工单号，生成交接关注项
            var orderNo = ExtractOrderNo(order);
            if (!string.IsNullOrEmpty(orderNo))
                focus.Add(string.Format(CultureInfo.InvariantCulture,
                    AssistantShiftReportVocabulary.FocusWorkOrderRemaining, orderNo));
        }

        if (focus.Count == 0)
            focus.Add(AssistantShiftReportVocabulary.FocusGeneral);
        return focus.Take(4).ToList();
    }

    private static string ExtractOrderNo(string issue)
    {
        var start = issue.IndexOf("WO-", StringComparison.OrdinalIgnoreCase);
        if (start < 0)
            return "";
        var end = start + 3;
        while (end < issue.Length && (char.IsLetterOrDigit(issue[end]) || issue[end] == '-'))
            end++;
        return issue[start..end];
    }

    private List<string> BuildWorkOrderIssues(DateTime from, DateTime to, double qualityRate, double runSeconds, double downtimeSeconds)
    {
        if (_workOrders is null)
            return [];
        var result = new List<string>();
        var orders = _workOrders.GetSnapshot()
            .Where(order => order.Status == WorkOrderStatus.Running
                && order.PlannedEnd != default
                && order.TargetQuantity > 0
                && order.PlannedEnd <= to.AddDays(1)
                && (order.StartedAt is null || order.StartedAt <= to))
            .ToList();
        if (orders.Count == 0)
            return [];

        var windowHours = (to - from).TotalHours;
        if (windowHours <= 0)
            return [];
        var deviceMap = _devices.GetDevicesSnapshot().ToDictionary(item => item.Id, StringComparer.Ordinal);
        foreach (var order in orders)
        {
            var device = deviceMap.GetValueOrDefault(order.DeviceId);
            var logs = _history.QueryProductionLogs(from.AddDays(-1), to, order.DeviceId);
            var orderLogs = logs.Where(log => log.WorkOrderId == order.Id).ToList();
            var inWindow = orderLogs.Where(log => log.Timestamp >= from && log.Timestamp <= to).ToList();
            var baseline = orderLogs.Where(log => log.Timestamp < from).ToList();
            var (windowOk, windowNg) = HistoryQueryHelper.SumWindowProduction(inWindow, baseline, from);
            var completedOk = (order.CompletedOkCount ?? 0) + windowOk;
            var completedNg = (order.CompletedNgCount ?? 0) + windowNg;
            var speed = (windowOk + windowNg) / windowHours;
            var prediction = WorkOrderDelayPredictor.Predict(new WorkOrderDelayPredictionInput
            {
                TargetQuantity = order.TargetQuantity,
                CompletedOk = completedOk,
                CompletedNg = completedNg,
                RecentSpeedPerHour = speed,
                SinceStartSpeedPerHour = speed,
                TargetCycle = device?.TargetCycle ?? 0,
                DowntimeRatio = windowHours > 0 ? downtimeSeconds / (windowHours * 3600) : 0,
                QualityRate = qualityRate > 0 ? qualityRate : 1,
                Now = to,
                PlannedEnd = order.PlannedEnd,
            });
            if (prediction.DelayMinutes is int delay && delay > 0)
            {
                var remaining = Math.Max(0, order.TargetQuantity - completedOk);
                var template = to > order.PlannedEnd
                    ? AssistantShiftReportVocabulary.IssueWorkOrderOverdue
                    : AssistantShiftReportVocabulary.IssueWorkOrderDelay;
                result.Add(string.Format(CultureInfo.InvariantCulture,
                    template, order.OrderNo,
                    to > order.PlannedEnd ? (int)Math.Round((to - order.PlannedEnd).TotalMinutes) : delay,
                    remaining, order.PlannedEnd));
            }
        }
        return result;
    }

    /// <summary>
    /// 大模型可选增强：仅在端点可用时调用一次，解析失败/超时/断开均保留规则版基础统计报告。
    /// </summary>
    private async Task<bool> EnrichWithLlmAsync(AssistantShiftReport report, CancellationToken cancellationToken)
    {
        var aiModel = _settings.AiModel;
        if (_chat is null || aiModel is not { IsUsable: true })
            return false;
        try
        {
            LlmEndpoint endpoint = new(
                new Uri(aiModel.EndpointUrl.Trim()),
                string.IsNullOrWhiteSpace(aiModel.ApiKey) ? null : aiModel.ApiKey.Trim(),
                string.IsNullOrWhiteSpace(aiModel.ModelName) ? null : aiModel.ModelName.Trim(),
                aiModel.EffectiveContextTokens,
                AiModelConfig.SelectEffort(aiModel.ReasoningEffort, AssistantShiftReportPromptVocabulary.LlmPurposeHandover));
            var cur = report.Metrics;
            var prev = report.PreviousMetrics ?? cur;
            var user = string.Format(CultureInfo.InvariantCulture,
                AssistantShiftReportVocabulary.LlmUserTemplate,
                AssistantShiftReportVocabulary.Title(report),
                report.PeriodStart, report.PeriodEnd,
                cur.Output, prev.Output,
                cur.PassRate, prev.PassRate,
                cur.Oee, prev.Oee,
                cur.DowntimeMinutes, prev.DowntimeMinutes,
                cur.AlarmCount, prev.AlarmCount,
                string.Join(AssistantShiftReportVocabulary.LlmListSeparator, report.Issues),
                string.Join(AssistantShiftReportVocabulary.LlmListSeparator, report.FocusPoints));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_llmTimeout);
            var text = await _chat.CompleteAsync(
                endpoint,
                AssistantShiftReportVocabulary.LlmSystemPrompt,
                user,
                timeout.Token).ConfigureAwait(false);
            if (!TryParseNarrative(text, out var issues, out var focus))
                return false;
            report.Issues = issues;
            report.FocusPoints = focus;
            report.UsedLlm = true;
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "交接班报告 AI 增强失败，使用基础统计报告：Shift={Shift} From={From:yyyy-MM-dd HH:mm}",
                report.ShiftName, report.PeriodStart);
            return false;
        }
    }

    internal static bool TryParseNarrative(string? text, out List<string> issues, out List<string> focus)
    {
        issues = [];
        focus = [];
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start)
            return false;
        try
        {
            using var doc = JsonDocument.Parse(text[start..(end + 1)]);
            var root = doc.RootElement;
            if (root.TryGetProperty("issues", out var issueArray) && issueArray.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in issueArray.EnumerateArray())
                {
                    var value = item.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(value))
                        issues.Add(value.Length > 120 ? value[..120] : value);
                }
            }
            if (root.TryGetProperty("focus", out var focusArray) && focusArray.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in focusArray.EnumerateArray())
                {
                    var value = item.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(value))
                        focus.Add(value.Length > 120 ? value[..120] : value);
                }
            }
        }
        catch (JsonException)
        {
            return false;
        }
        return issues.Count > 0 && focus.Count > 0;
    }
}
