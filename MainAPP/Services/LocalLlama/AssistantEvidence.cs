using System.Globalization;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>
/// 一条业务指标及其完整数据来源。回答里出现的每个数值都必须能绑定到这样的证据，
/// 而不是仅凭"数字恰好在原文出现过"就放行。
/// </summary>
public sealed record AssistantEvidence(
    string EvidenceId,
    string DeviceId,
    string Metric,
    decimal Value,
    string Unit,
    DateTime From,
    DateTime To,
    string Source,
    DateTime CollectedAt)
{
    /// <summary>显示精度对应的数值容差：1 位小数的百分比/小时允许半个末位，整数件数按整数比。</summary>
    public decimal Tolerance => AssistantUnit.ToleranceFor(Unit);
}

/// <summary>指标 key。原始指标与派生指标分开，派生指标只允许由 C# 计算产出。</summary>
public static class AssistantMetric
{
    public const string Output = "output";
    public const string OkCount = "ok_count";
    public const string NgCount = "ng_count";
    public const string QualityRate = "quality_rate";
    public const string PerformanceRate = "performance_rate";
    public const string AvailabilityRate = "availability_rate";
    public const string Oee = "oee";
    public const string RunTime = "run_time";
    public const string AlarmTime = "alarm_time";
    public const string PausedTime = "paused_time";
    public const string OfflineTime = "offline_time";
    public const string Downtime = "downtime";
    public const string AlarmCount = "alarm_count";
    public const string DefectCount = "defect_count";
    public const string TargetCycle = "target_cycle";

    // 派生指标：全部由 AssistantMetricCalculator 计算
    public const string PeriodOverPeriod = "period_over_period";
    public const string YearOverYear = "year_over_year";
    public const string PercentChange = "percent_change";
    public const string PercentagePointChange = "percentage_point_change";
    public const string OeeLoss = "oee_loss";
    public const string CapacityLoss = "capacity_loss";
    public const string Mtbf = "mtbf";
    public const string Mttr = "mttr";
    public const string Rank = "rank";
    public const string Trend = "trend";
    public const string ShiftComparison = "shift_comparison";
}

/// <summary>单位 key 及显示格式。数值按显示口径存放（如 OEE 存 72.3 而不是 0.723），避免换算导致校验漂移。</summary>
public static class AssistantUnit
{
    public const string Piece = AssistantEvidenceVocabulary.UnitPiece;
    public const string Percent = AssistantEvidenceVocabulary.UnitPercent;
    public const string PercentagePoint = AssistantEvidenceVocabulary.UnitPercentagePoint;
    public const string Hour = AssistantEvidenceVocabulary.UnitHour;
    public const string Minute = AssistantEvidenceVocabulary.UnitMinute;
    public const string Count = AssistantEvidenceVocabulary.UnitCount;
    public const string Rank = AssistantEvidenceVocabulary.UnitRank;
    public const string PiecesPerHour = AssistantEvidenceVocabulary.UnitPiecesPerHour;

    public static decimal ToleranceFor(string unit) => unit switch
    {
        Percent or PercentagePoint or Hour or Minute or PiecesPerHour => 0.051m,
        _ => 0.001m,
    };

    public static decimal Parse(string raw)
        => decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0m;

    public static string Format(decimal value, string unit)
        => value.ToString("0.##", CultureInfo.InvariantCulture) + unit;
}
