using System.Globalization;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;
using MainAPP.ViewModels;

namespace MainAPP.Services;

/// <summary>
/// P1-03 生产损失及经济价值分析：四类损失（产能/质量/速度/空闲）统一口径计算，
/// 并基于损失拆解自动生成改善机会排名与收益估算。
/// 所有派生量由 C# 按 OEE 单源公式与状态时长计算，模型只负责理解意图与解释结果；
/// 可恢复比例与单件贡献利润均为估算假设，报告中显式标注估算前提。
/// </summary>
public sealed class ProductionLossAnalyzer
{
    private readonly IProductionHistoryReader _production;
    private readonly IStatusTransitionHistoryService _status;
    private readonly IAlarmHistoryService _alarms;
    private readonly DeviceRepository _devices;
    private readonly AppSettings _settings;
    private readonly ProductionLossOptions _options;

    public ProductionLossAnalyzer(
        IProductionHistoryReader production,
        IStatusTransitionHistoryService status,
        IAlarmHistoryService alarms,
        DeviceRepository devices,
        AppSettings settings,
        ProductionLossOptions? options = null)
    {
        _production = production;
        _status = status;
        _alarms = alarms;
        _devices = devices;
        _settings = settings;
        _options = options ?? new ProductionLossOptions();
    }

    public ProductionLossOptions Options => _options;

    public string Analyze(ProductionLossKind kind, DateTime now, string? periodText, string? deviceName, string? selectedDeviceName)
    {
        if (!TryBuildWindow(now, periodText, deviceName, selectedDeviceName, out var window, out var problem))
            return problem;
        return kind switch
        {
            ProductionLossKind.Capacity => AssistantLossAnalysisVocabulary.FormatCapacity(window!),
            ProductionLossKind.Quality => AssistantLossAnalysisVocabulary.FormatQuality(window!),
            ProductionLossKind.Speed => AssistantLossAnalysisVocabulary.FormatSpeed(window!),
            ProductionLossKind.Idle => AssistantLossAnalysisVocabulary.FormatIdle(window!),
            _ => AssistantLossAnalysisVocabulary.NoDevices,
        };
    }

    public ImprovementRanking Rank(DateTime now, string? periodText, string? deviceName, string? selectedDeviceName,
        decimal? unitProfit = null, int? monthDays = null)
    {
        if (!TryBuildWindow(now, periodText, deviceName, selectedDeviceName, out var window, out _))
            window = new LossWindow(now.Date, now, 1, AssistantLossAnalysisVocabulary.NoDevices, []);
        return BuildRanking(window!, unitProfit, monthDays ?? _options.DefaultMonthDays);
    }

    public string FormatRank(ImprovementRanking ranking) => AssistantLossAnalysisVocabulary.FormatRank(ranking);

    public BenefitEstimate EstimateBenefit(DateTime now, string? periodText, string? deviceName, string? selectedDeviceName,
        decimal? unitProfit, int? monthDays = null)
    {
        var ranking = Rank(now, periodText, deviceName, selectedDeviceName, unitProfit, monthDays);
        var days = monthDays ?? _options.DefaultMonthDays;
        var hasProfit = unitProfit.HasValue && unitProfit.Value > 0;
        decimal? monthly = hasProfit
            ? ranking.TotalDailyRecoverableOutput * unitProfit!.Value * days
            : null;
        return new BenefitEstimate(ranking, hasProfit ? unitProfit : null, days, monthly, hasProfit);
    }

    public string FormatBenefit(BenefitEstimate estimate) => AssistantLossAnalysisVocabulary.FormatBenefit(estimate);

    // ── 时间窗与设备选择 ──

