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

/// <summary>按领域拆分：Production。</summary>
public sealed partial class AssistantFactSheet
{
    private string StatusSection(IReadOnlyList<Device> devices, IReadOnlyList<string> ids, DateTime from, DateTime to, string period)
    {
        var transitions = ids.Count == 0
            ? new Dictionary<string, List<StatusTransitionRecord>>()
            : _status.QueryStatusTransitionsBatchStrict(from, to, ids);
        var lines = RecordLines(devices, null, null, transitions, period, includeSnapshots: false, includeStatus: true).ToList();
        return lines.Count == 0 ? $"{period}没有状态记录。" : string.Join("\n", lines);
    }

    private string SnapshotSection(
        IReadOnlyList<Device> devices,
        IReadOnlyList<string> ids,
        DateTime from,
        DateTime to,
        string period,
        AssistantEvidenceStore? evidence = null)
    {
        var production = ids.Count == 0
            ? new Dictionary<string, List<ProductionLog>>()
            : _production.QueryProductionLogsBatchStrict(from, to, ids);
        if (evidence != null && production != null)
        {
            var source = MainAPP.Resources.AssistantEvidenceText.SourceSnapshot;
            var collected = DateTime.Now;
            foreach (var (id, logs) in production)
            {
                var name = devices.FirstOrDefault(device => device.Id == id)?.Name ?? id;
                var resolved = evidence.ResolveDevice(name) ?? id;
                foreach (var log in logs)
                {
                    evidence.Add(new AssistantEvidence("", resolved, AssistantMetric.OkCount, log.OkProduction,
                        AssistantUnit.Piece, log.Timestamp, log.Timestamp, source, collected));
                    evidence.Add(new AssistantEvidence("", resolved, AssistantMetric.NgCount, log.NgProduction,
                        AssistantUnit.Piece, log.Timestamp, log.Timestamp, source, collected));
                }
            }
        }

        return string.Join("\n", RecordLines(devices, production, null, null, period, includeSnapshots: true, includeStatus: false));
    }

    private string OeeSection(
        DateTime now,
        IReadOnlyList<Device> devices,
        IReadOnlyList<string> ids,
        DateTime from,
        DateTime to,
        string period,
        AssistantEvidenceStore? evidence = null)
    {
        var effectiveTo = to > now ? now : to;
        Dictionary<string, List<ProductionLog>>? production = null;
        Dictionary<string, List<StatusTransitionRecord>>? transitions = null;
        if (ids.Count > 0)
        {
            production = _production.QueryProductionLogsBatchStrict(from.AddDays(-1), to, ids);
            transitions = _status.QueryStatusTransitionsBatchStrict(from, to, ids);
        }

        var lines = new List<string> { $"{period} 的 OEE（窗口差分 + 状态时长，和 OEE 历史查询同一套口径）：" };
        var listed = 0;
        var deviceOeeInputs = new List<Kanban.Analysis.DeviceOeeInput>();
        foreach (var device in devices.OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(device.Name))
                continue;
            List<ProductionLog> fullWindow = [];
            if (production != null && production.TryGetValue(device.Id, out var deviceLogs))
                fullWindow = deviceLogs;
            var inRange = fullWindow.Where(log => log.Timestamp >= from && log.Timestamp <= to).ToList();
            var baseline = fullWindow.Where(log => log.Timestamp <= from).ToList();
            var (ok, ng) = HistoryQueryHelper.SumWindowProduction(inRange, baseline, from);

            List<StatusTransitionRecord> deviceTransitions = [];
            if (transitions != null && transitions.TryGetValue(device.Id, out var deviceStatuses))
                deviceTransitions = deviceStatuses;
            // 与 OEE 历史查询一致：窗口前最近一条状态作为起点，缺省按运行。
            var initialState = 1;
            var lastBefore = _status.GetLatestStatusBefore(device.Id, from);
            if (lastBefore != null)
                initialState = lastBefore.CurrentState;
            var durations = OeeCalculator.CalculateStateDurations(deviceTransitions, from, effectiveTo, initialState);

            var quality = OeeCalculator.CalculateQualityRate(ok, ng);
            var performance = OeeCalculator.CalculatePerformanceRate(ok, ng, device.TargetCycle, durations.RunTime);
            var availability = OeeCalculator.CalculateAvailabilityRate(durations.RunTime, durations.AlarmTime);
            var oee = OeeCalculator.CalculateOee(quality, performance, availability);
            var target = device.TargetCycle > 0 ? $"{device.TargetCycle} 件/小时" : "未设";
            lines.Add($"{device.Name.Trim()}：综合 OEE {Percent(oee)}（{OeeBand(oee)}），良品率 {Percent(quality)}（{QualityBand(quality)}），性能率 {Percent(performance)}，开动率 {Percent(availability)}，合格 {ok} 件，不良 {ng} 件，运行 {Hours(durations.RunTime)} 小时，报警 {Hours(durations.AlarmTime)} 小时，目标产能 {target}。");
            AddOeeEvidence(evidence, device.Name.Trim(), from, effectiveTo, ok, ng, quality, performance, availability, oee, durations.RunTime, durations.AlarmTime, device.TargetCycle);
            deviceOeeInputs.Add(new Kanban.Analysis.DeviceOeeInput(
                ok, ng, device.TargetCycle, durations.RunTime, durations.AlarmTime, durations.PausedTime));
            listed++;
        }

