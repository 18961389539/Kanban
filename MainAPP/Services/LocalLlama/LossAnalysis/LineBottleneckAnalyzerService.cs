using System.Globalization;
using System.Text;
using Kanban.Analysis;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using MainAPP.ViewModels;

namespace MainAPP.Services;

/// <summary>整线瓶颈分析请求。</summary>
public sealed record LineBottleneckRequest(
    DateTime From,
    DateTime To,
    ProductionLineTopology? TopologyOverride = null,
    IReadOnlyList<string>? StationOrder = null,
    IReadOnlyDictionary<string, int>? BufferCapacities = null);

/// <summary>单工位瓶颈与等待/阻塞指标。</summary>
public sealed record StationBottleneckMetrics(
    string DeviceId,
    string DeviceName,
    int StationIndex,
    int TargetCycle,
    int Ok,
    int Ng,
    double RunSeconds,
    double AlarmSeconds,
    double PausedSeconds,
    double OfflineSeconds,
    double ActualCycleRate,
    double CycleAchievementRate,
    int AlarmCount,
    string TopAlarmName,
    double WaitingUpstreamSeconds,
    string MainUpstreamWaitSource,
    double BlockingDownstreamSeconds,
    double DirectAlarmLossPieces,
    double PropagatedLossPieces,
    double TotalCausedLossPieces)
{
    public int ActualOutput => Ok + Ng;
}

