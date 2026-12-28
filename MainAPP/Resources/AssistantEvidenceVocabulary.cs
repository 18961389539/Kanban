using MainAPP.Services;

namespace MainAPP.Resources;

/// <summary>
/// 证据校验使用的指标、单位、时间与派生词表。
/// 放在 Resources 目录：这些是解析用的领域词表而非界面显示文案，不参与本地化守卫的硬编码扫描。
/// </summary>
public static class AssistantEvidenceVocabulary
{
    /// <summary>指标词 → 指标 key。按长度降序匹配，避免"综合 OEE"被"OEE"截断。</summary>
    public static IReadOnlyList<(string Alias, string Metric)> MetricAliases { get; } = Build(
        ("综合 OEE", AssistantMetric.Oee), ("综合OEE", AssistantMetric.Oee), ("OEE", AssistantMetric.Oee),
        ("良品率", AssistantMetric.QualityRate), ("合格率", AssistantMetric.QualityRate),
        ("性能率", AssistantMetric.PerformanceRate), ("开动率", AssistantMetric.AvailabilityRate),
        ("可用率", AssistantMetric.AvailabilityRate),
        ("合格产量", AssistantMetric.OkCount), ("合格件数", AssistantMetric.OkCount), ("合格数", AssistantMetric.OkCount), ("合格", AssistantMetric.OkCount),
        ("不良件数", AssistantMetric.NgCount), ("不良数", AssistantMetric.NgCount), ("不良", AssistantMetric.NgCount),
        ("总产量", AssistantMetric.Output), ("产量", AssistantMetric.Output), ("产出", AssistantMetric.Output),
        ("生产了", AssistantMetric.Output), ("生产", AssistantMetric.Output),
        ("报警时长", AssistantMetric.AlarmTime), ("报警时间", AssistantMetric.AlarmTime),
        ("停机时长", AssistantMetric.Downtime), ("停机时间", AssistantMetric.Downtime), ("停机", AssistantMetric.Downtime),
        ("运行时长", AssistantMetric.RunTime), ("运行时间", AssistantMetric.RunTime), ("运行", AssistantMetric.RunTime),
        ("待机时长", AssistantMetric.PausedTime), ("待机时间", AssistantMetric.PausedTime), ("待机", AssistantMetric.PausedTime),
        ("离线时长", AssistantMetric.OfflineTime), ("离线", AssistantMetric.OfflineTime),
        ("报警次数", AssistantMetric.AlarmCount), ("报警", AssistantMetric.AlarmCount),
        ("缺陷件数", AssistantMetric.DefectCount), ("缺陷数", AssistantMetric.DefectCount), ("缺陷", AssistantMetric.DefectCount),
        ("目标产能", AssistantMetric.TargetCycle), ("额定产能", AssistantMetric.TargetCycle),
        ("环比", AssistantMetric.PeriodOverPeriod),
        ("同比", AssistantMetric.YearOverYear),
        ("百分点变化", AssistantMetric.PercentagePointChange), ("百分点", AssistantMetric.PercentagePointChange),
        ("百分比变化", AssistantMetric.PercentChange), ("变化率", AssistantMetric.PercentChange),
        ("OEE 损失", AssistantMetric.OeeLoss), ("OEE损失", AssistantMetric.OeeLoss),
        ("产能损失", AssistantMetric.CapacityLoss), ("产能缺口", AssistantMetric.CapacityLoss),
        ("平均故障时间", AssistantMetric.Mtbf), ("平均故障间隔", AssistantMetric.Mtbf), ("MTBF", AssistantMetric.Mtbf),
        ("平均修复时间", AssistantMetric.Mttr), ("MTTR", AssistantMetric.Mttr),
        ("趋势变化", AssistantMetric.Trend), ("趋势", AssistantMetric.Trend),
        ("班次对比", AssistantMetric.ShiftComparison), ("排名", AssistantMetric.Rank), ("名次", AssistantMetric.Rank));

