namespace MainAPP.Services;

/// <summary>一条历史相似报警序列匹配结果。</summary>
public sealed record AlarmSequenceMatch(
    AlarmIncident Historical,
    double Similarity,
    IReadOnlyList<string> MatchedAlarmIds);

/// <summary>
/// 事件序列匹配：把报警事件看成按时间排列的报警序列，
/// 用最长公共子序列（LCS）衡量相似度，识别重复出现的报警顺序。
/// </summary>
public sealed class AlarmSequenceMatcher
{
    public double Similarity(AlarmIncident target, AlarmIncident candidate)
    {
        var a = Tokens(target);
        var b = Tokens(candidate);
        if (a.Count == 0 || b.Count == 0)
            return 0;
        var lcs = LongestCommonSubsequence(a, b);
        var longest = Math.Max(a.Count, b.Count);
        return longest == 0 ? 0 : (double)lcs.Count / longest;
    }

    public IReadOnlyList<string> CommonSequence(AlarmIncident target, AlarmIncident candidate)
        => LongestCommonSubsequence(Tokens(target), Tokens(candidate));

    public IReadOnlyList<AlarmSequenceMatch> FindSimilar(
        AlarmIncident target,
        IReadOnlyList<AlarmIncident> history,
        double minSimilarity)
    {
        if (target == null || history == null || history.Count == 0)
            return [];
        var result = new List<AlarmSequenceMatch>();
        foreach (var item in history)
        {
            if (string.Equals(item.Id, target.Id, StringComparison.OrdinalIgnoreCase))
                continue;
            var matched = CommonSequence(target, item);
            if (matched.Count == 0)
                continue;
            var a = Tokens(target).Count;
            var b = Tokens(item).Count;
            var similarity = a == 0 || b == 0 ? 0 : (double)matched.Count / Math.Max(a, b);
            if (similarity + 1e-9 < minSimilarity)
                continue;
            result.Add(new AlarmSequenceMatch(item, similarity, matched));
        }

        return result
            .OrderByDescending(match => match.Similarity)
            .ThenByDescending(match => match.Historical.StartTime)
            .ToList();
    }

    private static List<string> Tokens(AlarmIncident incident)
        => incident.Alarms
            .OrderBy(alarm => alarm.Time)
            .Select(alarm => AlarmCorrelationEngine.KeyOf(alarm.AlarmId, alarm.AlarmName))
            .Where(token => token.Length > 0)
            .ToList();

    private static List<string> LongestCommonSubsequence(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        var n = a.Count;
        var m = b.Count;
        var table = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
        {
            for (var j = m - 1; j >= 0; j--)
            {
                table[i, j] = string.Equals(a[i], b[j], StringComparison.OrdinalIgnoreCase)
                    ? table[i + 1, j + 1] + 1
                    : Math.Max(table[i + 1, j], table[i, j + 1]);
            }
        }

        var result = new List<string>();
        var x = 0;
        var y = 0;
        while (x < n && y < m)
        {
            if (string.Equals(a[x], b[y], StringComparison.OrdinalIgnoreCase))
            {
                result.Add(a[x]);
                x++;
                y++;
            }
            else if (table[x + 1, y] >= table[x, y + 1])
            {
                x++;
            }
            else
            {
                y++;
            }
        }

        return result;
    }
}
