namespace MainAPP.Resources;

/// <summary>
/// P1-05 AI 质量分析工具文案与统计口径说明。
/// 所有面向用户的中文集中在 Resources，避免 Services 目录出现硬编码中文显示字符串。
/// </summary>
public static class AssistantQualityVocabulary
{
    // ──────────── 工具名常量 ────────────
    public const string ToolQualityOverview = "query_quality_overview";
    public const string ToolQueryInspections = "query_inspections";
    public const string ToolQueryNcr = "query_ncr";
    public const string ToolDefectPareto = "analyze_defect_pareto";
    public const string ToolQualityTrend = "analyze_quality_trend";
    public const string ToolAnalyzeSpc = "analyze_spc";
    public const string ToolAnalyzeCpk = "analyze_cpk";
    public const string ToolCompareRecipe = "compare_recipe_quality";
    public const string ToolCompareShift = "compare_shift_quality";
    public const string ToolTraceBatch = "trace_defect_batch";
    public const string ToolDiagnoseRise = "diagnose_defect_rate_rise";

    public static readonly string[] ToolNames =
    [
        ToolQualityOverview, ToolQueryInspections, ToolQueryNcr,
        ToolDefectPareto, ToolQualityTrend, ToolAnalyzeSpc, ToolAnalyzeCpk,
        ToolCompareRecipe, ToolCompareShift, ToolTraceBatch, ToolDiagnoseRise,
    ];

    // ──────────── 工具标题与描述 ────────────
    public const string TitleQualityOverview = "质量概览";
    public const string DescQualityOverview = "按时间窗查询检验合格率、不合格品（NCR）数量与处置分布、缺陷排行、过程能力摘要和每日趋势；先看整体质量状况时调用。";

    public const string TitleQueryInspections = "检验记录";
    public const string DescQueryInspections = "查询质量检验单：单号、时间、设备、产品、批次、抽样数、判定结果与不合格检验项；可按设备、产品、批次、状态或关键词筛选。";

    public const string TitleQueryNcr = "不合格品报告";
    public const string DescQueryNcr = "查询不合格品报告（NCR）：缺陷名称、数量、严重度、批次/产品、处置方式、状态、原因分析与纠正措施；可按设备、缺陷、批次、产品或关键词筛选。";

    public const string TitleDefectPareto = "缺陷帕累托";
    public const string DescDefectPareto = "按缺陷类型统计窗口内新增不良件数与累计占比，给出 ABC 分类；同时对照 NCR 缺陷数量，用于定位主要缺陷集中点。";

    public const string TitleQualityTrend = "良率趋势";
    public const string DescQualityTrend = "按日统计不良率、合格/不良件数、检验合格率与 NCR 数量，比较前后半段变化并给出置信区间与样本量提示；判断不良率是否真的在升高时调用。";

    public const string TitleAnalyzeSpc = "SPC 异常解释";
    public const string DescAnalyzeSpc = "按设备与检验项计算 I-MR 控制图（Nelson 判异规则 1-4）并解释越界/漂移/趋势/连续同侧等异常；不指定设备与检验项时列出可分析的组合与异常数。";

    public const string TitleAnalyzeCpk = "过程能力";
    public const string DescAnalyzeCpk = "按设备与检验项计算 Cp/Cpk、均值、标准差、超差件数与 PPM，并对照 1.33/1.00 阈值解释能力不足；样本不足或缺少规格限时明确说明。";

    public const string TitleCompareRecipe = "配方质量对比";
    public const string DescCompareRecipe = "按设备当前配方与产品编码两个口径对比不良率与样本量；系统未保存历史配方，会明确提示该口径限制。";

    public const string TitleCompareShift = "班次质量对比";
    public const string DescCompareShift = "按班次对比不良率、缺陷数与样本量，并给出置信区间与显著性提示；用于排查班次差异与人员/交接因素。";

    public const string TitleTraceBatch = "不良批次追溯";
    public const string DescTraceBatch = "按批次号、产品、缺陷或 SN 关联检验单、NCR、工单、生产日志、报警与条码事件，输出按时间排序的追溯链，并区分关联与因果。";