/// <summary>整线瓶颈分析结果。</summary>
public sealed record LineBottleneckResult(
    DateTime From,
    DateTime To,
    ProductionLineTopology Topology,
    int LineOutput,
    double LineTargetOutput,
    double LineBottleneckTargetCycle,
    bool AllStationsMeetCycle,
    IReadOnlyList<StationBottleneckMetrics> Stations,
    StationBottleneckMetrics? TopLossStation,
    StationBottleneckMetrics? MostWaitingUpstreamStation,
    StationBottleneckMetrics? HighestRoiStation,
    bool BufferRecommended,
    string BufferRecommendation,
    IReadOnlyList<string> MissingDataNotices)
{
    public string FormatReport()
    {
        var sb = new StringBuilder();
        var topoLabel = Topology == ProductionLineTopology.Serial ? "串联产线" : "并行产线";
        sb.AppendLine($"整线瓶颈分析（{From:yyyy-MM-dd HH:mm} 至 {To:yyyy-MM-dd HH:mm}｜拓扑：{topoLabel}）");
        sb.AppendLine($"整线末站/汇总产量：{LineOutput} 件｜整线理论目标：{LineTargetOutput:0.#} 件｜瓶颈节拍：{(LineBottleneckTargetCycle > 0 ? $"{LineBottleneckTargetCycle:0.#} 件/小时" : "未配置")}");

        if (Stations.Count == 0)
        {
            sb.AppendLine("当前没有可分析的设备。");
            AppendMissingNotices(sb);
            return sb.ToString().TrimEnd();
        }

        sb.AppendLine();
        sb.AppendLine("1. 工位节拍与整线产量诊断：");
        if (AllStationsMeetCycle && LineTargetOutput > 0 && LineOutput < LineTargetOutput * 0.95)
        {
            var totalWaitHours = Stations.Sum(s => s.WaitingUpstreamSeconds) / 3600.0;
            var totalAlarmHours = Stations.Sum(s => s.AlarmSeconds) / 3600.0;
            sb.AppendLine($"- 各工位运行期节拍均已达标，但整线产量未达标（缺口 {Math.Max(0, LineTargetOutput - LineOutput):0.#} 件），主要源于工位间等待/阻塞（累计等待上游 {totalWaitHours:0.##} 小时）及非同步报警停机（累计报警 {totalAlarmHours:0.##} 小时）。");
        }
        else if (LineTargetOutput > 0)
        {
            sb.AppendLine($"- 整线达成率 {Math.Clamp(LineOutput / LineTargetOutput, 0, 1):P1}；末站实际产出 {LineOutput} 件。");
        }
        else
        {
            sb.AppendLine("- 未配置有效目标节拍，无法对比整线理论目标。");
        }

        sb.AppendLine();
        sb.AppendLine("2. 产量损失最大设备：");
        if (TopLossStation != null && TopLossStation.TotalCausedLossPieces > 0)
        {
            sb.AppendLine($"- {TopLossStation.DeviceName} 造成的整线损失最大：约 {TopLossStation.TotalCausedLossPieces:0.#} 件（直接报警损失 {TopLossStation.DirectAlarmLossPieces:0.#} 件 + 联动等待/阻塞损失 {TopLossStation.PropagatedLossPieces:0.#} 件，主要报警「{(string.IsNullOrEmpty(TopLossStation.TopAlarmName) ? "无" : TopLossStation.TopAlarmName)}」{TopLossStation.AlarmCount} 次）。");
        }
        else
        {
            sb.AppendLine("- 窗口内未检测到明显的报警停机损失。");
        }

        sb.AppendLine();
        sb.AppendLine("3. 等待上游设备分析：");
        if (MostWaitingUpstreamStation != null && MostWaitingUpstreamStation.WaitingUpstreamSeconds > 0)
        {
            sb.AppendLine($"- {MostWaitingUpstreamStation.DeviceName} 等待上游最频繁：累计 {MostWaitingUpstreamStation.WaitingUpstreamSeconds / 60.0:0.#} 分钟（主要受上游「{MostWaitingUpstreamStation.MainUpstreamWaitSource}」停机/异常影响）。");
        }
        else
        {
            sb.AppendLine("- 未检测到明显的工位等待上游重合时段。");
        }

        sb.AppendLine();
        sb.AppendLine("4. 缓存区优化评估：");
        sb.AppendLine($"- {BufferRecommendation}");

        sb.AppendLine();
        sb.AppendLine("5. 最高收益改善建议：");
        if (HighestRoiStation != null && HighestRoiStation.TotalCausedLossPieces > 0)
        {
            sb.AppendLine($"- 优先改善「{HighestRoiStation.DeviceName}」收益最高，可挽回整线损失上限约 {HighestRoiStation.TotalCausedLossPieces:0.#} 件。");
        }
        else
        {
            sb.AppendLine("- 当前各工位运行平稳，暂无高损失改善点。");
        }

        AppendMissingNotices(sb);
        return sb.ToString().TrimEnd();
    }

    private void AppendMissingNotices(StringBuilder sb)
    {
        if (MissingDataNotices.Count == 0)
            return;
        sb.AppendLine();
        sb.AppendLine("数据完整性提示（尚缺以下采集信息）：");
        foreach (var notice in MissingDataNotices)
            sb.AppendLine($"- {notice}");
    }
}

/// <summary>
/// 整线瓶颈分析服务（P2-23）：
/// 结合设备拓扑、运行/报警/等待状态区间、报警时序、过站记录、缓存区状态与末站产量，
/// 定位真正制约整线产出的瓶颈工位与等待传播链路，并明确提示缺失采集项。
/// </summary>
public sealed class LineBottleneckAnalyzerService
{
    private readonly AppSettings _settings;
    private readonly DeviceRepository _devices;
    private readonly IHistoryService _history;
    private readonly ISnEventStore? _serials;

    public LineBottleneckAnalyzerService(
        AppSettings settings,
        DeviceRepository devices,
        IHistoryService history,
        ISnEventStore? serials = null)
    {
        _settings = settings;
        _devices = devices;
        _history = history;
        _serials = serials;
    }

    public LineBottleneckResult Analyze(LineBottleneckRequest request)
    {
        var from = request.From;
        var to = request.To > DateTime.Now ? DateTime.Now : request.To;
        if (to <= from)
            to = from.AddMinutes(1);

        var topology = request.TopologyOverride ?? _settings.LineTopology;
        var orderedDevices = OrderDevices(_devices.GetDevicesSnapshot(), request.StationOrder);
        var missing = new List<string>();

        if (orderedDevices.Count == 0)
        {
            missing.Add("尚未配置任何设备，无法执行整线瓶颈分析。");
            return new LineBottleneckResult(
                from, to, topology, 0, 0, 0, false, [], null, null, null, false,
                "缺少设备配置，无法评估缓存区收益。", missing);
        }

        if (orderedDevices.Any(d => d.TargetCycle <= 0))
            missing.Add("部分设备缺少目标节拍（TargetCycle），理论产能与损失折算可能不完整。");

        var hasSnRecords = false;
        if (_serials == null)
        {
            missing.Add("缺少过站记录（SN 事件流），工位间在制品流动仅基于状态时序估算，建议接入过站采集。");
        }
        else
        {
            var snResp = _serials.QueryByTimeRange(null, from, to, 1, 1);
            hasSnRecords = snResp.Total > 0;
            if (!hasSnRecords)
                missing.Add("当前时间窗内无过站记录（SN 事件），工位间流转仅基于状态时序估算。");
        }

        if (request.BufferCapacities == null || request.BufferCapacities.Count == 0)
            missing.Add("缺少工位间缓存区容量与实时水位数据，缓存区收益评估基于等待/阻塞重合时长推算。");

        var windowHours = Math.Max(0, (to - from).TotalHours);
        var rawList = new List<StationRaw>(orderedDevices.Count);
        var hasAnyTransitions = false;

        for (var i = 0; i < orderedDevices.Count; i++)
        {
            var dev = orderedDevices[i];
            var logs = _history.QueryProductionLogs(from.AddDays(-1), to, dev.Id);
            var inWindow = logs.Where(l => l.Timestamp >= from && l.Timestamp <= to).ToList();
            var baseline = logs.Where(l => l.Timestamp < from).ToList();
            var (ok, ng) = HistoryQueryHelper.SumWindowProduction(inWindow, baseline, from);

            var transitions = _history.QueryStatusTransitions(dev.Id, from, to);
            if (transitions.Count > 0)
                hasAnyTransitions = true;
            var initialState = _history.GetLatestStatusBefore(dev.Id, from)?.CurrentState ?? (int)DeviceStatus.Offline;
            var durations = Kanban.Collector.Core.Services.OeeCalculator.CalculateStateDurations(transitions, from, to, initialState);

            var alarmIntervals = ExtractStateIntervals(transitions, from, to, initialState, (int)DeviceStatus.Alarm);
            var pausedIntervals = ExtractStateIntervals(transitions, from, to, initialState, (int)DeviceStatus.Paused);

            var alarms = _history.QueryAlarmEvents(from, to, dev.Id)
                .Where(a => a.EventType == AlarmEventType.Triggered)
                .ToList();
            var topAlarm = alarms
                .Where(a => !string.IsNullOrWhiteSpace(a.AlarmName))
                .GroupBy(a => a.AlarmName.Trim(), StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count())
                .Select(g => g.Key)
                .FirstOrDefault() ?? "";

            var output = ok + ng;
            var actualRate = durations.RunTime > 0 ? output / (durations.RunTime / 3600.0) : 0;
            var cycleAch = dev.TargetCycle > 0 ? actualRate / dev.TargetCycle : 0;

            rawList.Add(new StationRaw(
                dev, i, ok, ng,
                durations.RunTime, durations.AlarmTime, durations.PausedTime, durations.OfflineTime,
                actualRate, cycleAch, alarms.Count, topAlarm,
                alarmIntervals, pausedIntervals));
        }

        if (!hasAnyTransitions)
            missing.Add("窗口内缺少设备状态切换记录，无法精确拆分运行、报警与等待上游时长。");

        // 计算工位间等待上游与阻塞下游（串联拓扑下按相邻/上游状态重合计算）
        var waitUpstreamSec = new double[rawList.Count];
        var waitSourceName = new string[rawList.Count];
        var blockDownstreamSec = new double[rawList.Count];
        var propagatedLoss = new double[rawList.Count];

        var positiveCycles = rawList.Where(r => r.Device.TargetCycle > 0).Select(r => (double)r.Device.TargetCycle).ToList();
        var bottleneckCycle = topology == ProductionLineTopology.Serial
            ? (positiveCycles.Count > 0 ? positiveCycles.Min() : 0)
            : (positiveCycles.Count > 0 ? positiveCycles.Sum() : 0);

        if (topology == ProductionLineTopology.Serial && rawList.Count > 1)
        {
            for (var i = 1; i < rawList.Count; i++)
            {
                var curr = rawList[i];
                double maxOverlap = 0;
                var maxSource = "";
                for (var u = 0; u < i; u++)
                {
                    var up = rawList[u];
                    var overlap = OverlapSeconds(curr.PausedIntervals, up.AlarmIntervals);
                    if (overlap > 0)
                    {
                        waitUpstreamSec[i] += overlap;
                        // 上游报警导致下游等待（饥饿损失）归因到该上游设备
                        var upRate = bottleneckCycle > 0 ? bottleneckCycle : up.Device.TargetCycle;
                        propagatedLoss[u] += upRate * (overlap / 3600.0);
                        if (overlap > maxOverlap)
                        {
                            maxOverlap = overlap;
                            maxSource = up.Device.Name;
                        }
                    }
                }
                waitSourceName[i] = maxSource;
            }

            for (var i = 0; i < rawList.Count - 1; i++)
            {
                var curr = rawList[i];
                var down = rawList[i + 1];
                var overlap = OverlapSeconds(curr.PausedIntervals, down.AlarmIntervals);
                blockDownstreamSec[i] = overlap;
            }
        }

        var stations = new List<StationBottleneckMetrics>(rawList.Count);
        for (var i = 0; i < rawList.Count; i++)
        {
            var r = rawList[i];
            var directLoss = r.Device.TargetCycle > 0 ? r.Device.TargetCycle * (r.AlarmSeconds / 3600.0) : 0;
            var totalLoss = directLoss + propagatedLoss[i];
            stations.Add(new StationBottleneckMetrics(
                r.Device.Id,
                r.Device.Name,
                r.Index,
                r.Device.TargetCycle,
                r.Ok,
                r.Ng,
                r.RunSeconds,
                r.AlarmSeconds,
                r.PausedSeconds,
                r.OfflineSeconds,
                r.ActualCycleRate,
                r.CycleAchievementRate,
                r.AlarmCount,
                r.TopAlarmName,
                waitUpstreamSec[i],
                waitSourceName[i] ?? "",
                blockDownstreamSec[i],
                directLoss,
                propagatedLoss[i],
                totalLoss));
        }

        var lineOutput = topology == ProductionLineTopology.Serial
            ? stations[^1].ActualOutput
            : stations.Sum(s => s.ActualOutput);
        var lineTargetOutput = bottleneckCycle * windowHours;

        var activeCycleStations = stations.Where(s => s.TargetCycle > 0 && s.RunSeconds > 0).ToList();
        var allMeetCycle = activeCycleStations.Count > 0 && activeCycleStations.All(s => s.CycleAchievementRate >= 0.95);

        var topLoss = stations.OrderByDescending(s => s.TotalCausedLossPieces).FirstOrDefault();
        var mostWaiting = stations.OrderByDescending(s => s.WaitingUpstreamSeconds).FirstOrDefault();
        var highestRoi = topLoss;

        var (bufferRecommended, bufferText) = EvaluateBufferRecommendation(
            topology, stations, mostWaiting, request.BufferCapacities, bottleneckCycle);

        return new LineBottleneckResult(
            from,
            to,
            topology,
            lineOutput,
            lineTargetOutput,
            bottleneckCycle,
            allMeetCycle,
            stations,
            topLoss,
            mostWaiting,
            highestRoi,
            bufferRecommended,
            bufferText,
            missing);
    }

    private static (bool Recommended, string Text) EvaluateBufferRecommendation(
        ProductionLineTopology topology,
        IReadOnlyList<StationBottleneckMetrics> stations,
        StationBottleneckMetrics? mostWaiting,
        IReadOnlyDictionary<string, int>? bufferCapacities,
        double bottleneckCycle)
    {
        if (topology != ProductionLineTopology.Serial || stations.Count < 2)
            return (false, "当前产线为独立并行拓扑，工位间无串联阻塞/饥饿依赖，增加缓存区对整线产量无直接提升。");

        if (mostWaiting == null || mostWaiting.WaitingUpstreamSeconds <= 60)
            return (false, "当前工位间等待上游时间较短，增加缓存区对整线产量提升有限；建议优先消除单机报警停机。");

        var hasZeroBuffer = bufferCapacities == null
            || bufferCapacities.Count == 0
            || bufferCapacities.Values.Any(v => v <= 0);
        var waitHours = mostWaiting.WaitingUpstreamSeconds / 3600.0;
        var estGain = bottleneckCycle > 0 ? bottleneckCycle * waitHours * 0.5 : 0;

        if (hasZeroBuffer)
        {
            return (true, $"建议在「{mostWaiting.MainUpstreamWaitSource} → {mostWaiting.DeviceName}」之间增加/扩大缓存区：当前等待上游累计 {mostWaiting.WaitingUpstreamSeconds / 60.0:0.#} 分钟，增设缓存区吸收短时停机波动预计可挽回约 {estGain:0.#} 件产量损失。");
        }

        return (true, $"当前已配置缓存区但「{mostWaiting.DeviceName}」仍等待上游 {mostWaiting.WaitingUpstreamSeconds / 60.0:0.#} 分钟，说明上游停机持续时间已超过现有缓存容忍窗口，需结合缩短上游修复时间或适度扩容缓存。");
    }

    private static List<Device> OrderDevices(IReadOnlyList<Device> devices, IReadOnlyList<string>? stationOrder)
    {
        if (stationOrder == null || stationOrder.Count == 0)
            return devices.ToList();
        var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < stationOrder.Count; i++)
            rank[stationOrder[i].Trim()] = i;
        return devices
            .OrderBy(d => rank.TryGetValue(d.Id, out var r1) ? r1 : rank.TryGetValue(d.Name.Trim(), out var r2) ? r2 : int.MaxValue)
            .ToList();
    }

    private static List<(DateTime Start, DateTime End)> ExtractStateIntervals(
        IReadOnlyList<StatusTransitionRecord> transitions,
        DateTime from,
        DateTime to,
        int initialState,
        int targetState)
    {
        var result = new List<(DateTime Start, DateTime End)>();
        var currentState = initialState;
        var segmentStart = from;

        foreach (var t in transitions.OrderBy(x => x.EventTime))
        {
            if (t.EventTime < from) continue;
            if (t.EventTime > to) break;
            if (currentState == targetState && t.EventTime > segmentStart)
                result.Add((segmentStart, t.EventTime));
            currentState = t.CurrentState;
            segmentStart = t.EventTime;
        }
        if (currentState == targetState && segmentStart < to)
            result.Add((segmentStart, to));
        return result;
    }

    private static double OverlapSeconds(
        IReadOnlyList<(DateTime Start, DateTime End)> a,
        IReadOnlyList<(DateTime Start, DateTime End)> b)
    {
        if (a.Count == 0 || b.Count == 0)
            return 0;
        double total = 0;
        int i = 0, j = 0;
        while (i < a.Count && j < b.Count)
        {
            var s = a[i].Start > b[j].Start ? a[i].Start : b[j].Start;
            var e = a[i].End < b[j].End ? a[i].End : b[j].End;
            if (e > s)
                total += (e - s).TotalSeconds;
            if (a[i].End < b[j].End)
                i++;
            else
                j++;
        }
        return total;
    }

    private sealed record StationRaw(
        Device Device,
        int Index,
        int Ok,
        int Ng,
        double RunSeconds,
        double AlarmSeconds,
        double PausedSeconds,
        double OfflineSeconds,
        double ActualCycleRate,
        double CycleAchievementRate,
        int AlarmCount,
        string TopAlarmName,
        List<(DateTime Start, DateTime End)> AlarmIntervals,
        List<(DateTime Start, DateTime End)> PausedIntervals);
}