        if (listed == 0)
            return $"{period} 没有可算 OEE 的设备。";
        if (listed > 1)
        {
            var groupOee = OeeCalculator.CalculateGroupOee(deviceOeeInputs, _settings.LineTopology);
            var topologyLabel = _settings.LineTopology == Kanban.Analysis.ProductionLineTopology.Serial ? "串联工位" : "独立并行";
            lines.Add($"全厂汇总（{topologyLabel}）：综合 OEE {Percent(groupOee.Oee)}（{OeeBand(groupOee.Oee)}），良品率 {Percent(groupOee.QualityRate)}（{QualityBand(groupOee.QualityRate)}），性能率 {Percent(groupOee.PerformanceRate)}，开动率 {Percent(groupOee.AvailabilityRate)}，合格 {groupOee.Ok} 件，不良 {groupOee.Ng} 件，理想产量 {groupOee.IdealOutput:0.#} 件，运行 {Hours(groupOee.RunTimeSeconds)} 小时，报警 {Hours(groupOee.AlarmTimeSeconds)} 小时。");
            AddOeeEvidence(evidence, "全厂", from, effectiveTo, groupOee.Ok, groupOee.Ng,
                groupOee.QualityRate, groupOee.PerformanceRate, groupOee.AvailabilityRate,
                groupOee.Oee, groupOee.RunTimeSeconds, groupOee.AlarmTimeSeconds, 0);
        }
        lines.Add("综合 OEE = 良品率 × 性能率 × 开动率；开动率 = 运行 ÷（运行 + 报警），不含待机和离线；多设备汇总逐台独立计算理想产量后再按产线拓扑汇总。");
        return string.Join("\n", lines);
    }

    private string DowntimeSection(
        DateTime now,
        IReadOnlyList<Device> devices,
        IReadOnlyList<string> ids,
        DateTime from,
        DateTime to,
        string period,
        AssistantEvidenceStore? evidence = null)
    {
        var effectiveTo = to > now ? now : to;
        Dictionary<string, List<StatusTransitionRecord>>? transitions = null;
        Dictionary<string, List<AlarmEventRecord>>? alarms = null;
        if (ids.Count > 0)
        {
            transitions = _status.QueryStatusTransitionsBatchStrict(from, effectiveTo, ids);
            // 向前多看一天，识别窗口开始前已触发、在窗口内仍活动或刚恢复的报警。
            alarms = _alarmHistory.QueryAlarmEventsBatchStrict(
                from.AddDays(-1) < now.Date.AddDays(-AssistantQuery.RetentionDays())
                    ? now.Date.AddDays(-AssistantQuery.RetentionDays())
                    : from.AddDays(-1),
                effectiveTo,
                ids);
        }

        var lines = new List<string> { $"{period} 的停机（停机时长 = 报警时长 + 待机时长，不含离线；和概览页停机分析同一套状态段口径）：" };
        double totalRun = 0, totalAlarm = 0, totalPaused = 0, totalOffline = 0;
        var listed = 0;
        foreach (var device in devices.OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(device.Name))
                continue;
            List<StatusTransitionRecord> deviceTransitions = [];
            if (transitions != null && transitions.TryGetValue(device.Id, out var deviceStatuses))
                deviceTransitions = deviceStatuses;
            var initial = _status.GetLatestStatusBefore(device.Id, from)?.CurrentState ?? (int)DeviceStatus.Offline;
            var (run, alarm, paused, offline) = OeeCalculator.CalculateStateDurations(deviceTransitions, from, effectiveTo, initial);
            totalRun += run;
            totalAlarm += alarm;
            totalPaused += paused;
            totalOffline += offline;
            lines.Add($"{device.Name.Trim()}：停机 {Hours(alarm + paused)} 小时（报警 {Hours(alarm)} 小时，待机 {Hours(paused)} 小时），运行 {Hours(run)} 小时，离线 {Hours(offline)} 小时。");
            if (evidence != null)
            {
                var id = evidence.ResolveDevice(device.Name.Trim()) ?? device.Name.Trim();
                var source = MainAPP.Resources.AssistantEvidenceText.SourceDowntime;
                var collected = DateTime.Now;
                void Add(string metric, double seconds)
                    => evidence.Add(new AssistantEvidence("", id, metric, Round1(seconds / 3600), AssistantUnit.Hour, from, effectiveTo, source, collected));
                Add(AssistantMetric.Downtime, alarm + paused);
                Add(AssistantMetric.AlarmTime, alarm);
                Add(AssistantMetric.PausedTime, paused);
                Add(AssistantMetric.RunTime, run);
                Add(AssistantMetric.OfflineTime, offline);
            }

            listed++;
        }

        if (listed == 0)
            return $"{period} 没有可查停机的设备。";
        if (listed > 1)
            lines.Add($"合计：停机 {Hours(totalAlarm + totalPaused)} 小时（报警 {Hours(totalAlarm)} 小时，待机 {Hours(totalPaused)} 小时），运行 {Hours(totalRun)} 小时，离线 {Hours(totalOffline)} 小时。");
        var longest = LongestDowntimeAlarm(alarms, from, effectiveTo);
        lines.Add(longest is { Seconds: > 0 } top
            ? $"最长停机报警：{(top.Device.Length > 0 ? top.Device + " " : "")}{top.Alarm}，累计 {Hours(top.Seconds)} 小时（同一条报警触发到恢复配对求和，未恢复算到查询结束）。"
            : "这段时间没有可配对的停机报警记录。");
        return string.Join("\n", lines);
    }

    private static (string Device, string Alarm, double Seconds)? LongestDowntimeAlarm(
        IReadOnlyDictionary<string, List<AlarmEventRecord>>? alarms,
        DateTime windowFrom,
        DateTime windowTo)
    {
        if (alarms == null)
            return null;
        (string Device, string Alarm, double Seconds)? best = null;
        var groups = alarms.Values
            .SelectMany(list => list)
            .Where(alarm => alarm.EventType is AlarmEventType.Triggered or AlarmEventType.Recovered
                && !string.IsNullOrWhiteSpace(alarm.AlarmName))
            .GroupBy(alarm => $"{alarm.DeviceId}|{(string.IsNullOrWhiteSpace(alarm.AlarmId) ? alarm.AlarmName.Trim() : alarm.AlarmId.Trim())}");
        foreach (var group in groups)
        {
            var ordered = group.OrderBy(item => item.EventTime).ThenBy(item => item.Id).ToList();
            double total = 0;
            DateTime? open = null;
            var device = "";
            var alarmName = "";
            // 重放窗口开始前的事件，确认这条报警在窗口起点是否处于活动状态。
            foreach (var alarm in ordered.Where(item => item.EventTime < windowFrom))
            {
                if (alarm.EventType == AlarmEventType.Triggered)
                {
                    open = alarm.EventTime;
                    device = (alarm.DeviceName ?? "").Trim();
                    alarmName = alarm.AlarmName.Trim();
                }
                else if (alarm.EventType == AlarmEventType.Recovered)
                {
                    open = null;
                    device = "";
                    alarmName = "";
                }
            }

            if (open != null)
                open = windowFrom; // 跨窗口活动报警只计窗口内的部分

            foreach (var alarm in ordered.Where(item => item.EventTime >= windowFrom && item.EventTime <= windowTo))
            {
                if (alarm.EventType == AlarmEventType.Triggered)
                {
                    if (open == null)
                    {
                        open = alarm.EventTime;
                        device = (alarm.DeviceName ?? "").Trim();
                        alarmName = alarm.AlarmName.Trim();
                    }
                }
                else if (open is DateTime started)
                {
                    var end = alarm.EventTime <= windowTo ? alarm.EventTime : windowTo;
                    if (end > started)
                        total += (end - started).TotalSeconds;
                    open = null;
                }
            }

            if (open is DateTime still && windowTo > still)
                total += (windowTo - still).TotalSeconds;
            if (alarmName.Length > 0 && total > (best?.Seconds ?? 0))
                best = (device, alarmName, total);
        }

        return best;
    }

    private static IEnumerable<string> ShiftLines(
        DateTime now,
        IReadOnlyList<Device> devices,
        IReadOnlyDictionary<string, DeviceRuntime> runtimes,
        IReadOnlyList<ShiftConfig> shifts)
    {
        var (shift, start, end) = ShiftConfigResolver.ResolveCurrentShift(shifts, now);
        if (shift == null)
            yield return "当前没有排到班次。下面的班次件数仍是首页正在累加的数，换班归零。";
        else
        {
            yield return $"当前班次：{shift.Name}，{start:HH:mm} 至 {end:HH:mm}。下面的班次件数是首页正在累加的数，换班归零。";
            var progress = ShiftProgress(now, start, end);
            if (progress != null)
                yield return progress;
        }

        var rows = devices.Select(device =>
        {
            runtimes.TryGetValue(device.Id, out var runtime);
            return (device, runtime);
        }).ToList();
        var ok = rows.Sum(row => row.runtime?.TotalOkProduction ?? 0);
        var ng = rows.Sum(row => row.runtime?.TotalNgProduction ?? 0);
        var run = rows.Sum(row => row.runtime?.RunTime ?? 0);
        var alarm = rows.Sum(row => row.runtime?.AlarmTime ?? 0);
        var paused = rows.Sum(row => row.runtime?.PausedTime ?? 0);
        var availability = OeeCalculator.CalculateAvailabilityRate(run, alarm);
        yield return $"当前班次全厂：合格 {ok} 件，不良 {ng} 件，合计 {ok + ng} 件，良品率 {Percent(OeeCalculator.CalculateQualityRate(ok, ng))}。运行 {Hours(run)} 小时，报警 {Hours(alarm)} 小时，待机 {Hours(paused)} 小时，加总后的开动率 {Percent(availability)}。开动率不含待机和离线。";
        var weakest = WeakestLine(rows);
        if (weakest != null)
            yield return weakest;
        var gapLeader = LargestGapLine(rows);
        if (gapLeader != null)
            yield return gapLeader;
        yield return StatusCount(rows.Select(row => row.runtime?.StatusWord ?? (int)DeviceStatus.Offline));
        var offline = OfflineLine(rows);
        if (offline != null)
            yield return offline;
        yield return "下面每台的当前配方是设备现在的配置，不是历史当时的配方。性能率和开动率是首页已经算好的当前班次。还差的件数用同一套额定：目标产能乘以已运行小时。";
        yield return $"颜色档和看板相同：良品率达到 {KpiThresholds.QualityGood * 100:0}% 为绿、达到 {KpiThresholds.QualityWarning * 100:0}% 为黄、否则为红。综合 OEE 达到 {KpiThresholds.OeeGood * 100:0}% 为绿、达到 {KpiThresholds.OeeWarning * 100:0}% 为黄、否则为红。";
        yield return "全厂不汇总综合 OEE。综合 OEE 只按单台给出。";

        foreach (var row in rows.OrderByDescending(row => (row.runtime?.TotalOkProduction ?? 0) + (row.runtime?.TotalNgProduction ?? 0)).ThenBy(row => row.device.Name, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(row.device.Name))
                continue;
            var deviceOk = row.runtime?.TotalOkProduction ?? 0;
            var deviceNg = row.runtime?.TotalNgProduction ?? 0;
            if (deviceOk + deviceNg == 0 && (row.runtime?.StatusWord ?? (int)DeviceStatus.Offline) == (int)DeviceStatus.Offline)
                continue;

            var quality = OeeCalculator.CalculateQualityRate(deviceOk, deviceNg);
            var oee = row.runtime?.Oee ?? 0;
            var recipe = string.IsNullOrWhiteSpace(row.device.RecipeName) ? "未填" : row.device.RecipeName.Trim();
            var target = row.device.TargetCycle > 0 ? $"{row.device.TargetCycle} 件/小时" : "未设";
            var rates = row.runtime == null
                ? ""
                : $"，性能率 {Percent(row.runtime.PerformanceRate)}，开动率 {Percent(row.runtime.AvailabilityRate)}";
            var gap = RatedGap(row.device.TargetCycle, row.runtime?.RunTime ?? 0, deviceOk + deviceNg);
            var pace = PaceText(row.runtime, row.device.TargetCycle, deviceOk, deviceNg);
            var status = StatusText(row.runtime?.StatusWord ?? (int)DeviceStatus.Offline, row.runtime?.OfflineCause ?? OfflineCause.None);
            yield return $"{row.device.Name.Trim()}：{status}，当前配方 {recipe}，目标产能 {target}，当前班次合格 {deviceOk} 件，不良 {deviceNg} 件，良品率 {Percent(quality)}（{QualityBand(quality)}）{rates}{gap}{pace}，综合 OEE {Percent(oee)}（{OeeBand(oee)}）。";
        }
    }

    private static (int Ok, int Ng) WindowOutput(IReadOnlyList<ProductionLog> logs, DateTime from, DateTime to)
    {
        var ordered = logs.OrderBy(log => log.Timestamp).ToList();
        var inWindow = ordered.Where(log => log.Timestamp >= from && log.Timestamp <= to).ToList();
        if (inWindow.Count == 0)
            return (0, 0);
        var baseline = ordered.Where(log => log.Timestamp < from).ToList();
        var (ok, ng) = HistoryQueryHelper.SumWindowProduction(inWindow, baseline, from);
        if (inWindow.Count == 1
            && HistoryQueryHelper.FindBaselineBeforeWindow(baseline, inWindow[0].ShiftName) == null)
        {
            ok = Math.Max(0, inWindow[0].OkProduction);
            ng = Math.Max(0, inWindow[0].NgProduction);
        }

        return (ok, ng);
    }

    private static string StatusCount(IEnumerable<int> words)
    {
        var list = words.ToList();
        return $"设备状态：运行 {list.Count(word => word == (int)DeviceStatus.Running)} 台，报警 {list.Count(word => word == (int)DeviceStatus.Alarm)} 台，待机 {list.Count(word => word == (int)DeviceStatus.Paused)} 台，离线 {list.Count(word => word == (int)DeviceStatus.Offline)} 台。";
    }

    private static string? ShiftProgress(DateTime now, DateTime start, DateTime end)
    {
        var total = (end - start).TotalSeconds;
        if (total <= 0)
            return null;
        var elapsed = Math.Clamp((now - start).TotalSeconds, 0, total);
        var remain = end - now;
        if (remain < TimeSpan.Zero)
            remain = TimeSpan.Zero;
        return $"本班已过 {elapsed / total * 100:0.0}%，还剩 {RemainText(remain)}。这是时间进度，不是产量进度。";
    }

    private static string RemainText(TimeSpan remain)
        => remain.TotalHours >= 1
            ? $"{remain.TotalHours:0.0} 小时"
            : $"{Math.Max(0, (int)Math.Round(remain.TotalMinutes))} 分钟";

    private static string? WeakestLine(List<(Device device, DeviceRuntime? runtime)> rows)
    {
        var producing = rows
            .Where(row => !string.IsNullOrWhiteSpace(row.device.Name)
                && (row.runtime?.TotalOkProduction ?? 0) + (row.runtime?.TotalNgProduction ?? 0) > 0)
            .ToList();
        if (producing.Count == 0)
            return null;
        var worstQuality = producing
            .OrderBy(row => OeeCalculator.CalculateQualityRate(row.runtime?.TotalOkProduction ?? 0, row.runtime?.TotalNgProduction ?? 0))
            .ThenBy(row => row.device.Name, StringComparer.Ordinal)
            .First();
        var worstOee = producing
            .OrderBy(row => row.runtime?.Oee ?? 0)
            .ThenBy(row => row.device.Name, StringComparer.Ordinal)
            .First();
        var quality = OeeCalculator.CalculateQualityRate(worstQuality.runtime?.TotalOkProduction ?? 0, worstQuality.runtime?.TotalNgProduction ?? 0);
        return $"当前班次良品率最低的是 {worstQuality.device.Name.Trim()}，{Percent(quality)}。综合 OEE 最低的是 {worstOee.device.Name.Trim()}，{Percent(worstOee.runtime?.Oee ?? 0)}。{DragText(worstOee.runtime)}只在有班次产量的设备里比。";
    }

    private static string DragText(DeviceRuntime? runtime)
    {
        if (runtime == null)
            return "";
        var quality = OeeCalculator.CalculateQualityRate(runtime.TotalOkProduction, runtime.TotalNgProduction);
        var performance = runtime.PerformanceRate;
        var availability = runtime.AvailabilityRate;
        var lowest = Math.Min(quality, Math.Min(performance, availability));
        var names = new List<string>();
        if (Nearly(quality, lowest))
            names.Add($"良品率 {Percent(quality)}");
        if (Nearly(performance, lowest))
            names.Add($"性能率 {Percent(performance)}");
        if (Nearly(availability, lowest))
            names.Add($"开动率 {Percent(availability)}");
        return $"这台综合 OEE 里更低的是{string.Join("、", names)}。";
    }

    private static bool Nearly(double left, double right) => Math.Abs(left - right) <= 0.0000001;

    private static string? OfflineLine(List<(Device device, DeviceRuntime? runtime)> rows)
    {
        var offline = rows
            .Where(row => !string.IsNullOrWhiteSpace(row.device.Name)
                && (row.runtime?.StatusWord ?? (int)DeviceStatus.Offline) == (int)DeviceStatus.Offline)
            .Select(row => $"{row.device.Name.Trim()} {StatusText((int)DeviceStatus.Offline, row.runtime?.OfflineCause ?? OfflineCause.None)}")
            .ToList();
        if (offline.Count == 0)
            return "当前没有离线设备。";
        return $"当前离线：{string.Join("；", offline)}。这是现在的状态原因。";
    }

    private static string? LargestGapLine(List<(Device device, DeviceRuntime? runtime)> rows)
    {
        var worstName = "";
        var worstPieces = 0;
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.device.Name))
                continue;
            var actual = (row.runtime?.TotalOkProduction ?? 0) + (row.runtime?.TotalNgProduction ?? 0);
            if (!TryRatedShortfall(row.device.TargetCycle, row.runtime?.RunTime ?? 0, actual, out _, out var pieces) || pieces <= worstPieces)
                continue;
            worstPieces = pieces;
            worstName = row.device.Name.Trim();
        }

        return worstPieces <= 0
            ? null
            : $"当前班次离额定差得最多的是 {worstName}，还差 {worstPieces} 件。按已运行小时的额定，不是按整班时间。";
    }

    private static string PaceText(DeviceRuntime? runtime, int targetCycle, int ok, int ng)
    {
        if (runtime == null)
            return "";
        var speed = SnapshotMetrics.RealtimeSpeed(runtime.RunTime, ok, ng);
        if (speed <= 0)
            return "，运行不足 5 秒，没有当前节拍";
        if (targetCycle <= 0)
            return $"，当前节拍 {speed:0.0} 件/小时，目标产能未设";
        var achieved = SnapshotMetrics.AchievementRate(speed, targetCycle);
        return $"，当前节拍 {speed:0.0} 件/小时，速度达成率 {Percent(achieved)}";
    }

    private static string QualityBand(double rate)
        => rate >= KpiThresholds.QualityGood ? "绿" : rate >= KpiThresholds.QualityWarning ? "黄" : "红";

    private static string OeeBand(double rate)
        => rate >= KpiThresholds.OeeGood ? "绿" : rate >= KpiThresholds.OeeWarning ? "黄" : "红";

    private static string RatedGap(int targetCycle, double runSeconds, int actual)
    {
        if (targetCycle <= 0 || runSeconds <= 0)
            return "";
        if (!TryRatedShortfall(targetCycle, runSeconds, actual, out var ideal, out var pieces))
            return "，按已运行小时已达到额定";
        return $"，按已运行小时额定 {ideal:0} 件，还差 {pieces} 件";
    }

    private static bool TryRatedShortfall(int targetCycle, double runSeconds, int actual, out double ideal, out int piecesShort)
    {
        ideal = targetCycle * (runSeconds / 3600.0);
        var shortfall = ideal - actual;
        if (targetCycle <= 0 || runSeconds <= 0 || shortfall <= 0.05)
        {
            piecesShort = 0;
            return false;
        }

        piecesShort = (int)Math.Ceiling(shortfall - 1e-6);
        return piecesShort > 0;
    }

    private static IEnumerable<string> RecordLines(
        IReadOnlyList<Device> devices,
        IReadOnlyDictionary<string, List<ProductionLog>>? productionLogs,
        IReadOnlyDictionary<string, List<AlarmEventRecord>>? alarmEvents,
        IReadOnlyDictionary<string, List<StatusTransitionRecord>>? statusTransitions,
        string period = "今天",
        bool includeSnapshots = true,
        bool includeStatus = true)
    {
        if (includeSnapshots)
        {
        yield return $"下面是{period}的产量快照，是班次累计，不是窗口差分。";
        if (productionLogs == null)
        {
            yield return "产量快照这次没有查到。";
        }
        else
        {
            var names = devices.ToDictionary(device => device.Id, device => device.Name);
            var logs = productionLogs
                .SelectMany(pair => pair.Value)
                .OrderByDescending(log => log.Timestamp)
                .ToList();
            foreach (var log in logs)
            {
                names.TryGetValue(log.DeviceId, out var name);
                var shown = string.IsNullOrWhiteSpace(log.DeviceName) ? name : log.DeviceName;
                if (string.IsNullOrWhiteSpace(shown))
                    shown = log.DeviceId;
                yield return $"产量快照 {shown.Trim()} {log.Timestamp:yyyy-MM-dd HH:mm} {Blank(log.ShiftName)} 班次累计合格 {log.OkProduction} 件，不良 {log.NgProduction} 件。";
            }

            if (logs.Count == 0)
                yield return "这段时间没有产量快照。";
        }
        }

        if (alarmEvents != null)
        {
            var events = alarmEvents
                .SelectMany(pair => pair.Value)
                .Where(alarm => alarm.EventType is AlarmEventType.Triggered or AlarmEventType.Recovered)
                .OrderByDescending(alarm => alarm.EventTime)
                .ToList();
            foreach (var alarm in events)
            {
                var kind = alarm.EventType == AlarmEventType.Triggered ? "触发" : "恢复";
                var address = string.IsNullOrWhiteSpace(alarm.PlcAddress) ? "" : $" 地址 {alarm.PlcAddress.Trim()}";
                yield return $"报警记录 {alarm.DeviceName} {alarm.AlarmName}{address} {alarm.EventTime:yyyy-MM-dd HH:mm} {kind}。";
            }

        }

        if (includeStatus && statusTransitions != null)
        {
            var names = devices.ToDictionary(device => device.Id, device => device.Name);
            var rows = statusTransitions
                .SelectMany(pair => pair.Value)
                .OrderByDescending(row => row.EventTime)
                .ToList();
            foreach (var row in rows)
            {
                names.TryGetValue(row.DeviceId, out var fallback);
                var shown = string.IsNullOrWhiteSpace(row.DeviceName) ? fallback : row.DeviceName;
                if (string.IsNullOrWhiteSpace(shown))
                    shown = row.DeviceId;
                var from = StatusText(row.PreviousState);
                var to = StatusText(row.CurrentState, (OfflineCause)row.OfflineCause);
                yield return $"状态记录 {shown.Trim()} {row.EventTime:yyyy-MM-dd HH:mm} 从 {from} 到 {to}。";
            }
        }
    }

    private static void AddOeeEvidence(
        AssistantEvidenceStore? evidence,
        string deviceName,
        DateTime from,
        DateTime to,
        int ok,
        int ng,
        double quality,
        double performance,
        double availability,
        double oee,
        double runSeconds,
        double alarmSeconds,
        int targetCycle)
    {
        if (evidence == null)
            return;
        var id = evidence.ResolveDevice(deviceName) ?? deviceName;
        var source = MainAPP.Resources.AssistantEvidenceText.SourceOee;
        var collected = DateTime.Now;
        void Add(string metric, decimal value, string unit)
            => evidence.Add(new AssistantEvidence("", id, metric, value, unit, from, to, source, collected));
        Add(AssistantMetric.Oee, Round1(oee * 100), AssistantUnit.Percent);
        Add(AssistantMetric.QualityRate, Round1(quality * 100), AssistantUnit.Percent);
        Add(AssistantMetric.PerformanceRate, Round1(performance * 100), AssistantUnit.Percent);
        Add(AssistantMetric.AvailabilityRate, Round1(availability * 100), AssistantUnit.Percent);
        Add(AssistantMetric.OkCount, ok, AssistantUnit.Piece);
        Add(AssistantMetric.NgCount, ng, AssistantUnit.Piece);
        Add(AssistantMetric.Output, ok + ng, AssistantUnit.Piece);
        Add(AssistantMetric.RunTime, Round1(runSeconds / 3600), AssistantUnit.Hour);
        Add(AssistantMetric.AlarmTime, Round1(alarmSeconds / 3600), AssistantUnit.Hour);
        if (targetCycle > 0)
            Add(AssistantMetric.TargetCycle, targetCycle, AssistantUnit.PiecesPerHour);
    }
}
