using MainAPP.Services;

namespace MainAPP.Resources;

/// <summary>
/// AI 助手四层记忆（当前对话 / 短期记忆 / 用户记忆 / 设备记忆）的提示词、工具描述与结果文案。
/// Services 目录受本地化守卫扫描，中文统一放在这里，业务代码只引用常量与方法。
/// </summary>
public static class AssistantMemoryVocabulary
{
    // ── 工具标题 ──
    public const string TitleSaveMemory = "记住信息";
    public const string TitleFollowTopic = "持续关注";
    public const string TitleListMemories = "查看记忆";
    public const string TitleForgetMemory = "删除记忆";

    // ── 工具描述 ──
    public const string DescSaveMemory =
        "保存长期记忆：用户记忆（常用指标、偏好图表等，kind=user）或设备记忆（故障、维修及已确认知识，kind=device）。"
        + "当用户明确要求记住某条信息、表达长期偏好，或确认了设备故障/维修知识时调用。";

    public const string DescFollowTopic =
        "创建或更新短期关注任务：当用户要求持续关注某台设备的某个问题（例如“持续关注3号设备的夹具报警”）时调用。"
        + "任务按短期记忆保存，到期自动失效；之后用户问“昨天那个问题怎么样了”时，会按任务重新查询最新数据。";

    public const string DescListMemories = "列出已保存的用户记忆、设备记忆、短期记忆和关注任务。";
    public const string DescForgetMemory = "按编号删除一条记忆，或取消一个关注任务。";

    // ── 参数说明 ──
    public const string ParamKindDesc = "记忆类型：user（用户记忆：常用指标、偏好图表等）或 device（设备记忆：故障、维修、已确认知识等）；带 device 时可省略，默认 device。";
    public const string ParamListKindDesc = "可选筛选：user、device、short_term 或 all；留空列出全部。";
    public const string ParamContentDesc = "要记住的内容，简洁一句话。";
    public const string ParamDeviceOptionalDesc = "设备名；写“这台”表示当前选中的设备。";
    public const string ParamDeviceRequiredDesc = "要关注的设备名；写“这台”表示当前选中的设备。";
    public const string ParamTopicDesc = "可选主题，例如“夹具报警”“换型后不良”。";
    public const string ParamMetricDesc = "可选：用户常用指标，例如 OEE、良品率、产量、报警时长。";
    public const string ParamChartTypeDesc = "可选：用户偏好的图表类型，line（折线图）、bar（柱状图）、pie（饼图）。";
    public const string ParamWatchTopicDesc = "要持续关注的问题或主题，例如“夹具报警”“停机”“OEE 下降”。";
    public const string ParamWatchToolDesc = "可选：重新查询用的工具名，例如 list_alarms、query_oee、query_downtime、query_output、list_defects、list_runtime；留空按主题自动选择。";
    public const string ParamWatchArgsDesc = "可选：重新查询用的工具参数 JSON，例如 {\"period\":\"近7天\",\"device\":\"3号设备\"}；留空按设备与主题自动生成。";
    public const string ParamIdDesc = "记忆编号，例如 M0001。";

    // ── 设备别名 ──
    public static readonly string[] DeviceThisAliases = ["这台", "当前设备", "选中设备", "this device", "selected device"];
    public static readonly string[] PlantAliases = ["全厂", "whole plant"];

    // ── 记忆类型标签与解析别名 ──
    public const string LabelShortTerm = "短期记忆";
    public const string LabelUser = "用户记忆";
    public const string LabelDevice = "设备记忆";
    public const string LabelWatch = "关注任务";

    public static readonly (string Alias, string Kind)[] KindAliases =
    [
        ("user", AssistantMemoryKind.User),
        ("用户", AssistantMemoryKind.User),
        ("用户记忆", AssistantMemoryKind.User),
        ("偏好", AssistantMemoryKind.User),
        ("preference", AssistantMemoryKind.User),
        ("device", AssistantMemoryKind.Device),
        ("设备", AssistantMemoryKind.Device),
        ("设备记忆", AssistantMemoryKind.Device),
        ("knowledge", AssistantMemoryKind.Device),
        ("知识", AssistantMemoryKind.Device),
        ("short_term", AssistantMemoryKind.ShortTerm),
        ("short", AssistantMemoryKind.ShortTerm),
        ("短期", AssistantMemoryKind.ShortTerm),
        ("短期记忆", AssistantMemoryKind.ShortTerm),
    ];