    public const string TitleDiagnoseRise = "不良率升高排查";
    public const string DescDiagnoseRise = "用户问「最近为什么不良率越来越高」「不良率上升原因」时优先调用：一次完成近7天趋势、缺陷排名、设备对比、配方与产品对比、班次对比、报警前后质量对比、相关历史质量问题检索与待验证原因清单。所有结论均标注样本量、混杂因素，并区分统计相关性与故障原因。";

    // ──────────── 参数说明 ────────────
    public const string ParamPeriod = "时间范围，如近7天、昨天、今天、当前班次或 yyyy-MM-dd~yyyy-MM-dd；留空默认近7天。";
    public const string ParamDevice = "设备名；这台/当前设备表示当前选中设备，留空为全厂。";
    public const string ParamProduct = "产品型号/产品编码筛选（来自检验单、NCR 或工单）；留空不限制。";
    public const string ParamBatch = "批次号筛选（检验单 / NCR / 追溯）；留空不限制。";
    public const string ParamRecipe = "配方名筛选；当前系统仅有设备当前配方，属近似分层。";
    public const string ParamShift = "班次名称筛选，如白班、夜班；留空为全部班次。";
    public const string ParamDefect = "缺陷名称或关键词筛选（NCR / 缺陷快照）；留空不限制。";
    public const string ParamItem = "检验项名称（SPC / Cpk 分析用）；留空自动列出可分析项。";
    public const string ParamKeyword = "单号 / 缺陷 / 批次 / SN / 原因关键词；留空不限制。";
    public const string ParamStatus = "状态筛选：未关闭、Open、Closed、Void；留空为全部。";
    public const string ParamLimit = "最多返回条数（默认 10，最大 30）。";

    // ──────────── 通用口径与警示 ────────────
    public const string CaveatCorrelation = "统计口径提醒：以上为统计相关性，不等于故障原因；需结合换型、保养、物料批次与参数变更记录进一步验证。";
    public const string CaveatRecipeHistory = "配方口径提醒：系统未保存历史配方，配方列取设备当前配置，仅作近似分层；实际配方切换须核对 PLC 或配方下发记录。";
    public const string CaveatCausal = "待验证原因不是已确认根因；请按下列验证动作逐项排查后再下结论。";
    public const string CaveatCpkSample = "Cpk 建议至少 30 个测量值；样本不足时能力指数不稳定，仅作参考。";
    public const string CaveatSnBatch = "条码事件表的批次号字段当前为预留字段，批次追溯主要依赖检验单与 NCR 的批次记录。";
    public const string NoData = "这次没有查到符合条件的{0}记录。";
    public const string UnknownTool = "没有这个质量分析工具。";
    public const string ServiceUnavailable = "质量分析服务尚未启用，本次无法返回分析结果。";
    public const string NoQualityOverviewData = "质量概览";
    public const string UnitPiece = " 件";
    public const string UnitOrder = " 单";
    public const string ListSeparator = "、";
    public const string LabelOverall = "整体";
    public const string LabelWindowOverall = "窗口整体";
    public const string LabelEarly = "前半段";
    public const string LabelLate = "后半段";
    public const string NoWorkOrder = "未关联工单";
    public const string SpcAvailableRow = "{0}/{1} {2} 样本 / {3} 判异";
    public const string SpcFirstIndex = "（首次点 #{0}）";

    public static readonly string[] CurrentDeviceAliases =
        ["这台", "当前设备", "选中设备", "this device", "selected device"];

    public static readonly string[] AllPlantAliases =
        ["全厂", "整个厂", "全部", "whole plant"];
    public const string InvalidPeriod = "无法识别时间条件「{0}」，请改用近7天、昨天、今天或 yyyy-MM-dd~yyyy-MM-dd；不会回退到默认区间。";
    public const string UnknownDevice = "没有名为 {0} 的设备。";
    public const string NotConfigured = "质量分析服务没有配置。";

