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

/// <summary>按领域拆分：Alarm。</summary>
public sealed partial class AssistantFactSheet
{
    private string AlarmSection(
        DateTime now,
        IReadOnlyList<string> ids,
        DateTime from,
        DateTime to,
        string period)
    {
        var lines = new List<string>();
        List<ActiveAlarmStateRecord>? active = null;
        try
        {
            active = _activeAlarms.QueryActive();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AI 问答工具读取未恢复报警失败");
        }

        lines.AddRange(AlarmLines(now, null, active).Take(1));
        Dictionary<string, List<AlarmEventRecord>>? alarms = null;
        if (ids.Count > 0)
            alarms = _alarmHistory.QueryAlarmEventsBatchStrict(from, to, ids);
        else
            alarms = [];
        var events = (alarms ?? new Dictionary<string, List<AlarmEventRecord>>())
            .SelectMany(pair => pair.Value)
            .Where(alarm => alarm.EventType is AlarmEventType.Triggered or AlarmEventType.Recovered)
            .OrderByDescending(alarm => alarm.EventTime)
            .ToList();
        if (events.Count == 0)
            lines.Add($"{period}没有报警记录。");
        foreach (var alarm in events)
        {
            var kind = alarm.EventType == AlarmEventType.Triggered ? "触发" : "恢复";
            var address = string.IsNullOrWhiteSpace(alarm.PlcAddress) ? "" : $" 地址 {alarm.PlcAddress.Trim()}";
            lines.Add($"报警记录 {alarm.DeviceName} {alarm.AlarmName}{address} {alarm.EventTime:yyyy-MM-dd HH:mm} {kind}。");
        }

        return string.Join("\n", lines);
    }

    private static IEnumerable<string> AlarmLines(
        DateTime now,
        IReadOnlyDictionary<string, List<AlarmEventRecord>>? alarmEvents,
        IReadOnlyList<ActiveAlarmStateRecord>? activeAlarms)
    {
        if (activeAlarms == null)
            yield return "当前未恢复报警这次没有查到。";
        else
        {
            var active = activeAlarms
                .Where(alarm => alarm.IsActive && !string.IsNullOrWhiteSpace(alarm.AlarmName))
                .Select(alarm => $"{alarm.DeviceName} {alarm.AlarmName}".Trim())
                .ToList();
            yield return active.Count == 0
                ? "当前没有未恢复报警。"
                : $"当前未恢复报警 {activeAlarms.Count(alarm => alarm.IsActive)} 条：{string.Join("；", active)}。";
        }

        if (alarmEvents == null)
        {
            yield return "今天的报警次数这次没有查到。";
            yield break;
        }

        var triggered = alarmEvents
            .SelectMany(pair => pair.Value)
            .Where(alarm => alarm.EventType == AlarmEventType.Triggered && !string.IsNullOrWhiteSpace(alarm.AlarmName))
            .GroupBy(alarm => $"{alarm.DeviceName} {alarm.AlarmName}".Trim())
            .Select(group => (Name: group.Key, Count: group.Count()))
            .OrderByDescending(group => group.Count)
            .ThenBy(group => group.Name, StringComparer.Ordinal)
            .ToList();
        if (triggered.Count == 0)
        {
            yield return "今天还没有触发过报警。";
            yield break;
        }

        var shown = triggered.Select(group => $"{group.Name} {group.Count} 次");
        yield return $"今天触发过的报警：{string.Join("；", shown)}。这是触发次数，不是当前还没恢复的条数。";
        var longest = LongestAlarm(now, alarmEvents);
        if (longest != null)
            yield return longest;
    }

    private static string? LongestAlarm(
        DateTime now,
        IReadOnlyDictionary<string, List<AlarmEventRecord>> alarmEvents)
    {
        var best = TimeSpan.Zero;
        string? label = null;
        foreach (var group in alarmEvents
            .SelectMany(pair => pair.Value)
            .Where(alarm => !string.IsNullOrWhiteSpace(alarm.AlarmName))
            .GroupBy(alarm => string.IsNullOrWhiteSpace(alarm.AlarmId)
                ? $"{alarm.DeviceId}|{alarm.AlarmName}"
                : $"{alarm.DeviceId}|{alarm.AlarmId}"))
        {
            DateTime? open = null;
            foreach (var alarm in group.OrderBy(item => item.EventTime).ThenBy(item => item.Id))
            {
                if (alarm.EventType == AlarmEventType.Triggered)
                    open ??= alarm.EventTime;
                else if (alarm.EventType == AlarmEventType.Recovered && open is DateTime started)
                {
                    Consider(alarm.EventTime - started, $"{alarm.DeviceName} {alarm.AlarmName}".Trim());
                    open = null;
                }
            }

            if (open is DateTime still)
            {
                var sample = group.First();
                Consider(now - still, $"{sample.DeviceName} {sample.AlarmName}".Trim());
            }

            void Consider(TimeSpan span, string name)
            {
                if (span > best && !string.IsNullOrWhiteSpace(name))
                {
                    best = span;
                    label = name;
                }
            }
        }

        return label == null || best <= TimeSpan.Zero
            ? null
            : $"今天持续时间最长的报警：{label}，{DurationText(best)}。从触发算到恢复，还没恢复的算到现在。这是时长，不是次数。";
    }
}