    public static string KindLabel(string kind, bool watch)
        => watch ? LabelWatch
        : kind switch
        {
            AssistantMemoryKind.User => LabelUser,
            AssistantMemoryKind.Device => LabelDevice,
            _ => LabelShortTerm,
        };

    // ── 自动生成的短期记忆主题 ──
    public const string TopicRecentDevice = "最近关注设备";
    public const string TopicAnalysisTask = "最近分析任务";

    // ── 图表类型别名与显示名 ──
    public static readonly (string Alias, string Code)[] ChartTypeAliases =
    [
        ("line", "line"),
        ("折线图", "line"),
        ("折线", "line"),
        ("line chart", "line"),
        ("bar", "bar"),
        ("柱状图", "bar"),
        ("柱状", "bar"),
        ("bar chart", "bar"),
        ("pie", "pie"),
        ("饼图", "pie"),
        ("饼状图", "pie"),
        ("pie chart", "pie"),
    ];

    public static string ChartTypeName(string code)
        => code switch
        {
            "line" => "折线图",
            "bar" => "柱状图",
            "pie" => "饼图",
            _ => code,
        };

    // ── 关注任务主题 → 默认查询工具 ──
    public const string DefaultWatchTool = "list_alarms";
    public const string WatchDefaultPeriod = "近7天";

    public static readonly (string Tool, string[] Keywords)[] WatchTopicRules =
    [
        ("query_oee", ["OEE", "oee", "综合效率"]),
        ("query_downtime", ["停机", "停线", "downtime"]),
        ("list_defects", ["缺陷", "不良", "defect"]),
        ("query_output", ["产量", "产出", "合格率", "良品率", "output"]),
        ("list_work_orders", ["工单", "order"]),
        ("list_runtime", ["运行状态", "当前状态", "班次", "runtime"]),
        ("list_status", ["状态", "status"]),
        ("list_alarms", ["报警", "告警", "alarm"]),
    ];

    // ── 追问/回顾提示词：用户这样问时优先匹配关注任务并重新查询 ──
    public static readonly string[] FollowUpHints =
    [
        "那个问题", "怎么样", "如何了", "进展", "后续", "上次", "昨天", "之前", "关注", "跟进", "最新", "情况",
    ];

    // ── 结果文案 ──
    public const string MemoryNotConfigured = "记忆服务没有配置。";
    public const string MemorySaveFailed = "记忆保存失败。";
    public const string ContentRequired = "请提供要记住的内容。";
    public const string KindInvalid = "记忆类型只能是 user 或 device（也可用 short_term 保存短期记忆）。";
    public const string WatchDeviceRequired = "请提供要关注的设备名。";
    public const string WatchTopicRequired = "请提供要持续关注的问题或主题。";
    public const string ForgetIdRequired = "请提供要删除的记忆编号。";
    public const string NoMemories = "还没有保存的记忆。";
    public const string WatchQueryFailed = "关注任务这次没有查到最新数据。";

    public const string ActionLabelMaintenanceOrder = "维修工单";
    public const string ActionLabelMaintenanceNote = "维修备注";
    public const string ActionLabelQualityInvestigation = "质量调查";

    public static string Saved(string label, string id, string summary)
        => $"已保存{label}（编号 {id}）：{summary}。";

    public static string WatchSaved(string id, string device, string topic, DateTime expires, string tool)
        => $"已保存关注任务（编号 {id}）：关注 {device} 的 {topic}，有效期至 {expires:yyyy-MM-dd HH:mm}；"
           + $"后续查询进展时必须重新调用 {tool} 获取最新数据，不能直接引用旧结果。";

    public static string Deleted(string id) => $"已删除记忆 {id}。";

    public static string NotFound(string id) => $"没有找到编号为 {id} 的记忆。";

    public static string ListItem(string id, string label, string device, string content, string extra)
        => extra.Length == 0
            ? $"{id} [{label}] {device}{content}"
            : $"{id} [{label}] {device}{content}（{extra}）";

    public static string Summary(string device, string content)
        => device.Length == 0 ? content : $"{device}：{content}";