    public const string HeaderRange = "窗口 {0:yyyy-MM-dd HH:mm} 至 {1:yyyy-MM-dd HH:mm}";
    public const string HeaderScope = "范围：{0}";
    public const string ScopeAll = "全厂";
    public const string ScopeDevice = "设备 {0}";
    public const string ScopeDeviceProduct = "设备 {0} / 产品 {1}";
    public const string ScopeBatch = "批次 {0}";
    public const string ScopeProduct = "产品 {0}";
    public const string ScopeShift = "班次 {0}";
    public const string Unfilled = "未填";
    public const string NoShift = "未分班";
    public const string ResultOk = "合格";
    public const string ResultNg = "不良";
    public const string StatusUnclosed = "未关闭";
    public const string StatusClosed = "已关闭";
    public const string StatusVoid = "已作废";
    public const string StatusClosedEn = "Closed";
    public const string StatusVoidEn = "Void";
    public const string NoCompareData = "对比";
    public const string NoDefectData = "缺陷";
    public const string NoQualityCompareData = "质量对比";
    public const string NoShiftQualityData = "班次质量";

    // ──────────── 概览 / 检验单 / NCR ────────────
    public const string OverviewLine = "检验 {0} 单（合格 {1}、不合格 {2}、待判定 {3}），检验合格率 {4:0.0%}；NCR {5} 单（未关闭 {6} 单，不良 {7} 件）。";
    public const string OverviewDisposition = "处置分布：{0}。";
    public const string OverviewTopDefects = "NCR 缺陷排行：{0}。";
    public const string OverviewCapability = "过程能力：{0} 组，{1}。";
    public const string OverviewTrend = "每日检验（合格/不合格）：{0}。";
    public const string OverviewSampleHint = "检验合格率分母为已判定检验单（{0} 单），NCR 件数为处置单数量之和，不等于产线实时不良件数。";

    public const string InspectionLine = "检验 {0}，{1:MM-dd HH:mm}，{2}，产品 {3}，批次 {4}，样本 {5} 件，{6}{7}。";
    public const string InspectionFailedItems = "，不合格项 {0}";
    public const string InspectionTotal = "共 {0} 条检验单，显示前 {1} 条。";
    public const string InspectionStatusOpen = "未关闭";
    public const string InspectionStatusClosed = "已关闭";
    public const string InspectionStatusVoid = "已作废";

    public const string NcrLine = "NCR {0}，{1:MM-dd HH:mm}，{2}，{3} 件，{4}，{5}，产品 {6}，批次 {7}，{8}{9}。";
    public const string NcrRootCause = "，原因 {0}";
    public const string NcrAction = "，措施 {0}";
    public const string NcrTotal = "共 {0} 条 NCR，显示前 {1} 条。";
    public const string SeverityCritical = "严重";
    public const string SeverityMajor = "一般";
    public const string SeverityMinor = "轻微";

    // ──────────── 统计口径 ────────────
    public const string RateLine = "{0}：不良率 {1:0.0%}（95% 区间 {2:0.0%}~{3:0.0%}），不良 {4} / 总 {5} 件";
    /// <summary>嵌入句子中的紧凑口径（用于假设与最优/最差对比）。</summary>
    public const string RateCompact = "{0}（不良率 {1:0.0%}，{2}/{3} 件）";
    public const string SmallSampleTag = "，样本不足";
    public const string SignificantTag = "，与整体差异显著";
    public const string DeltaUp = "上升 {0:0.00} 个百分点";
    public const string DeltaDown = "下降 {0:0.00} 个百分点";
    public const string DeltaFlat = "基本持平（{0:0.00} 个百分点）";
    public const string SignificantYes = "统计显著";
    public const string SignificantNo = "未达统计显著";
    public const string MixShiftWarning = "结构变化提醒：前后两段的产品/设备/班次构成差异 {0:0.0%}（总变差距离），可能存在辛普森悖论，需在同一产品/设备/班次内分层复核。";
    public const string SampleTooSmall = "样本量不足（{0} 件，阈值 {1} 件），比率波动可能来自随机误差。";

    // ──────────── 帕累托 / 趋势 ────────────
    public const string ParetoTitle = "缺陷帕累托（窗口增量口径，与复盘页同口径）";
    public const string ParetoRow = "{0}. {1} {2} 件（{3:0.0%}，累计 {4:0.0%}，{5} 类）";
    public const string ParetoNcr = "NCR 缺陷分布：{0}。";
    public const string ParetoAbcA = "A";
    public const string ParetoAbcB = "B";
    public const string ParetoAbcC = "C";
    public const string ParetoWindowNote = "缺陷快照为累计值，按同期同班次实例做窗口差分；NCR 数量为处置单数量之和，两者口径不同不直接相加。";

