namespace MainAPP.Services;

/// <summary>四类生产损失：产能（总）、质量、速度、空闲。</summary>
public enum ProductionLossKind
{
    Capacity = 0,
    Quality = 1,
    Speed = 2,
    Idle = 3,
}

/// <summary>单台设备在一个时间窗内的产量、状态时长与四类损失折算（件）。</summary>
public sealed record LossEntry(
    string DeviceId,
    string DeviceName,
    int TargetPerHour,
    double RunHours,
    double AlarmHours,
    double PausedHours,
    double OfflineHours,
    double PlannedHours,
    decimal TheoreticalOutput,
    int Ok,
    int Ng,
    decimal CapacityLoss,
    decimal QualityLoss,
    decimal SpeedLoss,
    decimal IdleLoss,
    decimal AlarmLoss,
    decimal PausedLoss);

/// <summary>一次损失分析的时间窗与逐设备明细。</summary>
public sealed record LossWindow(
    DateTime From,
    DateTime To,
    double Days,
    string PeriodText,
    IReadOnlyList<LossEntry> Entries)
{
    public decimal CapacityLoss => Entries.Sum(entry => entry.CapacityLoss);
    public decimal QualityLoss => Entries.Sum(entry => entry.QualityLoss);
    public decimal SpeedLoss => Entries.Sum(entry => entry.SpeedLoss);
    public decimal IdleLoss => Entries.Sum(entry => entry.IdleLoss);
    public decimal AlarmLoss => Entries.Sum(entry => entry.AlarmLoss);
    public decimal PausedLoss => Entries.Sum(entry => entry.PausedLoss);
    public decimal TheoreticalOutput => Entries.Sum(entry => entry.TheoreticalOutput);
    public int Ok => Entries.Sum(entry => entry.Ok);
    public int Ng => Entries.Sum(entry => entry.Ng);
    public double RunHours => Entries.Sum(entry => entry.RunHours);
    public double AlarmHours => Entries.Sum(entry => entry.AlarmHours);
    public double PausedHours => Entries.Sum(entry => entry.PausedHours);
    public double PlannedHours => Entries.Sum(entry => entry.PlannedHours);

    /// <summary>把窗口损失折算为每日理论损失（天数不足 1 天按 1 天计）。</summary>
    public decimal PerDay(decimal windowLoss) => Days > 0 ? windowLoss / (decimal)Days : windowLoss;
}

/// <summary>一条改善机会：每日理论损失 × 预计可恢复比例 = 每日可恢复产量。</summary>
public sealed record ImprovementOpportunity(
    string Name,
    string Category,
    decimal DailyTheoreticalLoss,
    decimal RecoveryRatio,
    decimal DailyRecoverableOutput);

/// <summary>改善机会自动排名结果。</summary>
public sealed record ImprovementRanking(
    LossWindow Window,
    IReadOnlyList<ImprovementOpportunity> Opportunities,
    decimal TotalDailyTheoreticalLoss,
    decimal TotalDailyRecoverableOutput,
    decimal? UnitProfit,
    int MonthDays);

/// <summary>改善收益估算结果，附带估算前提标记。</summary>
public sealed record BenefitEstimate(
    ImprovementRanking Ranking,
    decimal? UnitProfit,
    int MonthDays,
    decimal? MonthlyBenefit,
    bool HasProfit);

/// <summary>损失分析可配置参数（默认恢复比例均为估算假设，需现场验证）。</summary>
public sealed class ProductionLossOptions
{
    /// <summary>报警停机类默认可恢复比例（假设）。</summary>
    public decimal AlarmRecoveryRatio { get; set; } = 0.50m;

    /// <summary>待机等待类默认可恢复比例（假设）。</summary>
    public decimal PausedRecoveryRatio { get; set; } = 0.40m;

    /// <summary>质量不良类默认可恢复比例（假设）。</summary>
    public decimal QualityRecoveryRatio { get; set; } = 0.70m;

    /// <summary>速度节拍类默认可恢复比例（假设）。</summary>
    public decimal SpeedRecoveryRatio { get; set; } = 0.30m;

    /// <summary>每月默认生产天数。</summary>
    public int DefaultMonthDays { get; set; } = 26;

    /// <summary>参与排名的改善机会上限。</summary>
    public int MaxOpportunities { get; set; } = 12;
}
