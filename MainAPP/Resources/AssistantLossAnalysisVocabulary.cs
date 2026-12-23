using System.Globalization;
using MainAPP.Services;

namespace MainAPP.Resources;

/// <summary>
/// P1-03 生产损失及经济价值分析的全部中文文案：工具说明、参数说明、四类损失报告、
/// 改善机会排名与收益估算格式化。所有估算前提均显式标注，避免把理论产能等同于实际利润。
/// </summary>
public static class AssistantLossAnalysisVocabulary
{
    // ── 工具说明 ──
    public const string ToolTitleCapacity = "产能损失分析";
    public const string ToolDescCapacity = "按时间窗计算理论产能与实际合格产量的差额（总产能损失），并按空闲、速度、质量三类损失拆解，给出各设备明细。理论产能 = 目标产能 × 计划生产小时；属理论折算，不等于已确认的实际损失。";

    public const string ToolTitleQuality = "质量损失分析";
    public const string ToolDescQuality = "按时间窗统计不良件数与不良率，折算质量损失（可挽回的合格品上限），给出各设备明细。只读。";

    public const string ToolTitleSpeed = "速度损失分析";
    public const string ToolDescSpeed = "按时间窗比较运行小时内的理论产量与实际总产量，折算速度/节拍损失与性能率，给出各设备明细。只读。";

    public const string ToolTitleIdle = "空闲损失分析";
    public const string ToolDescIdle = "按时间窗把报警停机与待机空闲时长折算为产量损失（空闲损失），给出各设备明细与报警/待机拆分。只读。";

    public const string ToolTitleRank = "改善机会排名";
    public const string ToolDescRank = "基于产能损失拆解自动生成改善机会并按每日可恢复产量降序排名：每条给出每日理论损失、预计可恢复比例（估算假设）和每日可恢复产量。提供 unit_profit 时一并估算理论月度收益。只读。";

    public const string ToolTitleBenefit = "改善收益估算";
    public const string ToolDescBenefit = "按改善机会排名估算经济收益：每日可恢复产量 × 单件贡献利润 × 每月生产天数。需客户提供单件贡献利润（unit_profit）；未给出时只算可恢复产量。结果附估算前提，理论产能不等同于实际利润。只读。";

    // ── 参数说明 ──
    public const string ParamPeriodDesc = "问句里的时间，例如昨天、当前班次、近7天；留空看今天。";
    public const string ParamDeviceDesc = "设备名，这台表示当前选中的设备；留空看全部设备。";
    public const string ParamUnitProfitDesc = "单件贡献利润（元/件），由客户提供，用于估算经济收益；留空则只算可恢复产量，不估算金额。";
    public const string ParamMonthDaysDesc = "每月生产天数，默认 26 天；必须是 1 到 31 的整数。";

    // ── 通用文案 ──
    public const string NoDevices = "没有可分析的设备。";
    public const string NoTargetCapacity = "所选设备未设置目标产能，无法按理论产能折算损失。请先维护设备目标产能（件/小时）。";
    public const string InvalidTime = "无法识别时间条件，请改用今天、昨天或 yyyy-MM-dd 等明确时间。";
    public const string InvalidUnitProfit = "单件贡献利润无效，请提供大于 0 的数字（元/件）。";
    public const string InvalidMonthDays = "每月生产天数无效，请使用 1 到 31 的整数。";
    public const string UnitPiece = "件";
    public const string UnitYuan = "元";
    public const string UnitPercent = "%";
    public const string FormatPercent = "{0:0.0}%";
    public const string FormatPieces = "{0:0.##}";
    public const string FormatMoney = "{0:0.##}";

    // ── 估算前提（所有收益/排名结果必须附带）──
    public const string PremiseHeader = "估算前提：";
    public const string PremiseTheoretical = "1. 每日理论损失由目标产能与状态/产量数据折算，是理论上限，不等于实际已发生的损失或实际可增产数量。";
    public const string PremiseRatio = "2. 预计可恢复比例为经验假设（可按现场改善验证后调整），不是承诺值；实际恢复量取决于故障根因、维修与管理落地。";
    public const string PremiseProfit = "3. 单件贡献利润由客户提供，指扣除变动成本后的边际贡献，非销售额；未扣除改善实施、维护、能耗、良率波动及订单/库存约束。";
    public const string PremiseNoProfit = "3. 未提供单件贡献利润，仅估算可恢复产量，不估算经济收益。";
    public const string PremiseNotProfit = "4. 理论产能不等于实际利润：理论月度收益 = 每日可恢复产量 × 单件贡献利润 × 每月生产天数，仅为估算，实际收益须以财务核算与订单消化能力为准。";
    public const string PremiseNoProfitTail = "4. 理论产能不等于实际利润，实际收益须以财务核算与订单消化能力为准。";
    public const string PremiseAllocation = "5. 命名改善项目的理论损失按报警触发次数分摊报警停机时长后折算，用于排列优先级，非逐条报警的实测损失。";
    public const string PremiseNoProfitHint = "提示：提供 unit_profit（单件贡献利润，元/件）后可估算理论月度收益。";