    public const string TrendTitle = "每日不良率趋势（产线合格/不良件数差分）";
    public const string TrendDay = "{0:MM-dd} {1:0.0%}（{2}/{3} 件）";
    public const string TrendDaySmall = "{0:MM-dd} 样本不足（{1} 件）";
    public const string TrendCompare = "前半段 {0:0.0%}（{1} 件）→ 后半段 {2:0.0%}（{3} 件），{4}（{5}）。{6}";
    public const string TrendInspection = "检验合格率趋势：{0}。";
    public const string TrendNcr = "NCR 每日新增：{0}。";
    public const string TrendNoProduction = "窗口内没有可用的产线生产日志，无法计算产线不良率；下方仅展示检验与 NCR 数据。";

    // ──────────── SPC / Cpk ────────────
    public const string SpcHeader = "SPC I-MR 控制图：{0} / {1}，样本 {2} 个，中心线 {3:0.###}{4}，UCL {5:0.###}，LCL {6:0.###}，移动极差均值 {7:0.###}。";
    public const string SpcViolationCount = "判异 {0} 处：{1}。";
    public const string SpcNoViolation = "未命中 Nelson 判异规则；仍须关注规格限与抽样代表性。";
    public const string SpcRule1 = "规则1 单点超出 3σ 控制限";
    public const string SpcRule2 = "规则2 连续 9 点落在中心线同侧";
    public const string SpcRule3 = "规则3 连续 6 点持续上升或下降";
    public const string SpcRule4 = "规则4 连续 3 点中 2 点超出同侧 2σ";
    public const string SpcSampleHint = "I-MR 控制限由移动极差估计，样本少于 20 个时控制限不稳定；{0}。";
    public const string SpcDegenerate = "样本值几乎无波动，移动极差接近 0，控制限会过窄，请核对采集精度。";
    public const string SpcOutOfSpec = "其中超规格 {0} 个（{1:0.0%}）。";
    public const string SpcAvailable = "可分析组合（设备 / 检验项 / 样本数 / 判异点）：{0}。";
    public const string SpcSpecify = "指定 device 与 item 可查看完整控制图与判异解释。";
    public const string SpcNoMeasurements = "窗口内没有可用于 SPC 的测量值（已排除作废检验单）。";

    public const string CpkHeader = "过程能力 {0} / {1}：样本 {2}，均值 {3:0.###}{4}，σ {5:0.###}，规格 {6}~{7}，Cp {8}，Cpk {9}，超差 {10} 个（约 {11} PPM）。";
    public const string CpkLevelGood = "能力充足（Cpk ≥ 1.33）";
    public const string CpkLevelWarning = "能力临界（1.00 ≤ Cpk < 1.33）";
    public const string CpkLevelLow = "能力不足（Cpk < 1.00）";
    public const string CpkNoLimits = "缺少规格上下限或样本标准差为 0，无法计算 Cp/Cpk。";
    public const string CpkNoData = "窗口内没有带测量值与规格限的检验项。";
    public const string CpkSpecUnset = "未设";

    // ──────────── 对比 / 追溯 ────────────
    public const string RecipeSection = "按设备当前配方分层（近似口径）";
    public const string ProductSection = "按产品编码分层（检验单 / NCR / 工单可追溯口径）";
    public const string RecipeOrigin = "产品编码来自检验单/NCR/工单，仅覆盖有质量记录的产量，不能与产线全部件数直接等同。";
    public const string ShiftSection = "按班次分层（生产日志班次快照）";
    public const string ShiftDefectSection = "缺陷快照按班次新增：{0}。";
    public const string CompareBest = "不良率最高：{0}；最低：{1}。";
    public const string CompareBalanced = "各组样本量与不良率如下：";

