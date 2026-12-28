using System.Globalization;
using MainAPP.Services;

namespace MainAPP.Resources;

/// <summary>
/// P1-03 生产损失及经济价值分析的显示文案：工具说明、参数说明、四类损失报告、
/// 改善机会排名与收益估算格式化。所有估算前提均显式标注，避免把理论产能等同于实际利润。
/// 文案统一维护在 Localization.csv（AssistantLoss_*），本类只提供强类型访问入口。
/// </summary>
public static class AssistantLossAnalysisVocabulary
{
    // ── 工具说明 ──
    public static string ToolTitleCapacity => Strings.AssistantLoss_ToolTitleCapacity;
    public static string ToolDescCapacity => Strings.AssistantLoss_ToolDescCapacity;

    public static string ToolTitleQuality => Strings.AssistantLoss_ToolTitleQuality;
    public static string ToolDescQuality => Strings.AssistantLoss_ToolDescQuality;

    public static string ToolTitleSpeed => Strings.AssistantLoss_ToolTitleSpeed;
    public static string ToolDescSpeed => Strings.AssistantLoss_ToolDescSpeed;

    public static string ToolTitleIdle => Strings.AssistantLoss_ToolTitleIdle;
    public static string ToolDescIdle => Strings.AssistantLoss_ToolDescIdle;

    public static string ToolTitleRank => Strings.AssistantLoss_ToolTitleRank;
    public static string ToolDescRank => Strings.AssistantLoss_ToolDescRank;

    public static string ToolTitleBenefit => Strings.AssistantLoss_ToolTitleBenefit;
    public static string ToolDescBenefit => Strings.AssistantLoss_ToolDescBenefit;

    // ── 参数说明 ──
    public static string ParamPeriodDesc => Strings.AssistantLoss_ParamPeriodDesc;
    public static string ParamDeviceDesc => Strings.AssistantLoss_ParamDeviceDesc;
    public static string ParamUnitProfitDesc => Strings.AssistantLoss_ParamUnitProfitDesc;
    public static string ParamMonthDaysDesc => Strings.AssistantLoss_ParamMonthDaysDesc;

    // ── 通用文案 ──
    public static string NoDevices => Strings.AssistantLoss_NoDevices;
    public static string NoTargetCapacity => Strings.AssistantLoss_NoTargetCapacity;
    public static string InvalidTime => Strings.AssistantLoss_InvalidTime;
    public static string InvalidUnitProfit => Strings.AssistantLoss_InvalidUnitProfit;
    public static string InvalidMonthDays => Strings.AssistantLoss_InvalidMonthDays;
    public static string UnitPiece => Strings.AssistantLoss_UnitPiece;
    public static string UnitYuan => Strings.AssistantLoss_UnitYuan;
    public const string UnitPercent = "%";
    public const string FormatPercent = "{0:0.0}%";
    public const string FormatPieces = "{0:0.##}";
    public const string FormatMoney = "{0:0.##}";

    // ── 估算前提（所有收益/排名结果必须附带）──
    public static string PremiseHeader => Strings.AssistantLoss_PremiseHeader;
    public static string PremiseTheoretical => Strings.AssistantLoss_PremiseTheoretical;
    public static string PremiseRatio => Strings.AssistantLoss_PremiseRatio;
    public static string PremiseProfit => Strings.AssistantLoss_PremiseProfit;
    public static string PremiseNoProfit => Strings.AssistantLoss_PremiseNoProfit;
    public static string PremiseNotProfit => Strings.AssistantLoss_PremiseNotProfit;
    public static string PremiseNoProfitTail => Strings.AssistantLoss_PremiseNoProfitTail;
    public static string PremiseAllocation => Strings.AssistantLoss_PremiseAllocation;
    public static string PremiseNoProfitHint => Strings.AssistantLoss_PremiseNoProfitHint;

    public static string FormatWindow(DateTime from, DateTime to)
        => string.Format(CultureInfo.InvariantCulture, Strings.AssistantLoss_WindowRange, from, to);

    public static string PremiseBlock(bool hasProfit, bool hasNamedAlarm)
    {
        var lines = new List<string>
        {
            PremiseHeader,
            PremiseTheoretical,
            PremiseRatio,
            hasProfit ? PremiseProfit : PremiseNoProfit,
            hasProfit ? PremiseNotProfit : PremiseNoProfitTail,
        };
        if (hasNamedAlarm)
            lines.Add(PremiseAllocation);
        if (!hasProfit)
            lines.Add(PremiseNoProfitHint);
        return string.Join("\n", lines);
    }