    public static string FormatWindow(DateTime from, DateTime to)
        => string.Format(CultureInfo.InvariantCulture, "{0:yyyy-MM-dd HH:mm} 至 {1:yyyy-MM-dd HH:mm}", from, to);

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
                "{0} 产能损失分析（设备 {1} 台，计划生产 {2:0.##} 小时）：",
                window.PeriodText, window.Entries.Count, window.PlannedHours),
            string.Format(CultureInfo.InvariantCulture,
                "理论产能 {0} 件，实际合格 {1} 件，总产能损失 {2} 件（按 {3:0.##} 天折算，每日约 {4} 件）。",
                F(window.TheoreticalOutput), window.Ok.ToString(CultureInfo.InvariantCulture),
                F(window.CapacityLoss), window.Days, F(window.PerDay(window.CapacityLoss))),
            string.Format(CultureInfo.InvariantCulture,
                "损失拆解：空闲 {0} 件（报警 {1} + 待机 {2}），速度 {3} 件，质量 {4} 件。",
                F(window.IdleLoss), F(window.AlarmLoss), F(window.PausedLoss),
                F(window.SpeedLoss), F(window.QualityLoss)),
        };

        foreach (var entry in window.Entries)
        {
            lines.Add(string.Format(CultureInfo.InvariantCulture,
                "- {0}：理论 {1} 件 / 实际合格 {2} 件，产能损失 {3} 件（空闲 {4}、速度 {5}、质量 {6}；目标产能 {7} 件/小时）。",
                entry.DeviceName, F(entry.TheoreticalOutput), entry.Ok.ToString(CultureInfo.InvariantCulture),
                F(entry.CapacityLoss), F(entry.IdleLoss), F(entry.SpeedLoss), F(entry.QualityLoss),
                entry.TargetPerHour.ToString(CultureInfo.InvariantCulture)));
        }

        lines.Add("口径：理论产能 = 目标产能 × 计划生产小时（运行 + 报警 + 待机，不含离线）；总产能损失 = 理论产能 − 实际合格；空闲 + 速度 + 质量约等于总产能损失。");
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
                "{0} 质量损失分析（设备 {1} 台）：", window.PeriodText, window.Entries.Count),
            string.Format(CultureInfo.InvariantCulture,
                "合格 {0} 件，不良 {1} 件，不良率 {2}；质量损失（可挽回合格品上限）{3} 件，每日约 {4} 件。",
                window.Ok.ToString(CultureInfo.InvariantCulture), window.Ng.ToString(CultureInfo.InvariantCulture),
                P(defectRate), F(window.QualityLoss), F(window.PerDay(window.QualityLoss))),
        };
        foreach (var entry in window.Entries)
        {
            var entryTotal = entry.Ok + entry.Ng;
            var rate = entryTotal > 0 ? (decimal)entry.Ng / entryTotal * 100m : 0m;
            lines.Add(string.Format(CultureInfo.InvariantCulture,
                "- {0}：合格 {1} 件，不良 {2} 件（不良率 {3}），质量损失 {4} 件。",
                entry.DeviceName, entry.Ok.ToString(CultureInfo.InvariantCulture),
                entry.Ng.ToString(CultureInfo.InvariantCulture), P(rate), F(entry.QualityLoss)));
        }
        lines.Add("口径：质量损失 = 不良件数；按件数折算，未区分返工与报废的实际可挽回率。");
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
                "{0} 速度损失分析（设备 {1} 台，运行 {2:0.##} 小时）：",
                window.PeriodText, window.Entries.Count, window.RunHours),
            string.Format(CultureInfo.InvariantCulture,
                "运行期理论产量 {0} 件，实际总产量 {1} 件，性能率 {2}；速度损失 {3} 件，每日约 {4} 件。",
                F(idealRun), actualTotal.ToString(CultureInfo.InvariantCulture), P(performance),
                F(window.SpeedLoss), F(window.PerDay(window.SpeedLoss))),
        };
        foreach (var entry in window.Entries)
        {
            var ideal = entry.TargetPerHour * (decimal)entry.RunHours;
            var rate = ideal > 0 ? (decimal)(entry.Ok + entry.Ng) / ideal * 100m : 0m;
            lines.Add(string.Format(CultureInfo.InvariantCulture,
                "- {0}：运行 {1:0.##} 小时，理论 {2} 件 / 实际 {3} 件（性能率 {4}），速度损失 {5} 件。",
                entry.DeviceName, entry.RunHours, F(ideal),
                (entry.Ok + entry.Ng).ToString(CultureInfo.InvariantCulture), P(rate), F(entry.SpeedLoss)));
        }
        lines.Add("口径：速度损失 = max(0, 目标产能 × 运行小时 − 实际总产量)；反映运行期节拍偏慢与短停，不含报警与待机。");
        lines.Add(PremiseTheoretical);
        return string.Join("\n", lines);
    }

    public static string FormatIdle(LossWindow window)
    {
        var lines = new List<string>
        {
            string.Format(CultureInfo.InvariantCulture,
                "{0} 空闲损失分析（设备 {1} 台）：", window.PeriodText, window.Entries.Count),
            string.Format(CultureInfo.InvariantCulture,
                "报警 {0:0.##} 小时、待机 {1:0.##} 小时；空闲损失 {2} 件（报警 {3} + 待机 {4}），每日约 {5} 件。",
                window.AlarmHours, window.PausedHours, F(window.IdleLoss), F(window.AlarmLoss),
                F(window.PausedLoss), F(window.PerDay(window.IdleLoss))),
        };
        foreach (var entry in window.Entries)
        {
            lines.Add(string.Format(CultureInfo.InvariantCulture,
                "- {0}：报警 {1:0.##} 小时 / 待机 {2:0.##} 小时，空闲损失 {3} 件（报警 {4} + 待机 {5}）。",
                entry.DeviceName, entry.AlarmHours, entry.PausedHours,
                F(entry.IdleLoss), F(entry.AlarmLoss), F(entry.PausedLoss)));
        }
        lines.Add("口径：空闲损失 = 目标产能 ×（报警小时 + 待机小时），不含离线；按状态时长折算，未逐条核实停机原因。");
        lines.Add(PremiseTheoretical);
        return string.Join("\n", lines);
    }

    // ── 改善机会排名 ──
    public static string FormatRank(ImprovementRanking ranking)
    {
        var lines = new List<string>
        {
            string.Format(CultureInfo.InvariantCulture,
                "{0} 改善机会排名（每日理论损失 × 预计可恢复比例 = 每日可恢复产量）：",
                ranking.Window.PeriodText),
        };
        if (ranking.Opportunities.Count == 0)
        {
            lines.Add("本次没有可排名的改善机会（当日各损失折算为 0）。");
            return string.Join("\n", lines);
        }

        lines.Add("| 优先级 | 改善项目 | 每日理论损失(件) | 预计可恢复比例 | 每日可恢复产量(件) |");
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
            "合计：每日理论损失 {0} 件，预计每日可恢复 {1} 件。",
            F(ranking.TotalDailyTheoreticalLoss), F(ranking.TotalDailyRecoverableOutput)));
        if (ranking.UnitProfit.HasValue)
        {
            var monthly = ranking.TotalDailyRecoverableOutput * ranking.UnitProfit.Value * ranking.MonthDays;
            lines.Add(string.Format(CultureInfo.InvariantCulture,
                "按单件贡献利润 {0} 元、每月 {1} 天：理论月度收益 = {2} × {0} × {1} = {3} 元。",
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
                "{0} 改善收益估算（按 {1:0.##} 天折算的日均损失）：", ranking.Window.PeriodText, ranking.Window.Days),
            string.Format(CultureInfo.InvariantCulture,
                "改善机会每日理论损失合计 {0} 件，预计每日可恢复产量合计 {1} 件。",
                F(ranking.TotalDailyTheoreticalLoss), F(ranking.TotalDailyRecoverableOutput)),
        };
        if (ranking.Opportunities.Count > 0)
        {
            var top = ranking.Opportunities.Take(5);
            lines.Add("主要改善机会：" + string.Join("、", top.Select((item, i) =>
                string.Format(CultureInfo.InvariantCulture, "{0}.{1}（可恢复 {2} 件/日，{3}）",
                    i + 1, item.Name, F(item.DailyRecoverableOutput), P(item.RecoveryRatio * 100m)))) + "。");
        }

        if (estimate.HasProfit && estimate.MonthlyBenefit.HasValue)
        {
            lines.Add(string.Format(CultureInfo.InvariantCulture,
                "理论月度收益 = {0} 件/日 × {1} 元/件 × {2} 天/月 = {3} 元/月（理论估算，非实际利润）。",
                F(ranking.TotalDailyRecoverableOutput), F(estimate.UnitProfit!.Value),
                estimate.MonthDays.ToString(CultureInfo.InvariantCulture), F(estimate.MonthlyBenefit.Value)));
        }
        else
        {
            lines.Add("未提供单件贡献利润，未估算经济收益；如需估算，请由客户提供单件贡献利润（元/件）。");
        }

        lines.Add(PremiseBlock(estimate.HasProfit, HasNamedAlarm(ranking.Opportunities)));
        return string.Join("\n", lines);
    }

    private static bool HasNamedAlarm(IReadOnlyList<ImprovementOpportunity> items)
        => items.Any(item => item.Category == ImprovementCategoryNamedAlarm);

    // 改善机会名称与分类标识
    public const string OpportunityPaused = "待机等待";
    public const string OpportunityQuality = "质量不良";
    public const string OpportunitySpeed = "节拍偏慢";
    public const string ImprovementCategoryNamedAlarm = "named_alarm";
    public const string ImprovementCategoryPaused = "paused";
    public const string ImprovementCategoryQuality = "quality";
    public const string ImprovementCategorySpeed = "speed";

    private static string F(decimal value)
        => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string P(decimal value)
        => string.Format(CultureInfo.InvariantCulture, FormatPercent, value);
}