    private bool TryBuildWindow(
        DateTime now,
        string? periodText,
        string? deviceName,
        string? selectedDeviceName,
        out LossWindow? window,
        out string problem)
    {
        window = null;
        problem = "";
        var devices = SelectDevices(deviceName, selectedDeviceName);
        if (devices.Count == 0)
        {
            problem = AssistantLossAnalysisVocabulary.NoDevices;
            return false;
        }
        if (devices.All(device => device.TargetCycle <= 0))
        {
            problem = AssistantLossAnalysisVocabulary.NoTargetCapacity;
            return false;
        }

        var from = now.Date;
        var to = now;
        var period = (periodText ?? "").Trim();
        if (period.Length > 0)
        {
            var windows = AssistantQuery.ReadWindows(period, now);
            if (windows.Count == 0)
            {
                problem = AssistantLossAnalysisVocabulary.InvalidTime;
                return false;
            }
            var resolved = AssistantQuery.ResolveWindows(
                new AssistantAsk(true, false, false, true, [], false, windows),
                now,
                _settings.GetShiftsSnapshot(),
                AssistantQuery.RetentionDays());
            if (resolved.Any(item => item.Problem != null))
            {
                problem = AssistantLossAnalysisVocabulary.InvalidTime;
                return false;
            }
            from = resolved.Min(item => item.From);
            to = resolved.Max(item => item.To);
        }

        var effectiveTo = to > now ? now : to;
        if (effectiveTo < from)
        {
            problem = AssistantLossAnalysisVocabulary.InvalidTime;
            return false;
        }

        var entries = BuildEntries(devices, from, effectiveTo);
        var days = Math.Max(1.0, (effectiveTo - from).TotalDays);
        var periodLabel = AssistantLossAnalysisVocabulary.FormatWindow(from, effectiveTo);
        window = new LossWindow(from, effectiveTo, days, periodLabel, entries);
        return true;
    }

    private List<Device> SelectDevices(string? deviceName, string? selectedDeviceName)
    {
        var all = _devices.GetDevicesSnapshot().ToList();
        var name = (deviceName ?? "").Trim();
        if (AssistantEvidenceVocabulary.CurrentDeviceWords.Contains(name, StringComparer.OrdinalIgnoreCase)
            || name is "this device" or "selected device")
            name = (selectedDeviceName ?? "").Trim();
        if (name.Length == 0 || AssistantEvidenceVocabulary.PlantWords.Contains(name, StringComparer.OrdinalIgnoreCase)
            || name is "whole plant")
            return all;
        return all.Where(device => string.Equals(device.Name?.Trim(), name, StringComparison.Ordinal)).ToList();
    }