    // ── 四类损失报告 ──
    public static string FormatCapacity(LossWindow window)
    {
        var lines = new List<string>
        {
            string.Format(CultureInfo.InvariantCulture,
                Strings.AssistantLoss_CapHeader,
                window.PeriodText, window.Entries.Count, window.PlannedHours),
            string.Format(CultureInfo.InvariantCulture,
                Strings.AssistantLoss_CapSummary,
                F(window.TheoreticalOutput), window.Ok.ToString(CultureInfo.InvariantCulture),
                F(window.CapacityLoss), window.Days, F(window.PerDay(window.CapacityLoss))),
            string.Format(CultureInfo.InvariantCulture,
                Strings.AssistantLoss_CapBreakdown,
                F(window.IdleLoss), F(window.AlarmLoss), F(window.PausedLoss),
                F(window.SpeedLoss), F(window.QualityLoss)),
        };

        foreach (var entry in window.Entries)
        {
            lines.Add(string.Format(CultureInfo.InvariantCulture,
                Strings.AssistantLoss_CapDeviceLine,
                entry.DeviceName, F(entry.TheoreticalOutput), entry.Ok.ToString(CultureInfo.InvariantCulture),
                F(entry.CapacityLoss), F(entry.IdleLoss), F(entry.SpeedLoss), F(entry.QualityLoss),
                entry.TargetPerHour.ToString(CultureInfo.InvariantCulture)));
        }

        lines.Add(Strings.AssistantLoss_CapFormula);
        lines.Add(PremiseTheoretical);
        return string.Join("\n", lines);
    }

    public static string FormatQuality(LossWindow window)
    {
        var total = window.Ok + window.Ng;
        var defectRate = total > 0 ? (decimal)window.Ng / total * 100m : 0m;
        var lines = new List<string>
        {
            string.Format(CultureInfo.InvariantCulture,
                Strings.AssistantLoss_QualHeader, window.PeriodText, window.Entries.Count),
            string.Format(CultureInfo.InvariantCulture,
                Strings.AssistantLoss_QualSummary,
                window.Ok.ToString(CultureInfo.InvariantCulture), window.Ng.ToString(CultureInfo.InvariantCulture),
                P(defectRate), F(window.QualityLoss), F(window.PerDay(window.QualityLoss))),
        };
        foreach (var entry in window.Entries)
        {
            var entryTotal = entry.Ok + entry.Ng;
            var rate = entryTotal > 0 ? (decimal)entry.Ng / entryTotal * 100m : 0m;
            lines.Add(string.Format(CultureInfo.InvariantCulture,
                Strings.AssistantLoss_QualDeviceLine,
                entry.DeviceName, entry.Ok.ToString(CultureInfo.InvariantCulture),
                entry.Ng.ToString(CultureInfo.InvariantCulture), P(rate), F(entry.QualityLoss)));
        }
        lines.Add(Strings.AssistantLoss_QualFormula);
        lines.Add(PremiseTheoretical);
        return string.Join("\n", lines);
    }

    public static string FormatSpeed(LossWindow window)
    {
        var idealRun = window.Entries.Sum(entry => entry.TargetPerHour * (decimal)entry.RunHours);
        var actualTotal = window.Ok + window.Ng;
        var performance = idealRun > 0 ? (decimal)actualTotal / idealRun * 100m : 0m;
        var lines = new List<string>
        {
            string.Format(CultureInfo.InvariantCulture,
                Strings.AssistantLoss_SpdHeader,
                window.PeriodText, window.Entries.Count, window.RunHours),
            string.Format(CultureInfo.InvariantCulture,
                Strings.AssistantLoss_SpdSummary,
                F(idealRun), actualTotal.ToString(CultureInfo.InvariantCulture), P(performance),
                F(window.SpeedLoss), F(window.PerDay(window.SpeedLoss))),
        };
        foreach (var entry in window.Entries)
        {
            var ideal = entry.TargetPerHour * (decimal)entry.RunHours;
            var rate = ideal > 0 ? (decimal)(entry.Ok + entry.Ng) / ideal * 100m : 0m;
            lines.Add(string.Format(CultureInfo.InvariantCulture,
                Strings.AssistantLoss_SpdDeviceLine,
                entry.DeviceName, entry.RunHours, F(ideal),
                (entry.Ok + entry.Ng).ToString(CultureInfo.InvariantCulture), P(rate), F(entry.SpeedLoss)));
        }
        lines.Add(Strings.AssistantLoss_SpdFormula);
        lines.Add(PremiseTheoretical);
        return string.Join("\n", lines);
    }

    public static string FormatIdle(LossWindow window)
    {
        var lines = new List<string>
        {
            string.Format(CultureInfo.InvariantCulture,
                Strings.AssistantLoss_IdleHeader, window.PeriodText, window.Entries.Count),
            string.Format(CultureInfo.InvariantCulture,
                Strings.AssistantLoss_IdleSummary,
                window.AlarmHours, window.PausedHours, F(window.IdleLoss), F(window.AlarmLoss),
                F(window.PausedLoss), F(window.PerDay(window.IdleLoss))),
        };
        foreach (var entry in window.Entries)
        {
            lines.Add(string.Format(CultureInfo.InvariantCulture,
                Strings.AssistantLoss_IdleDeviceLine,
                entry.DeviceName, entry.AlarmHours, entry.PausedHours,
                F(entry.IdleLoss), F(entry.AlarmLoss), F(entry.PausedLoss)));
        }
        lines.Add(Strings.AssistantLoss_IdleFormula);
        lines.Add(PremiseTheoretical);
        return string.Join("\n", lines);
    }

