namespace MainAPP.Services;

/// <summary>首发报警识别结果。</summary>
public sealed record FirstOutResult(
    string AlarmId,
    string AlarmName,
    DateTime Time,
    double LastOffsetSeconds,
    IReadOnlyList<AlarmOccurrence> Subsequent)
{
    public int SubsequentCount => Subsequent.Count;
}

/// <summary>
/// 首发报警识别：在一次报警事件中按发生时间找出最早触发的报警，
/// 并给出后续报警相对它的时间偏移。
/// </summary>
public static class FirstOutAlarmAnalyzer
{
    public static FirstOutResult? Analyze(AlarmIncident? incident)
    {
        if (incident == null || incident.Alarms.Count == 0)
            return null;
        var ordered = incident.Alarms
            .OrderBy(alarm => alarm.Time)
            .ToList();
        var first = ordered[0];
        var subsequent = ordered.Skip(1).ToList();
        var lastOffset = subsequent.Count == 0
            ? 0
            : Math.Max(0, (subsequent[^1].Time - first.Time).TotalSeconds);
        return new FirstOutResult(first.AlarmId, first.AlarmName, first.Time, lastOffset, subsequent);
    }

    /// <summary>仅识别首发报警 Id；没有报警时返回 null。</summary>
    public static string? FindFirstOutAlarmId(AlarmIncident? incident)
        => Analyze(incident)?.AlarmId;
}