    private List<LossEntry> BuildEntries(IReadOnlyList<Device> devices, DateTime from, DateTime to)
    {
        var ids = devices.Select(device => device.Id).ToList();
        var production = ids.Count == 0
            ? new Dictionary<string, List<ProductionLog>>()
            : _production.QueryProductionLogsBatchStrict(from.AddDays(-1), to, ids);
        var transitions = ids.Count == 0
            ? new Dictionary<string, List<StatusTransitionRecord>>()
            : _status.QueryStatusTransitionsBatchStrict(from, to, ids);

        var entries = new List<LossEntry>(devices.Count);
        foreach (var device in devices.OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(device.Name) || device.TargetCycle <= 0)
                continue;
            var inRange = production.TryGetValue(device.Id, out var logs)
                ? logs.Where(log => log.Timestamp >= from && log.Timestamp <= to).ToList()
                : [];
            var baseline = production.TryGetValue(device.Id, out logs)
                ? logs.Where(log => log.Timestamp <= from).ToList()
                : [];
            var (ok, ng) = HistoryQueryHelper.SumWindowProduction(inRange, baseline, from);

            var deviceTransitions = transitions.TryGetValue(device.Id, out var list) ? list : [];
            var initialState = _status.GetLatestStatusBefore(device.Id, from)?.CurrentState ?? (int)DeviceStatus.Running;
            var (run, alarm, paused, offline) = OeeCalculator.CalculateStateDurations(deviceTransitions, from, to, initialState);

            var runHours = run / 3600.0;
            var alarmHours = alarm / 3600.0;
            var pausedHours = paused / 3600.0;
            var offlineHours = offline / 3600.0;
            var plannedHours = runHours + alarmHours + pausedHours;
            var target = device.TargetCycle;
            var theoretical = target * (decimal)plannedHours;
            var capacityLoss = Math.Max(0m, theoretical - ok);
            var alarmLoss = target * (decimal)alarmHours;
            var pausedLoss = target * (decimal)pausedHours;
            var idleLoss = alarmLoss + pausedLoss;
            var speedLoss = Math.Max(0m, target * (decimal)runHours - (ok + ng));

            entries.Add(new LossEntry(
                device.Id,
                device.Name.Trim(),
                target,
                runHours,
                alarmHours,
                pausedHours,
                offlineHours,
                plannedHours,
                R1(theoretical),
                ok,
                ng,
                R1(capacityLoss),
                R1(ng),
                R1(speedLoss),
                R1(idleLoss),
                R1(alarmLoss),
                R1(pausedLoss)));
        }
        return entries;
    }

    // ── 改善机会与收益估算 ──

    private ImprovementRanking BuildRanking(LossWindow window, decimal? unitProfit, int monthDays)
    {
        var opportunities = new List<ImprovementOpportunity>();
        var alarmByName = AllocateAlarmLoss(window);
        foreach (var (name, windowLoss) in alarmByName)
        {
            Add(opportunities, name, AssistantLossAnalysisVocabulary.ImprovementCategoryNamedAlarm,
                window.PerDay(windowLoss), _options.AlarmRecoveryRatio);
        }
        Add(opportunities, AssistantLossAnalysisVocabulary.OpportunityPaused,
            AssistantLossAnalysisVocabulary.ImprovementCategoryPaused,
            window.PerDay(window.PausedLoss), _options.PausedRecoveryRatio);
        Add(opportunities, AssistantLossAnalysisVocabulary.OpportunityQuality,
            AssistantLossAnalysisVocabulary.ImprovementCategoryQuality,
            window.PerDay(window.QualityLoss), _options.QualityRecoveryRatio);
        Add(opportunities, AssistantLossAnalysisVocabulary.OpportunitySpeed,
            AssistantLossAnalysisVocabulary.ImprovementCategorySpeed,
            window.PerDay(window.SpeedLoss), _options.SpeedRecoveryRatio);

        var ranked = opportunities
            .OrderByDescending(item => item.DailyRecoverableOutput)
            .ThenByDescending(item => item.DailyTheoreticalLoss)
            .ThenBy(item => item.Name, StringComparer.Ordinal)
            .Take(Math.Max(1, _options.MaxOpportunities))
            .ToList();
        var totalTheoretical = ranked.Sum(item => item.DailyTheoreticalLoss);
        var totalRecoverable = ranked.Sum(item => item.DailyRecoverableOutput);
        return new ImprovementRanking(window, ranked, R1(totalTheoretical), R1(totalRecoverable),
            unitProfit is > 0 ? unitProfit : null, monthDays);
    }

    private static void Add(
        List<ImprovementOpportunity> list,
        string name,
        string category,
        decimal dailyTheoretical,
        decimal recoveryRatio)
    {
        var loss = R1(dailyTheoretical);
        if (loss <= 0)
            return;
        var ratio = Math.Max(0m, Math.Min(1m, recoveryRatio));
        var recoverable = decimal.Round(loss * ratio, 0, MidpointRounding.AwayFromZero);
        list.Add(new ImprovementOpportunity(name, category, loss, ratio, recoverable));
    }

    /// <summary>
    /// 按报警名称分摊各设备的报警停机损失：同名报警触发次数占比 × 该设备报警损失。
    /// 有名报警合计不超过全设备报警停机损失，用于排列改善优先级，避免与空闲损失重复计数。
    /// </summary>
    private Dictionary<string, decimal> AllocateAlarmLoss(LossWindow window)
    {
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var ids = window.Entries.Select(entry => entry.DeviceId).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0)
            return result;
        Dictionary<string, List<AlarmEventRecord>> events;
        try
        {
            events = _alarms.QueryAlarmEventsBatchStrict(window.From, window.To, ids);
        }
        catch (Exception)
        {
            return result;
        }

        foreach (var entry in window.Entries)
        {
            if (entry.AlarmLoss <= 0 || !events.TryGetValue(entry.DeviceId, out var list))
                continue;
            var triggered = list.Where(item => item.EventType == AlarmEventType.Triggered
                && !string.IsNullOrWhiteSpace(item.AlarmName)).ToList();
            if (triggered.Count == 0)
                continue;
            var groups = triggered.GroupBy(item => item.AlarmName.Trim(), StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var group in groups)
            {
                var share = entry.AlarmLoss * group.Count() / triggered.Count;
                var key = group.Key;
                if (result.TryGetValue(key, out var existing))
                    result[key] = R1(existing + share);
                else
                    result[key] = R1(share);
            }
        }
        return result;
    }

    private static decimal R1(decimal value)
        => decimal.Round(value, 1, MidpointRounding.AwayFromZero);
}