    // ── 改善机会排名 ──
    public static string FormatRank(ImprovementRanking ranking)
    {
        var lines = new List<string>
        {
            string.Format(CultureInfo.InvariantCulture,
                Strings.AssistantLoss_RankHeader,
                ranking.Window.PeriodText),
        };
        if (ranking.Opportunities.Count == 0)
        {
            lines.Add(Strings.AssistantLoss_RankEmpty);
            return string.Join("\n", lines);
        }

        lines.Add(Strings.AssistantLoss_RankTableHeader);
        lines.Add("| --- | --- | ---: | ---: | ---: |");
        for (var i = 0; i < ranking.Opportunities.Count; i++)
        {
            var item = ranking.Opportunities[i];
            lines.Add(string.Format(CultureInfo.InvariantCulture,
                "| {0} | {1} | {2} | {3} | {4} |",
                (i + 1).ToString(CultureInfo.InvariantCulture), item.Name,
                F(item.DailyTheoreticalLoss), P(item.RecoveryRatio * 100m),
                F(item.DailyRecoverableOutput)));
        }

        lines.Add(string.Format(CultureInfo.InvariantCulture,
            Strings.AssistantLoss_RankTotal,
            F(ranking.TotalDailyTheoreticalLoss), F(ranking.TotalDailyRecoverableOutput)));
        if (ranking.UnitProfit.HasValue)
        {
            var monthly = ranking.TotalDailyRecoverableOutput * ranking.UnitProfit.Value * ranking.MonthDays;
            lines.Add(string.Format(CultureInfo.InvariantCulture,
                Strings.AssistantLoss_RankProfitLine,
                F(ranking.UnitProfit.Value), ranking.MonthDays.ToString(CultureInfo.InvariantCulture),
                F(ranking.TotalDailyRecoverableOutput), F(monthly)));
        }
        lines.Add(PremiseBlock(ranking.UnitProfit.HasValue, HasNamedAlarm(ranking.Opportunities)));
        return string.Join("\n", lines);
    }

    // ── 改善收益估算 ──
    public static string FormatBenefit(BenefitEstimate estimate)
    {
        var ranking = estimate.Ranking;
        var lines = new List<string>
        {
            string.Format(CultureInfo.InvariantCulture,
                Strings.AssistantLoss_BenefitHeader, ranking.Window.PeriodText, ranking.Window.Days),
            string.Format(CultureInfo.InvariantCulture,
                Strings.AssistantLoss_BenefitSummary,
                F(ranking.TotalDailyTheoreticalLoss), F(ranking.TotalDailyRecoverableOutput)),
        };
        if (ranking.Opportunities.Count > 0)
        {
            var top = ranking.Opportunities.Take(5);
            lines.Add(Strings.AssistantLoss_BenefitTopPrefix + string.Join(Strings.AssistantLoss_BenefitListSep, top.Select((item, i) =>
                string.Format(CultureInfo.InvariantCulture, Strings.AssistantLoss_BenefitTopItem,
                    i + 1, item.Name, F(item.DailyRecoverableOutput), P(item.RecoveryRatio * 100m)))) + Strings.AssistantLoss_BenefitSentenceEnd);
        }

        if (estimate.HasProfit && estimate.MonthlyBenefit.HasValue)
        {
            lines.Add(string.Format(CultureInfo.InvariantCulture,
                Strings.AssistantLoss_BenefitMonthlyLine,
                F(ranking.TotalDailyRecoverableOutput), F(estimate.UnitProfit!.Value),
                estimate.MonthDays.ToString(CultureInfo.InvariantCulture), F(estimate.MonthlyBenefit.Value)));
        }
        else
        {
            lines.Add(Strings.AssistantLoss_BenefitNoProfitLine);
        }

        lines.Add(PremiseBlock(estimate.HasProfit, HasNamedAlarm(ranking.Opportunities)));
        return string.Join("\n", lines);
    }

    private static bool HasNamedAlarm(IReadOnlyList<ImprovementOpportunity> items)
        => items.Any(item => item.Category == ImprovementCategoryNamedAlarm);

    // 改善机会名称与分类标识
    public static string OpportunityPaused => Strings.AssistantLoss_OpportunityPaused;
    public static string OpportunityQuality => Strings.AssistantLoss_OpportunityQuality;
    public static string OpportunitySpeed => Strings.AssistantLoss_OpportunitySpeed;
    public const string ImprovementCategoryNamedAlarm = "named_alarm";
    public const string ImprovementCategoryPaused = "paused";
    public const string ImprovementCategoryQuality = "quality";
    public const string ImprovementCategorySpeed = "speed";

    private static string F(decimal value)
        => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string P(decimal value)
        => string.Format(CultureInfo.InvariantCulture, FormatPercent, value);
}