    public const string TraceHeader = "不良批次追溯：{0}";
    public const string TraceInspection = "检验单 {0}（{1:MM-dd HH:mm}）{2}，产品 {3}，批次 {4}，样本 {5} 件，{6}。";
    public const string TraceNcr = "NCR {0}（{1:MM-dd HH:mm}）{2}，{3} 件，原因 {4}，措施 {5}。";
    public const string TraceWorkOrder = "工单 {0}，{1}，产品 {2}，状态 {3}，合格 {4} / 不良 {5}。";
    public const string TraceSn = "条码 {0}（{1:MM-dd HH:mm}）{2}，{3}，结果 {4}。";
    public const string TraceAlarm = "同期报警 {0}（{1:MM-dd HH:mm}）{2}，{3}。";
    public const string TraceAlarmDirect = "直接关联报警 {0}（{1:MM-dd HH:mm}）{2}，{3}。";
    public const string TraceAlarmTimeRelated = "时间相关报警 {0}（{1:MM-dd HH:mm}）{2}，{3}。";
    public const string TraceMissingKeysHint = "提示：部分记录缺少关联键（{0}），已跳过无法精确关联的记录。";
    public const string TraceEmpty = "没有找到匹配的批次或 SN。";
    public const string TraceNeedKey = "追溯请至少提供 batch（批次号）、product（产品型号）、defect（缺陷名称）或 keyword（SN/单号）之一。";
    public const string TraceTimelineNote = "以上按时间排列的是关联事件，不代表已证实因果；请核对同批次物料、工艺参数与设备状态记录。";
    public const string TraceNoProduction = "产线明细不足，无法计算该批次对应的产线不良率。";

    // ──────────── 报警前后对比 ────────────
    public const string AlarmContrastTitle = "报警发生前后质量对比（同设备 ±{0} 分钟）";
    public const string AlarmContrastRow = "{0} {1:MM-dd HH:mm}「{2}」：前 {3:0.0%}（{4} 件）→ 后 {5:0.0%}（{6} 件），{7}（{8}）";
    public const string AlarmContrastNone = "窗口内没有可用于前后对比的报警与产量样本。";
    public const string AlarmContrastNote = "报警前后对比受开机过渡、换型、产品结构影响；仅作为现场核查线索，不直接判定报警导致不良。";

    // ──────────── 历史质量问题 / 综合诊断 ────────────
    public const string HistoryTitle = "相关历史质量问题（已记录原因的 NCR）";
    public const string HistoryRow = "{0}（{1:yyyy-MM-dd}）{2}，{3}，原因：{4}；措施：{5}。";
    public const string HistoryKnowledge = "知识库线索：{0}。";
    public const string HistoryNone = "窗口及此前记录中未检索到带原因分析的相关 NCR。";

    public const string DiagnosisTitle = "不良率升高综合排查（{0:yyyy-MM-dd} 至 {1:yyyy-MM-dd}）";
    public const string DiagnosisStep1 = "1. 近 {0} 天不良率趋势";
    public const string DiagnosisStep2 = "2. 不良类型排名";
    public const string DiagnosisStep3 = "3. 设备对比";
    public const string DiagnosisStep4 = "4. 配方 / 产品对比";
    public const string DiagnosisStep5 = "5. 班次对比";
    public const string DiagnosisStep6 = "6. 报警发生前后质量对比";
    public const string DiagnosisStep7 = "7. 相关历史质量问题";
    public const string DiagnosisStep8 = "8. 需要进一步验证的原因（假设，非结论）";
    public const string DiagnosisSampleSummary = "口径：产线不良率 = 不良件数 ÷（合格 + 不良），按班次实例窗口差分；窗口共 {0} 件，整体不良率 {1:0.0%}（95% 区间 {2:0.0%}~{3:0.0%}）。";
    public const string DiagnosisNoProduction = "口径：窗口内产线产量不足，以下以检验单与 NCR 为主，产线不良率相关步骤无法给出可靠结论。";
    public const string HypothesisTitleMix = "结构变化";
    public const string HypothesisTitleDevice = "设备集中";
    public const string HypothesisTitleShift = "班次差异";
    public const string HypothesisTitleRecipe = "配方/产品结构";
    public const string HypothesisTitleDefect = "缺陷集中";
    public const string HypothesisTitleAlarm = "报警关联";
    public const string HypothesisTitleRandom = "随机波动";
    public const string HypothesisTitleInsufficient = "证据不足";