    /// <summary>单位文本 → 单位 key。长词优先。</summary>
    public static IReadOnlyList<(string Alias, string Unit)> UnitAliases { get; } = Build(
        ("个百分点", AssistantUnit.PercentagePoint), ("百分点", AssistantUnit.PercentagePoint),
        ("件/小时", AssistantUnit.PiecesPerHour), ("件每小时", AssistantUnit.PiecesPerHour),
        ("％", AssistantUnit.Percent), ("%", AssistantUnit.Percent), ("百分比", AssistantUnit.Percent),
        ("小时", AssistantUnit.Hour), ("分钟", AssistantUnit.Minute),
        ("件", AssistantUnit.Piece), ("个", AssistantUnit.Piece),
        ("次", AssistantUnit.Count), ("名", AssistantUnit.Rank), ("位", AssistantUnit.Rank));

    /// <summary>派生指标集合：这些数值必须由 C# 计算后写入证据库，模型不得自行推算。</summary>
    public static IReadOnlySet<string> DerivedMetrics { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        AssistantMetric.PeriodOverPeriod, AssistantMetric.YearOverYear, AssistantMetric.PercentChange,
        AssistantMetric.PercentagePointChange, AssistantMetric.OeeLoss, AssistantMetric.CapacityLoss,
        AssistantMetric.Mtbf, AssistantMetric.Mttr, AssistantMetric.Rank, AssistantMetric.Trend,
        AssistantMetric.ShiftComparison,
    };

