namespace MainAPP.Resources;

/// <summary>
/// P1-07 模型调用速度与成本相关文案与关键词。
/// 中文文案集中放在 Resources，避免进入 Services / ViewModels 触发硬编码中文守卫。
/// </summary>
public static class AssistantRoutingVocabulary
{
    // ──────────── 意图关键词 ────────────

    public static readonly string[] MemoryKeywords =
        ["记住", "关注", "持续关注", "忘记", "记忆", "偏好", "remember", "follow"];

    public static readonly string[] ReportKeywords =
        ["报告", "改善", "总结", "汇报", "评估报告", "方案", "建议", "report", "improvement"];

    public static readonly string[] RootCauseKeywords =
        ["为什么", "原因", "根因", "排查", "诊断", "怎么导致", "为何", "why", "root cause"];

    public static readonly string[] AnalysisKeywords =
        ["分析", "统计", "趋势", "对比", "比较", "评估", "研究", "analyze", "analysis"];

    public static readonly string[] FaultKeywords =
        ["故障", "异常", "维修", "报修", "损坏", "fault", "failure", "breakdown"];

    public static readonly string[] ComparisonKeywords =
        ["对比", "比较", "环比", "同比", "趋势", "变化", "排名", "占比", "最低", "最高", "哪台", "分布", "compare", "trend"];

    public static readonly string[] OeeKeywords =
        ["OEE", "综合效率", "设备综合效率", "整体设备效率", "overall equipment"];

    public static readonly string[] ProductionKeywords =
        ["产量", "合格率", "良品率", "多少件", "几件", "件数", "生产情况", "出来高", "生産", "production", "output", "pieces", "qualidade"];

    public static readonly string[] StatusKeywords =
        ["设备状态", "当前状态", "当前设备", "现在状态", "运行状态", "状态怎么样", "什么状态", "现在怎么样", "运行情况", "设备怎么样", "this device", "device status"];

    public static readonly string[] AlarmKeywords =
        ["报警", "告警", "alarm"];

    public static readonly string[] WorkOrderKeywords =
        ["工单", "订单", "排产", "work order", "order"];

    public static readonly string[] QualityKeywords =
        ["缺陷", "不良", "质量", "defect", "quality"];

    public static readonly string[] WebKeywords =
        ["联网", "搜索", "网页", "新闻", "标准", "规范", "百科", "web", "search", "google", "http"];

    public static readonly string[] ActionKeywords =
        ["创建维修", "创建工单", "新建工单", "提交", "添加备注", "保存分析", "生成维修", "派工"];

    public static readonly string[] LongHistoryKeywords =
        ["过去30天", "近30天", "30天", "过去", "最近", "近7天", "近一周", "近一月", "本月", "上月", "跨月", "季度", "全年", "去年", "历史", "逐日", "过去一年", "past 30", "last 30"];

    /// <summary>跨周/跨月/跨季甚至更长的历史范围，需要更多工具轮次逐步取数。</summary>
    public static readonly string[] VeryLongHistoryKeywords =
        ["过去30天", "近30天", "30天", "三个月", "3个月", "个月", "跨月", "季度", "半年", "全年", "去年", "逐日", "历史", "过去一年", "过去", "past 30", "last 30"];

    // ──────────── 运行文案（经 Vocabulary 间接引用，守卫不扫描注释/资源文件） ────────────

    public static string DuplicateToolCall(string tool)
        => string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.AssistantQ_DuplicateToolCall, tool);

    public static string RequestTimeout(int seconds)
        => string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.AssistantQ_RequestTimeout,
            seconds > 0 ? seconds : 1);
}