    public const string HypothesisDevice = "设备集中假设：{0} 的不良率显著高于其余设备。";
    public const string HypothesisShift = "班次差异假设：{0} 不良率偏高且样本充足。";
    public const string HypothesisRecipe = "配方/产品结构假设：{0} 不良率偏高，或与前后段产品构成变化同时出现。";
    public const string HypothesisDefect = "缺陷集中假设：{0}占新增不良 {1:0.0%}。";
    public const string HypothesisAlarm = "报警关联假设：{0}";
    public const string HypothesisMix = "结构变化假设：前后段产品/设备/班次构成变化 {0:0.0%}，整体不良率升高可能来自产品 mix 变化而非单台劣化。";
    public const string HypothesisRandom = "随机波动假设：前后段差异未达统计显著（95% 水平），当前样本不足以确认不良率持续升高。";
    public const string HypothesisFallback = "证据不足假设：当前各维度差异均不显著或样本不足。";
    public const string VerifyDevice = "建议核对同产品同班次下该设备的夹具/模具/传感器与最近保养记录。";
    public const string VerifyShift = "建议核对人员排班、交接点检与班次工艺参数。";
    public const string VerifyRecipe = "建议核对配方下发记录、物料批次与来料检验。";
    public const string VerifyDefect = "建议优先对该缺陷做尺寸/外观复检与工艺窗口验证。";
    public const string VerifyAlarm = "建议调取该时段 PLC 报警前后参数曲线，排除停机重启过渡品混入。";
    public const string VerifyMix = "建议按同产品/同设备分层复算前后不良率。";
    public const string VerifyRandom = "建议继续按日累积样本并复核抽样口径。";
    public const string VerifyFallback = "建议补充同产品同设备的测量值（SPC/Cpk）与换型/保养/物料记录后再判断。";
    public const string HypothesisVerifyAction = "待验证清单：① 同产品+设备+班次分层复算前后不良率；② 核对近7天配方/参数下发与换型记录；③ 核对物料批次与来料检验；④ 检查设备保养、报警与停机重启过渡品处理；⑤ 对首要缺陷抽查测量值并做 SPC/Cpk 复核。";

    public static string FormatResult(string template, params object?[] args)
        => string.Format(System.Globalization.CultureInfo.InvariantCulture, template, args);

    public static string FormatSeverity(Kanban.Contracts.Enums.NonconformanceSeverity severity) => severity switch
    {
        Kanban.Contracts.Enums.NonconformanceSeverity.Critical => SeverityCritical,
        Kanban.Contracts.Enums.NonconformanceSeverity.Major => SeverityMajor,
        _ => SeverityMinor,
    };

    public static string FormatInspectionResult(Kanban.Contracts.Enums.QualityInspectionResult result) => result switch
    {
        Kanban.Contracts.Enums.QualityInspectionResult.Pass => "合格",
        Kanban.Contracts.Enums.QualityInspectionResult.Fail => "不合格",
        _ => "待判定",
    };

    public static string FormatInspectionStatus(Kanban.Contracts.Enums.QualityInspectionStatus status) => status switch
    {
        Kanban.Contracts.Enums.QualityInspectionStatus.Open => InspectionStatusOpen,
        Kanban.Contracts.Enums.QualityInspectionStatus.Closed => InspectionStatusClosed,
        _ => InspectionStatusVoid,
    };

    public static string FormatDisposition(Kanban.Contracts.Enums.NonconformanceDisposition disposition) => disposition switch
    {
        Kanban.Contracts.Enums.NonconformanceDisposition.Return => "退货",
        Kanban.Contracts.Enums.NonconformanceDisposition.Rework => "返工",
        Kanban.Contracts.Enums.NonconformanceDisposition.Scrap => "报废",
        Kanban.Contracts.Enums.NonconformanceDisposition.Concession => "让步接收",
        _ => "待定",
    };

    public static string FormatWorkOrderStatus(Kanban.Collector.Core.Entities.WorkOrderStatus status) => status switch
    {
        Kanban.Collector.Core.Entities.WorkOrderStatus.Pending => "待开始",
        Kanban.Collector.Core.Entities.WorkOrderStatus.Running => "进行中",
        Kanban.Collector.Core.Entities.WorkOrderStatus.Completed => "已完成",
        _ => "已中止",
    };

    public static string FormatDelta(double delta)
        => Math.Abs(delta) < 0.005
            ? FormatResult(DeltaFlat, Math.Abs(delta))
            : delta > 0
                ? FormatResult(DeltaUp, delta)
                : FormatResult(DeltaDown, Math.Abs(delta));
}
