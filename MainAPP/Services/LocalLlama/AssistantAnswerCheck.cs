using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using MainAPP.Resources;

namespace MainAPP.Services;

public sealed record AssistantFactCheckResult(bool IsValid, IReadOnlyList<string> Violations)
{
    public static AssistantFactCheckResult Pass { get; } = new(true, []);
}

/// <summary>
/// 无结构化证据时的回答核查：回答里的数字、指标、设备、时间和单位都必须能落到工具结果里。
/// 用户问题与页面上下文只用于识别问句对象，绝不作为数据证据。
/// </summary>
public static class AssistantAnswerCheck
{
    internal static readonly Regex NumberPattern = new(
        AssistantEvidenceVocabulary.NumberPattern,
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ContextDevicePattern = new(
        @"设备[：:]\s*([^\s　]+)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ExplicitDatePattern = new(
        @"\d{4}-\d{1,2}-\d{1,2}",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>仅做数字集合匹配（兼容旧调用）；事实核查请使用 <see cref="CheckFacts"/>。</summary>
    public static bool HasNumberOutside(string answer, IEnumerable<string> allowedText)
    {
        var allowed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var text in allowedText)
            Collect(text, allowed);
        foreach (Match match in NumberPattern.Matches(answer ?? ""))
        {
            var key = Normalize(match.Groups["num"].Value);
            if (key != null && !allowed.Contains(key))
                return true;
        }

        return false;
    }

    /// <summary>
    /// 按数值、指标、设备、时间、单位五个维度核对回答；evidenceTexts 必须只来自工具/数据库结果。
    /// </summary>
    public static AssistantFactCheckResult CheckFacts(
        string? answer,
        IEnumerable<string>? evidenceTexts,
        string? question = null,
        string? contextLine = null)
    {
        var text = answer ?? "";
        var lines = (evidenceTexts ?? [])
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => line.Trim())
            .ToList();
        var evidence = string.Join("\n", lines);
        if (string.IsNullOrWhiteSpace(text))
            return AssistantFactCheckResult.Pass;
        if (lines.Count == 0)
        {
            // 没有数据库证据时，任何业务数字或指标断言都不可发布；纯文字回答放行。
            return ContainsBusinessClaim(text)
                ? new AssistantFactCheckResult(false, [AssistantEvidenceText.NoData])
                : AssistantFactCheckResult.Pass;
        }

        var violations = new List<string>();
        if (HasNumberOutside(text, lines))
            violations.Add(AssistantEvidenceText.Fabricated);
        CheckMetrics(text, evidence, violations);
        CheckDevices(text, evidence, question, contextLine, violations);
        CheckUnits(text, evidence, violations);
        CheckTimes(text, evidence, violations);
        var distinct = violations.Distinct(StringComparer.Ordinal).ToList();
        return distinct.Count == 0
            ? AssistantFactCheckResult.Pass
            : new AssistantFactCheckResult(false, distinct);
    }

    private static bool ContainsBusinessClaim(string text)
    {
        if (NumberPattern.IsMatch(text))
            return true;
        return FindMetricKeys(text).Count > 0;
    }

    private static void CheckMetrics(string answer, string evidence, List<string> violations)
    {
        var keys = FindMetricKeys(answer);
        foreach (var (alias, metric) in AssistantEvidenceVocabulary.MetricAliases)
        {
            if (!answer.Contains(alias, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!keys.Contains(metric))
                continue;
            var supported = AssistantEvidenceVocabulary.MetricAliases
                .Where(item => item.Metric == metric)
                .Any(item => evidence.Contains(item.Alias, StringComparison.OrdinalIgnoreCase));
            if (!supported)
                violations.Add(string.Format(CultureInfo.CurrentCulture,
                    Strings.AssistantQ_AnswerCheckMetricMissing, alias));
        }
    }

    private static HashSet<string> FindMetricKeys(string text)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var taken = new bool[text.Length];
        foreach (var (alias, metric) in AssistantEvidenceVocabulary.MetricAliases)
        {
            var index = 0;
            while ((index = text.IndexOf(alias, index, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                if (!taken.Skip(index).Take(alias.Length).Any(x => x))
                {
                    for (var i = index; i < index + alias.Length; i++)
                        taken[i] = true;
                    keys.Add(metric);
                }

                index += alias.Length;
            }
        }

        return keys;
    }

    /// <summary>用户输入与页面上下文里的设备名只能用来识别「回答谈到了哪台设备」，不能证明它的数据。</summary>
    private static void CheckDevices(
        string answer,
        string evidence,
        string? question,
        string? contextLine,
        List<string> violations)
    {
        var mentions = new HashSet<string>(StringComparer.Ordinal);
        if (contextLine != null)
        {
            foreach (Match match in ContextDevicePattern.Matches(contextLine))
                if (match.Groups[1].Value.Length >= 2)
                    mentions.Add(match.Groups[1].Value);
        }

        foreach (var name in mentions)
        {
            if (answer.Contains(name, StringComparison.Ordinal) && !evidence.Contains(name, StringComparison.Ordinal))
                violations.Add(string.Format(CultureInfo.CurrentCulture,
                    Strings.AssistantQ_AnswerCheckDeviceMissing, name));
        }

        _ = question;
    }

    private static void CheckUnits(string answer, string evidence, List<string> violations)
    {
        foreach (Match match in NumberPattern.Matches(answer))
        {
            var unitAlias = match.Groups["unit"].Value;
            if (string.IsNullOrEmpty(unitAlias))
                continue;
            var key = Normalize(match.Groups["num"].Value);
            if (key == null)
                continue;
            var evidenceUnits = CollectUnitsNear(evidence, key);
            if (evidenceUnits.Count > 0 && !evidenceUnits.Contains(unitAlias))
                violations.Add(AssistantEvidenceText.UnitMismatch);
        }
    }

    private static HashSet<string> CollectUnitsNear(string evidence, string normalizedNumber)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in NumberPattern.Matches(evidence))
        {
            if (Normalize(match.Groups["num"].Value) != normalizedNumber)
                continue;
            var unit = match.Groups["unit"].Value;
            if (!string.IsNullOrEmpty(unit))
                result.Add(unit);
        }

        return result;
    }

    private static void CheckTimes(string answer, string evidence, List<string> violations)
    {
        foreach (Match match in ExplicitDatePattern.Matches(answer))
        {
            if (!evidence.Contains(match.Value, StringComparison.Ordinal))
                violations.Add(AssistantEvidenceText.TimeRange);
        }

        var answerDay = FindDayWord(answer);
        var evidenceDay = FindDayWord(evidence);
        if (answerDay != null && evidenceDay != null && answerDay != evidenceDay)
            violations.Add(AssistantEvidenceText.TimeRange);
    }

    private static string? FindDayWord(string text)
        => AssistantEvidenceVocabulary.TimeAliases
            .OrderByDescending(item => item.Alias.Length)
            .Select(item => item.Alias)
            .FirstOrDefault(text.Contains);

    private static void Collect(string? text, HashSet<string> allowed)
    {
        if (string.IsNullOrEmpty(text))
            return;
        foreach (Match match in NumberPattern.Matches(text))
        {
            var key = Normalize(match.Groups["num"].Value);
            if (key != null)
                allowed.Add(key);
        }
    }

    private static string? Normalize(string raw)
        => decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
            ? value.ToString("0.########", CultureInfo.InvariantCulture)
            : null;
}