    public const string ListSeparator = "，";
    public const string GenericDevice = "通用设备";
    public const string LongTermValid = "长期有效";

    public static string UserMetricText(string metric) => $"常用指标：{metric}";

    public static string UserChartText(string code) => $"偏好图表：{ChartTypeName(code)}";

    public static string ObservedText(DateTime observed) => $"查询时间 {observed:yyyy-MM-dd HH:mm}";

    public static string LastUsedText(DateTime used) => $"最近重查 {used:yyyy-MM-dd HH:mm}";

    public static string SummaryWithTopic(string topic, string content) => $"{topic}：{content}";

    public static string ActionMemoryContent(string label, string message) => $"{label}：{message}";

    public static string ExpiryText(DateTime expires) => $"有效期至 {expires:yyyy-MM-dd HH:mm}";

    public static string QueryToolText(string tool) => $"查询工具 {tool}";

    // ── 提示词（发给模型的记忆块）──
    public const string PromptHeader = "【记忆（仅作线索，不是当前结论；实时状态、当前报警、当前班次、工单进度和最新数据必须重新调用工具查询，不得直接引用旧回答或记忆里的旧值）】";
    public const string PromptWatchHeader = "【关注任务（短期记忆，到期作废；用户询问进展时必须重新调用查询工具获取最新数据，不能沿用旧结果）】";
    public const string PromptShortHeader = "【短期记忆（最近关注的设备与分析任务）】";
    public const string PromptUserHeader = "【用户记忆】";
    public const string PromptDeviceHeader = "【设备记忆（仅作参考，需结合最新数据核实）】";

    public static string WatchLine(string id, string device, string topic, DateTime created, DateTime expires)
        => $"- {id} {device} {topic}（关注于 {created:yyyy-MM-dd HH:mm}，有效期至 {expires:yyyy-MM-dd HH:mm}）";

    public static string ShortLine(string label, string device, string content, DateTime updated, DateTime expires)
        => $"- [{label}] {device}{content}（{updated:yyyy-MM-dd HH:mm}，有效期至 {expires:yyyy-MM-dd HH:mm}）";

    public static string UserLine(string content) => $"- {content}";

    public static string DeviceLine(string device, string content, DateTime updated)
        => $"- {device}：{content}（记录于 {updated:yyyy-MM-dd HH:mm}）";

    // ── 关注任务自动重查块 ──
    public static string WatchResultHeader(DateTime now, DateTime validUntil)
        => $"【关注任务最新查询（查询时间 {now:yyyy-MM-dd HH:mm:ss}；有效期至 {validUntil:yyyy-MM-dd HH:mm:ss}；实时状态只代表查询时刻）】";

    public static string WatchResultTaskLine(string id, string device, string topic, DateTime created, DateTime updated)
        => $"关注任务 {id}：{device} {topic}（关注于 {created:yyyy-MM-dd HH:mm}，最近更新 {updated:yyyy-MM-dd HH:mm}）";

    public static string WatchResultTimeLine(DateTime now, DateTime validUntil)
        => $"最新查询时间：{now:yyyy-MM-dd HH:mm:ss}；有效期至：{validUntil:yyyy-MM-dd HH:mm:ss}";

    public const string WatchResultLead = "最新查询结果（以此为准，历史记忆中的旧结论已过期）：";
    public const string WatchQueryFailedLine = "最新查询结果：查询失败，未取得最新数据，请提示用户稍后重试，不得引用旧结论。";

    // ── 工具结果时效前缀 ──
    public const string FreshRealtime = "[查询时间 {0:yyyy-MM-dd HH:mm:ss}；数据时效：实时状态，仅查询时刻有效，再次引用必须重新查询；有效期至 {1:yyyy-MM-dd HH:mm:ss}]";
    public const string FreshMixed = "[查询时间 {0:yyyy-MM-dd HH:mm:ss}；数据时效：同时包含当前实时状态与截至查询时间的历史记录，实时部分仅查询时刻有效，再次引用必须重新查询；有效期至 {1:yyyy-MM-dd HH:mm:ss}]";
    public const string FreshHistory = "[查询时间 {0:yyyy-MM-dd HH:mm:ss}；数据时效：历史数据（截至查询时间已入库的记录），有效期至 {1:yyyy-MM-dd HH:mm:ss}，过期需重新查询]";
}
