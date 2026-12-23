using System.Globalization;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>两个故障案例的相似度比较结果。</summary>
public sealed record FaultSimilarityResult(
    double Similarity,
    bool DeviceMatch,
    double AlarmSimilarity,
    bool FirstOutMatch,
    string Reason);

/// <summary>
/// 故障案例相似度：同设备（0.45）+ 首发报警相同（0.35）+ 报警序列 LCS 相似度（0.20）。
/// 阈值默认 0.6：同设备且首发报警相同（≥0.8）或同设备且报警序列高度相似才算相似故障。
/// </summary>
public sealed class FaultSimilarityCalculator
{
    public const double DeviceWeight = 0.45;
    public const double FirstOutWeight = 0.35;
    public const double SequenceWeight = 0.20;

    public FaultSimilarityResult Compare(FaultCaseRecord target, FaultCaseRecord candidate)
    {
        var deviceMatch = SameDevice(target, candidate);
        var firstOutMatch = SameFirstOut(target, candidate);
        var sequence = SequenceSimilarity(target.IncidentSignature, candidate.IncidentSignature);
        var score = 0.0;
        if (deviceMatch)
            score += DeviceWeight;
        if (firstOutMatch)
            score += FirstOutWeight;
        score += SequenceWeight * sequence;
        score = Math.Round(Math.Clamp(score, 0, 1), 4);

        string reason;
        if (deviceMatch && firstOutMatch)
        {
            reason = sequence >= 0.999
                ? AssistantFaultExperienceVocabulary.ReasonDeviceFirstOut + AssistantFaultExperienceVocabulary.ReasonSequenceExactSuffix
                : AssistantFaultExperienceVocabulary.ReasonDeviceFirstOut
                  + string.Format(CultureInfo.InvariantCulture, AssistantFaultExperienceVocabulary.ReasonSequenceSuffix, sequence);
        }
        else if (deviceMatch)
        {
            reason = string.Format(CultureInfo.InvariantCulture, AssistantFaultExperienceVocabulary.ReasonDeviceSequence, sequence);
        }
        else if (firstOutMatch)
        {
            reason = string.Format(CultureInfo.InvariantCulture, AssistantFaultExperienceVocabulary.ReasonFirstOut, sequence);
        }
        else
        {
            reason = string.Format(CultureInfo.InvariantCulture, AssistantFaultExperienceVocabulary.ReasonSequence, sequence);
        }

        return new FaultSimilarityResult(score, deviceMatch, sequence, firstOutMatch, reason);
    }

    public static bool SameDevice(FaultCaseRecord a, FaultCaseRecord b)
    {
        var idA = (a.DeviceId ?? "").Trim();
        var idB = (b.DeviceId ?? "").Trim();
        if (idA.Length > 0 && idB.Length > 0)
            return string.Equals(idA, idB, StringComparison.OrdinalIgnoreCase);
        var nameA = (a.DeviceName ?? "").Trim();
        var nameB = (b.DeviceName ?? "").Trim();
        return nameA.Length > 0 && string.Equals(nameA, nameB, StringComparison.OrdinalIgnoreCase);
    }

    public static bool SameFirstOut(FaultCaseRecord a, FaultCaseRecord b)
    {
        var idA = (a.FirstOutAlarmId ?? "").Trim();
        var idB = (b.FirstOutAlarmId ?? "").Trim();
        if (idA.Length > 0 && idB.Length > 0)
            return string.Equals(idA, idB, StringComparison.OrdinalIgnoreCase);
        var nameA = (a.FirstOutAlarmName ?? "").Trim();
        var nameB = (b.FirstOutAlarmName ?? "").Trim();
        return nameA.Length > 0 && string.Equals(nameA, nameB, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>报警序列（签名按 &gt; 分隔）的最长公共子序列相似度：LCS / 较长序列长度。</summary>
    public static double SequenceSimilarity(string? signatureA, string? signatureB)
    {
        var a = Tokens(signatureA);
        var b = Tokens(signatureB);
        if (a.Count == 0 || b.Count == 0)
            return 0;
        var lcs = LongestCommonSubsequence(a, b);
        return (double)lcs / Math.Max(a.Count, b.Count);
    }

    private static List<string> Tokens(string? signature)
        => (signature ?? "")
            .Split('>', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(token => token.Length > 0)
            .ToList();

    private static int LongestCommonSubsequence(IReadOnlyList<string> a, IReadOnlyList<string> b)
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
        return table[0, 0];
    }
}
