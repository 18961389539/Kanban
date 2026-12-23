using System.Globalization;
using System.Text.RegularExpressions;
using MainAPP.Resources;

namespace MainAPP.Services;

public enum AssistantViolationKind
{
    CrossDevice,
    TimeRange,
    UnitMismatch,
    Fabricated,
    UngroundedDerived,
    NoData,
}

public sealed record AssistantViolation(
    AssistantViolationKind Kind,
    string Claim,
    string Detail,
    string? EvidenceId = null);

public sealed record AssistantValidationResult(
    bool IsValid,
    IReadOnlyList<AssistantViolation> Violations,
    IReadOnlyList<AssistantEvidence> Matched)
{
    public static AssistantValidationResult Pass(IReadOnlyList<AssistantEvidence> matched)
        => new(true, [], matched);

    public static AssistantValidationResult Fail(IReadOnlyList<AssistantViolation> violations, IReadOnlyList<AssistantEvidence> matched)
        => new(false, violations, matched);
}

/// <summary>
/// 回答校验：把回答按分句拆成"设备 + 指标 + 数值 + 单位"断言，逐条反查证据库。
/// 与旧的数字集合匹配不同，这里要求数值能绑定到正确设备、正确指标、正确单位、正确时间窗，
/// 且派生指标必须已由 C# 计算写入证据库；无数据时禁止任何业务数值。
/// </summary>
public static class AssistantAnswerValidator
{
    private static readonly Regex NumberPattern = new(
        AssistantEvidenceVocabulary.NumberPattern,
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex DatePattern = new(
        AssistantEvidenceVocabulary.DatePattern,
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ClausePattern = new(
        AssistantEvidenceVocabulary.ClausePattern,
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static AssistantValidationResult Validate(
        string? answer,
        AssistantEvidenceStore store,
        DateTime now,
        DateTime? expectedFrom = null,
        DateTime? expectedTo = null,
        IReadOnlyList<string>? allowedLiterals = null)
    {
        var text = answer ?? "";
        var claims = ParseClaims(text, store, now);
        if (allowedLiterals is { Count: > 0 })
        {
            // 业务工具执行结果（如工单编号）由 C# 生成，回答引用这些字面量不算编造。
            claims = claims
                .Where(claim => !allowedLiterals.Any(literal =>
                    !string.IsNullOrEmpty(literal) && literal.Contains(claim.Raw, StringComparison.Ordinal)))
                .ToList();
        }

        var violations = new List<AssistantViolation>();
        var matched = new List<AssistantEvidence>();

        if (store.IsEmpty)
        {
            if (claims.Count == 0)
                return AssistantValidationResult.Pass(matched);
            violations.Add(new AssistantViolation(AssistantViolationKind.NoData, claims[0].Raw,
                AssistantEvidenceText.NoData));
            return AssistantValidationResult.Fail(violations, matched);
        }

        foreach (var claim in claims)
        {
            Verify(claim, store, violations, matched, expectedFrom, expectedTo);
        }

        return violations.Count == 0
            ? AssistantValidationResult.Pass(matched)
            : AssistantValidationResult.Fail(violations, matched);
    }

    private static void Verify(
        Claim claim,
        AssistantEvidenceStore store,
        List<AssistantViolation> violations,
        List<AssistantEvidence> matched,
        DateTime? expectedFrom,
        DateTime? expectedTo)
    {
        var derived = claim.Metric != null && AssistantEvidenceVocabulary.DerivedMetrics.Contains(claim.Metric);
        var candidates = claim.Metric != null
            ? store.FindByMetricAndValue(claim.Metric, claim.Value)
            : store.All.Where(item => Math.Abs(item.Value - claim.Value) <= item.Tolerance).ToList();

        if (candidates.Count == 0)
        {
            // 数值在证据里存在但只能以别的单位命中：说明把指标单位写错了。
            if (!derived && claim.Unit != null)
            {
                var wrongUnit = store.All.FirstOrDefault(item =>
                    Math.Abs(item.Value - claim.Value) <= item.Tolerance
                    && (claim.DeviceId == null || string.Equals(item.DeviceId, claim.DeviceId, StringComparison.Ordinal))
                    && !string.Equals(item.Unit, claim.Unit, StringComparison.Ordinal));
                if (wrongUnit != null)
                {
                    violations.Add(new AssistantViolation(AssistantViolationKind.UnitMismatch, claim.Raw,
                        AssistantEvidenceText.UnitMismatch, wrongUnit.EvidenceId));
                    return;
                }
            }

            violations.Add(derived
                ? new AssistantViolation(AssistantViolationKind.UngroundedDerived, claim.Raw,
                    AssistantEvidenceText.UngroundedDerived)
                : new AssistantViolation(AssistantViolationKind.Fabricated, claim.Raw,
                    AssistantEvidenceText.Fabricated));
            return;
        }

        // 单位错误：断言显式给出单位但与命中的证据单位都不一致
        if (claim.Unit != null && !candidates.Any(item => string.Equals(item.Unit, claim.Unit, StringComparison.Ordinal)))
        {
            violations.Add(new AssistantViolation(AssistantViolationKind.UnitMismatch, claim.Raw,
                AssistantEvidenceText.UnitMismatch, candidates[0].EvidenceId));
            return;
        }

        var unitFiltered = claim.Unit == null
            ? candidates
            : candidates.Where(item => string.Equals(item.Unit, claim.Unit, StringComparison.Ordinal)).ToList();

        // 设备交叉引用：断言归属某设备，但数值命中的证据全部属于别的设备
        if (claim.DeviceId != null)
        {
            var own = unitFiltered.Where(item => string.Equals(item.DeviceId, claim.DeviceId, StringComparison.Ordinal)).ToList();
            if (own.Count == 0)
            {
                var other = unitFiltered.FirstOrDefault();
                violations.Add(new AssistantViolation(AssistantViolationKind.CrossDevice, claim.Raw,
                    AssistantEvidenceText.CrossDevice, other?.EvidenceId));
                return;
            }

            unitFiltered = own;
        }

        // 时间范围：断言给出了相对日期或外部期望时间窗，与证据时间不重叠则报错
        var from = expectedFrom ?? store.WindowFrom;
        var to = expectedTo ?? store.WindowTo;
        if (claim.ExpectedDay is DateTime day && !unitFiltered.Any(item => item.From.Date == day.Date || item.To.Date == day.Date))
        {
            violations.Add(new AssistantViolation(AssistantViolationKind.TimeRange, claim.Raw,
                AssistantEvidenceText.TimeRange, unitFiltered[0].EvidenceId));
            return;
        }

        if (from is DateTime expectedStart && to is DateTime expectedEnd && expectedEnd >= expectedStart
            && !unitFiltered.Any(item => item.To >= expectedStart && item.From <= expectedEnd))
        {
            violations.Add(new AssistantViolation(AssistantViolationKind.TimeRange, claim.Raw,
                AssistantEvidenceText.TimeRange, unitFiltered[0].EvidenceId));
            return;
        }

        matched.AddRange(unitFiltered);
    }

    /// <summary>把回答拆成断言。日期、时间、Markdown 装饰不参与数字校验。</summary>
    private static List<Claim> ParseClaims(string text, AssistantEvidenceStore store, DateTime now)
    {
        var claims = new List<Claim>();
        string? currentDevice = null;
        foreach (var rawClause in ClausePattern.Split(text))
        {
            if (string.IsNullOrWhiteSpace(rawClause))
                continue;
            var clause = DatePattern.Replace(rawClause, " ");
            clause = Regex.Replace(clause, AssistantEvidenceVocabulary.MarkdownDecoration, " ");

            // 设备识别：已登记设备名优先（长名优先），"全厂/合计"视为不限定设备
            var mentioned = FindDevice(clause, store, now, out var isPlant);
            if (mentioned != null)
                currentDevice = mentioned;
            var deviceId = isPlant ? null : currentDevice;

            var metricHits = FindMetrics(clause);
            var expectedDay = FindExpectedDay(clause, now);

            foreach (Match match in NumberPattern.Matches(clause))
            {
                if (!decimal.TryParse(match.Groups["num"].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
                    continue;
                var unitText = match.Groups["unit"].Value;
                var unit = ResolveUnit(unitText);
                var metric = NearestMetric(metricHits, match.Index);
                // "下降了 12.3 个百分点"：数字前最近的指标可能是 OEE 等基础指标，
                // 但"个百分点"单位明确指向百分点变化，需消歧为派生指标，避免被当成基础指标值。
                if (unit == AssistantUnit.PercentagePoint
                    && (metric == null || !AssistantEvidenceVocabulary.DerivedMetrics.Contains(metric)))
                    metric = AssistantMetric.PercentagePointChange;
                claims.Add(new Claim(
                    Raw: match.Value.Trim(),
                    Value: value,
                    Unit: unit,
                    Metric: metric,
                    DeviceId: deviceId,
                    ExpectedDay: expectedDay));
            }
        }

        return claims;
    }

    private static string? FindDevice(string clause, AssistantEvidenceStore store, DateTime now, out bool isPlant)
    {
        isPlant = false;
        if (AssistantEvidenceVocabulary.PlantWords.Any(word => clause.Contains(word, StringComparison.Ordinal)))
        {
            isPlant = true;
            return null;
        }

        foreach (var name in store.DeviceNames)
        {
            if (clause.Contains(name, StringComparison.Ordinal))
                return store.ResolveDevice(name);
        }

        if (AssistantEvidenceVocabulary.CurrentDeviceWords.Any(word => clause.Contains(word, StringComparison.Ordinal)))
            return store.ResolveDevice(store.SelectedDeviceName);

        return null;
    }

    private static List<(int Index, string Metric)> FindMetrics(string clause)
    {
        var hits = new List<(int Index, string Metric)>();
        var taken = new bool[clause.Length];
        foreach (var (alias, metric) in AssistantEvidenceVocabulary.MetricAliases)
        {
            var index = 0;
            while ((index = clause.IndexOf(alias, index, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                if (!taken.Skip(index).Take(alias.Length).Any(x => x))
                {
                    for (var i = index; i < index + alias.Length; i++)
                        taken[i] = true;
                    hits.Add((index, metric));
                }

                index += alias.Length;
            }
        }

        return hits.OrderBy(hit => hit.Index).ToList();
    }

    private static string? NearestMetric(List<(int Index, string Metric)> hits, int numberIndex)
    {
        if (hits.Count == 0)
            return null;
        // 优先取紧邻数字之前最近的指标词；若数字前没有，取紧随其后的最近指标词
        var before = hits.Where(hit => hit.Index < numberIndex).OrderByDescending(hit => hit.Index).ToList();
        if (before.Count > 0 && numberIndex - before[0].Index <= 12)
            return before[0].Metric;
        var after = hits.Where(hit => hit.Index >= numberIndex).OrderBy(hit => hit.Index).ToList();
        if (after.Count > 0 && after[0].Index - numberIndex <= 8)
            return after[0].Metric;
        return before.Count > 0 ? before[0].Metric : null;
    }

    private static string? ResolveUnit(string text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        foreach (var (alias, unit) in AssistantEvidenceVocabulary.UnitAliases)
        {
            if (string.Equals(text, alias, StringComparison.Ordinal))
                return unit;
        }

        return null;
    }

    private static DateTime? FindExpectedDay(string clause, DateTime now)
    {
        foreach (var (alias, offset, wholeDay) in AssistantEvidenceVocabulary.TimeAliases)
        {
            if (wholeDay && clause.Contains(alias, StringComparison.Ordinal))
                return now.Date.AddDays(offset);
        }

        return null;
    }

    private sealed record Claim(
        string Raw,
        decimal Value,
        string? Unit,
        string? Metric,
        string? DeviceId,
        DateTime? ExpectedDay);
}
