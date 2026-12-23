using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>两条报警在历史事件中的共现与条件概率统计（P(AlarmB | AlarmA)）。</summary>
public sealed record AlarmPairCorrelation(
    string AlarmAId,
    string AlarmAName,
    string AlarmBId,
    string AlarmBName,
    int TotalA,
    int TotalB,
    int TogetherCount,
    double ConditionalProbability,
    double Lift)
{
    public bool IsSignificant(int minSamples, double minProbability)
        => TogetherCount >= minSamples && ConditionalProbability >= minProbability;
}

/// <summary>
/// 报警共现与条件概率分析：基于历史报警事件统计
/// 「含报警 A 的事件中出现报警 B」的条件概率与提升度，用于支撑候选根因。
/// </summary>
public sealed class AlarmCorrelationEngine
{
    private readonly DiagnosisOptions _options;

    public AlarmCorrelationEngine(DiagnosisOptions? options = null)
    {
        _options = options ?? new DiagnosisOptions();
    }

    public DiagnosisOptions Options => _options;

    public IReadOnlyList<AlarmPairCorrelation> Analyze(IReadOnlyList<AlarmIncident> incidents)
    {
        if (incidents == null || incidents.Count == 0)
            return [];

        var incidentCount = incidents.Count;
        var totals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var together = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var pairKeys = new Dictionary<string, (string A, string B)>(StringComparer.OrdinalIgnoreCase);

        foreach (var incident in incidents)
        {
            var keys = new List<string>();
            foreach (var alarm in incident.Alarms)
            {
                var key = KeyOf(alarm.AlarmId, alarm.AlarmName);
                if (key.Length == 0)
                    continue;
                if (!names.ContainsKey(key))
                {
                    names[key] = string.IsNullOrWhiteSpace(alarm.AlarmName) ? key : alarm.AlarmName.Trim();
                    ids[key] = alarm.AlarmId ?? "";
                }

                if (!keys.Contains(key, StringComparer.OrdinalIgnoreCase))
                    keys.Add(key);
            }

            foreach (var key in keys)
                totals[key] = totals.GetValueOrDefault(key) + 1;

            foreach (var a in keys)
            {
                foreach (var b in keys)
                {
                    if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var pairKey = a + "\u0001" + b;
                    together[pairKey] = together.GetValueOrDefault(pairKey) + 1;
                    pairKeys[pairKey] = (a, b);
                }
            }
        }

        var result = new List<AlarmPairCorrelation>();
        foreach (var (pairKey, count) in together)
        {
            var (a, b) = pairKeys[pairKey];
            var totalA = totals.GetValueOrDefault(a);
            var totalB = totals.GetValueOrDefault(b);
            if (totalA <= 0 || totalB <= 0)
                continue;
            var probability = (double)count / totalA;
            var baseRate = (double)totalB / incidentCount;
            var lift = baseRate > 0 ? probability / baseRate : 0;
            result.Add(new AlarmPairCorrelation(
                ids.GetValueOrDefault(a) ?? "",
                names.GetValueOrDefault(a) ?? a,
                ids.GetValueOrDefault(b) ?? "",
                names.GetValueOrDefault(b) ?? b,
                totalA,
                totalB,
                count,
                probability,
                lift));
        }

        return result
            .OrderByDescending(item => item.TogetherCount)
            .ThenByDescending(item => item.ConditionalProbability)
            .ToList();
    }

    /// <summary>在统计结果中查找 P(B | A)：A 是前提报警，B 是后续报警。</summary>
    public static AlarmPairCorrelation? Find(
        IReadOnlyList<AlarmPairCorrelation> correlations,
        string? alarmAId,
        string? alarmAName,
        string? alarmBId,
        string? alarmBName)
    {
        if (correlations == null || correlations.Count == 0)
            return null;
        foreach (var item in correlations)
        {
            if (!Matches(item.AlarmAId, item.AlarmAName, alarmAId, alarmAName))
                continue;
            if (!Matches(item.AlarmBId, item.AlarmBName, alarmBId, alarmBName))
                continue;
            return item;
        }

        return null;
    }

    private static bool Matches(string candidateId, string candidateName, string? wantedId, string? wantedName)
    {
        if (!string.IsNullOrWhiteSpace(wantedId) && string.Equals(candidateId, wantedId.Trim(), StringComparison.OrdinalIgnoreCase))
            return true;
        if (!string.IsNullOrWhiteSpace(wantedName) && string.Equals(candidateName, wantedName.Trim(), StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    internal static string KeyOf(string? alarmId, string? alarmName)
    {
        if (!string.IsNullOrWhiteSpace(alarmId))
            return alarmId.Trim();
        return (alarmName ?? "").Trim();
    }
}
