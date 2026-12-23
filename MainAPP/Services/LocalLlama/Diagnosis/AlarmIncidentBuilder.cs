using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>
/// 报警事件构建器：用事件时间窗口聚类把同一故障产生的连续报警归为一组，
/// 同时收纳恢复事件与状态切换，生成带时间轴、首发报警和序列签名的报警事件。
/// </summary>
public sealed class AlarmIncidentBuilder
{
    private readonly IAlarmHistoryService _alarms;
    private readonly IStatusTransitionHistoryService _status;
    private readonly DiagnosisOptions _options;

    public AlarmIncidentBuilder(
        IAlarmHistoryService alarms,
        IStatusTransitionHistoryService status,
        DiagnosisOptions? options = null)
    {
        _alarms = alarms;
        _status = status;
        _options = options ?? new DiagnosisOptions();
    }

    public DiagnosisOptions Options => _options;

    /// <summary>构建指定设备在时间范围内的所有报警事件（按开始时间升序）。</summary>
    public IReadOnlyList<AlarmIncident> Build(string deviceId, string deviceName, DateTime from, DateTime to)
    {
        if (to < from)
            return [];

        var events = _alarms.QueryAlarmEvents(from, to, deviceId) ?? [];
        var triggered = events
            .Where(item => item.EventType == AlarmEventType.Triggered)
            .OrderBy(item => item.EventTime)
            .ToList();
        if (triggered.Count == 0)
            return [];

        var groups = GroupByWindow(triggered);
        var transitions = _status.QueryStatusTransitions(
            deviceId,
            from.Subtract(_options.StatusLead),
            to.Add(_options.RecoveryTail)) ?? [];

        var incidents = new List<AlarmIncident>(groups.Count);
        foreach (var group in groups)
            incidents.Add(BuildIncident(deviceId, deviceName, group, events, transitions));
        return incidents;
    }

    /// <summary>事件时间窗口聚类：与上一条触发报警间隔不超过 GroupingWindow 则归入同一事件。</summary>
    private List<List<AlarmEventRecord>> GroupByWindow(IReadOnlyList<AlarmEventRecord> triggered)
    {
        var groups = new List<List<AlarmEventRecord>>();
        var window = _options.GroupingWindow < TimeSpan.Zero ? TimeSpan.Zero : _options.GroupingWindow;
        foreach (var alarm in triggered)
        {
            if (groups.Count == 0 || alarm.EventTime - groups[^1][^1].EventTime > window)
                groups.Add([alarm]);
            else
                groups[^1].Add(alarm);
        }

        return groups;
    }

    private AlarmIncident BuildIncident(
        string deviceId,
        string deviceName,
        IReadOnlyList<AlarmEventRecord> group,
        IReadOnlyList<AlarmEventRecord> allEvents,
        IReadOnlyList<StatusTransitionRecord> transitions)
    {
        var firstOut = group[0];
        var start = firstOut.EventTime;
        var end = group[^1].EventTime;

        var alarmIds = group
            .Select(item => KeyOf(item))
            .ToList();
        var occurrences = group
            .Select((item, index) => new AlarmOccurrence(
                item.AlarmId,
                DisplayName(item),
                item.EventTime,
                index == 0,
                Math.Max(0, (item.EventTime - start).TotalSeconds)))
            .ToList();

        // 恢复事件：属于本事件报警，且发生在首次触发之后、事件结束后 RecoveryTail 之内。
        var recoveries = allEvents
            .Where(item => item.EventType == AlarmEventType.Recovered)
            .Where(item => alarmIds.Contains(KeyOf(item), StringComparer.OrdinalIgnoreCase))
            .Where(item => item.EventTime >= start && item.EventTime <= end.Add(_options.RecoveryTail))
            .ToList();

        var timeline = new List<DiagnosisTimelineItem>();
        foreach (var occurrence in occurrences)
        {
            timeline.Add(new DiagnosisTimelineItem(
                occurrence.Time,
                DiagnosisTimelineKind.Alarm,
                occurrence.AlarmName,
                "",
                occurrence.IsFirstOut,
                occurrence.OffsetSeconds));
        }

        foreach (var recovery in recoveries)
        {
            timeline.Add(new DiagnosisTimelineItem(
                recovery.EventTime,
                DiagnosisTimelineKind.Recovery,
                DisplayName(recovery),
                "",
                false,
                Math.Max(0, (recovery.EventTime - start).TotalSeconds)));
        }

        foreach (var transition in transitions)
        {
            if (transition.EventTime < start.Subtract(_options.StatusLead)
                || transition.EventTime > end.Add(_options.RecoveryTail))
                continue;
            var text = AssistantDiagnosisVocabulary.FormatStatusTransition(transition.PreviousState, transition.CurrentState);
            timeline.Add(new DiagnosisTimelineItem(
                transition.EventTime,
                DiagnosisTimelineKind.StatusChange,
                text,
                text,
                false,
                Math.Max(0, (transition.EventTime - start).TotalSeconds)));
        }

        var orderedTimeline = timeline
            .OrderBy(item => item.Time)
            .ThenBy(item => item.Kind switch
            {
                DiagnosisTimelineKind.Alarm => 0,
                DiagnosisTimelineKind.StatusChange => 1,
                _ => 2,
            })
            .Take(Math.Max(1, _options.MaxTimelineItems))
            .ToList();

        var lastAlarm = group[^1];
        var lastKey = KeyOf(lastAlarm);
        var isOngoing = !allEvents.Any(item =>
            item.EventType == AlarmEventType.Recovered
            && string.Equals(KeyOf(item), lastKey, StringComparison.OrdinalIgnoreCase)
            && item.EventTime >= lastAlarm.EventTime);

        var name = string.IsNullOrWhiteSpace(deviceName)
            ? group.FirstOrDefault(item => !string.IsNullOrWhiteSpace(item.DeviceName))?.DeviceName ?? deviceId
            : deviceName;

        return new AlarmIncident
        {
            Id = $"INC-{deviceId}-{start:yyyyMMddHHmmss}",
            DeviceId = deviceId,
            DeviceName = name,
            StartTime = start,
            EndTime = end,
            Alarms = occurrences,
            Timeline = orderedTimeline,
            FirstOutAlarmId = firstOut.AlarmId,
            FirstOutAlarmName = DisplayName(firstOut),
            FirstOutTime = start,
            Signature = BuildSignature(alarmIds),
            IsOngoing = isOngoing,
        };
    }

    private static string BuildSignature(IReadOnlyList<string> alarmIds)
    {
        var parts = new List<string>();
        foreach (var id in alarmIds)
        {
            if (parts.Count == 0 || !string.Equals(parts[^1], id, StringComparison.OrdinalIgnoreCase))
                parts.Add(id);
        }

        return string.Join(">", parts);
    }

    private static string KeyOf(AlarmEventRecord record)
        => string.IsNullOrWhiteSpace(record.AlarmId) ? record.AlarmName ?? "" : record.AlarmId.Trim();

    private static string DisplayName(AlarmEventRecord record)
        => string.IsNullOrWhiteSpace(record.AlarmName) ? KeyOf(record) : record.AlarmName.Trim();
}