    /// <summary>指标 key → 本地化显示名，用于证据来源展示。</summary>
    public static IReadOnlyDictionary<string, string> MetricDisplayNames => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [AssistantMetric.Output] = Strings.AssistantEv_Output,
        [AssistantMetric.OkCount] = Strings.AssistantEv_OkCount,
        [AssistantMetric.NgCount] = Strings.AssistantEv_NgCount,
        [AssistantMetric.QualityRate] = Strings.AssistantEv_QualityRate,
        [AssistantMetric.PerformanceRate] = Strings.AssistantEv_PerformanceRate,
        [AssistantMetric.AvailabilityRate] = Strings.AssistantEv_AvailabilityRate,
        [AssistantMetric.Oee] = Strings.AssistantEv_Oee,
        [AssistantMetric.RunTime] = Strings.AssistantEv_RunTime,
        [AssistantMetric.AlarmTime] = Strings.AssistantEv_AlarmTime,
        [AssistantMetric.PausedTime] = Strings.AssistantEv_PausedTime,
        [AssistantMetric.OfflineTime] = Strings.AssistantEv_OfflineTime,
        [AssistantMetric.Downtime] = Strings.AssistantEv_Downtime,
        [AssistantMetric.AlarmCount] = Strings.AssistantEv_AlarmCount,
        [AssistantMetric.DefectCount] = Strings.AssistantEv_DefectCount,
        [AssistantMetric.TargetCycle] = Strings.AssistantEv_TargetCycle,
        [AssistantMetric.PeriodOverPeriod] = Strings.AssistantEv_PeriodOverPeriod,
        [AssistantMetric.YearOverYear] = Strings.AssistantEv_YearOverYear,
        [AssistantMetric.PercentChange] = Strings.AssistantEv_PercentChange,
        [AssistantMetric.PercentagePointChange] = Strings.AssistantEv_PercentagePointChange,
        [AssistantMetric.OeeLoss] = Strings.AssistantEv_OeeLoss,
        [AssistantMetric.CapacityLoss] = Strings.AssistantEv_CapacityLoss,
        [AssistantMetric.Mtbf] = Strings.AssistantEv_Mtbf,
        [AssistantMetric.Mttr] = Strings.AssistantEv_Mttr,
        [AssistantMetric.Rank] = Strings.AssistantEv_Rank,
        [AssistantMetric.Trend] = Strings.AssistantEv_Trend,
        [AssistantMetric.ShiftComparison] = Strings.AssistantEv_ShiftComparison,
    };

    /// <summary>时间词及其相对今天的偏移天数，用于回答里的时间范围校验。</summary>
    public static IReadOnlyList<(string Alias, int OffsetDays, bool WholeDay)> TimeAliases { get; } = Build(
        ("大前天", -3, true), ("前天", -2, true), ("昨天", -1, true), ("昨日", -1, true),
        ("今天", 0, true), ("今日", 0, true), ("本日", 0, true),
        ("明天", 1, true), ("明日", 1, true), ("后天", 2, true));

    /// <summary>单位显示文本（数值按显示口径存放，如 OEE 存 72.3 而不是 0.723）。</summary>
    public const string UnitPiece = "件";
    public const string UnitPercent = "%";
    public const string UnitPercentagePoint = "个百分点";
    public const string UnitHour = "小时";
    public const string UnitMinute = "分钟";
    public const string UnitCount = "次";
    public const string UnitRank = "名";
    public const string UnitPiecesPerHour = "件/小时";

    /// <summary>回答解析用的中文模式与指代词（解析领域词，非界面显示文案）。</summary>
    public const string NumberPattern =
        @"(?<num>-?\d+(?:\.\d+)?)\s*(?<unit>个百分点|百分点|％|%|件/小时|件每小时|小时|分钟|件|个|次|名|位)?";
    public const string DatePattern =
        @"\d{4}[-/年]\d{1,2}[-/月]\d{1,2}日?|\d{1,2}月\d{1,2}日|\d{1,2}:\d{2}(?::\d{2})?";
    public const string ClausePattern = @"[。！？；;\n，,]";
    public const string MarkdownDecoration = @"[#*`|>]";
    public static readonly string[] PlantWords = ["全厂", "合计", "整个厂"];
    public static readonly string[] CurrentDeviceWords = ["这台", "当前设备", "选中设备"];

    /// <summary>按别名长度降序排列，保证长词优先匹配。</summary>
    private static IReadOnlyList<(string Alias, TValue Value)> Build<TValue>(params (string Alias, TValue Value)[] items)
        => items.OrderByDescending(item => item.Alias.Length).ThenBy(item => item.Alias, StringComparer.Ordinal).ToList();

    private static IReadOnlyList<(string Alias, int OffsetDays, bool WholeDay)> Build(
        params (string Alias, int OffsetDays, bool WholeDay)[] items)
        => items.OrderByDescending(item => item.Alias.Length).ToList();
}

/// <summary>证据校验与来源展示文案（Services 目录受本地化守卫扫描，中文统一放这里）。</summary>
public static class AssistantEvidenceText
{
    public const string ViewRaw = "查看原始数据";
    public const string ViewTrend = "查看趋势图";
    public const string ContinueAnalyze = "继续分析原因";
    public const string SourcePrefix = "数据来源：";
    public const string EvidenceTag = "证据";
    public const string VerifiedFooter = "以上数值均由系统按原始数据计算并核对。";
    public const string NoData = "这段时间没有查到可用数据，不能给出结论，也没有编造数值。";
    public const string CrossDevice = "设备与数据对应关系错误（交叉引用）";
    public const string TimeRange = "时间范围与证据不一致";
    public const string UnitMismatch = "单位与证据不一致";
    public const string Fabricated = "数值不在原始证据里";
    public const string UngroundedDerived = "派生指标未经系统计算";
    public const string ViolationPrefix = "回答与原始数据不一致，已按证据重新生成：";
    public const string SourceOee = "设备状态记录、报警记录和生产快照";
    public const string SourceDowntime = "设备状态记录与报警记录";
    public const string SourceSnapshot = "产量快照";
    public const string SourceRuntime = "当前班次运行记录";
    public const string SourceDefect = "缺陷记录";
}
