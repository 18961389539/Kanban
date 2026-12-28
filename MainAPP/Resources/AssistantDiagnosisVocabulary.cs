using MainAPP.Services;

namespace MainAPP.Resources;

/// <summary>
/// AI 报警根因分析的显示文案与诊断文案。
/// Services 目录受本地化守卫扫描，中文统一放在这里，业务代码只引用常量与方法。
/// </summary>
public static class AssistantDiagnosisVocabulary
{
    // ── 工具与参数 ──
    public const string ToolTitleDiagnosis = "报警根因";
    public const string ToolDescDiagnosis = "分析报警事件的根因：把同一故障产生的连续报警归组，识别首发报警，输出事件时间轴，并结合历史共现、条件概率、相似序列、设备关联和维修反馈给出带证据的候选原因，区分已确认原因和推测原因；证据不足时明确返回无法确定。";
    public const string ToolTitleFeedback = "提交根因反馈";
    public const string ToolDescFeedback = "维修人员确认真实故障原因后调用，记录到根因反馈库；后续相似报警事件的诊断会把该原因作为已确认原因引用。";
    public const string ParamPeriodDesc = "时间范围，例如今天、昨天、当前班次、近7天；留空看最近 24 小时内的报警事件。";
    public const string ParamDeviceDesc = "设备名；这台表示当前选中的设备。";
    public const string ParamCauseDesc = "维修人员确认的真实故障原因。";
    public const string ParamIncidentDesc = "报警事件编号（来自报警根因分析结果），可留空。";
    public const string ParamNotesDesc = "补充说明，可留空。";

    // ── 根因反馈工具消息 ──
    public const string FeedbackCauseRequired = "请填写真实故障原因。";
    public const string FeedbackCauseTooLong = "故障原因不能超过 {0} 个字符。";
    public const string FeedbackNotesTooLong = "补充说明不能超过 {0} 个字符。";
    public const string FeedbackNotConfigured = "根因反馈库没有配置。";
    public const string FeedbackSaved = "已记录根因反馈 {0}：设备 {1}，真实原因：{2}。";
    public const string FeedbackDuplicate = "这条根因反馈已经记录过（{0}），未重复保存。";
    public const string FeedbackTitle = "提交根因反馈";
    public const string FeedbackSummary = "记录设备 {0} 的真实故障原因：{1}";
    public const string FieldFeedbackId = "反馈编号";
    public const string FieldDevice = "设备";
    public const string FieldIncident = "报警事件";
    public const string FieldConfirmedCause = "真实原因";
    public const string FieldNotes = "补充说明";
    public const string FieldSignature = "报警序列";
    public const string FieldNone = "无";
    public const string FeedbackTargetMissing = "没有找到对应的报警事件。";

    // ── 状态与结论 ──
    public static string CauseConfirmed => Strings.AssistantDiag_CauseConfirmed;
    public static string CauseSuspected => Strings.AssistantDiag_CauseSuspected;
    public const string ConclusionNoIncident = "所选时间范围内没有报警事件。";
    public const string ConclusionInsufficient = "证据不足，无法确定根本原因。";
    public const string ConclusionInsufficientDetail = "证据不足，无法确定根本原因（共 {0} 条报警，历史相似事件 {1} 次，维修反馈 {2} 条）。";
    public const string ConclusionSuspected = "当前证据支持优先排查{0}；实际原因仍需现场确认。";
    public const string ConclusionConfirmed = "维修反馈已确认根本原因为{0}。";
    public const string DeviceNotFound = "没有名为 {0} 的设备。";

    public static string CauseStatusName(CauseStatus status)
        => status == CauseStatus.Confirmed ? CauseConfirmed : CauseSuspected;

    // ── 证据类型 ──
    public const string EvidenceKindFirstOut = "首发报警";
    public const string EvidenceKindTimeOrder = "时间顺序";
    public const string EvidenceKindCoOccurrence = "历史共现";
    public const string EvidenceKindConditional = "条件概率";
    public const string EvidenceKindSequence = "相似序列";
    public const string EvidenceKindFeedback = "维修反馈";
    public const string EvidenceKindTopology = "设备关联";

    public static string EvidenceKindName(DiagnosisEvidenceKind kind) => kind switch
    {
        DiagnosisEvidenceKind.FirstOut => EvidenceKindFirstOut,
        DiagnosisEvidenceKind.TimeOrder => EvidenceKindTimeOrder,
        DiagnosisEvidenceKind.CoOccurrence => EvidenceKindCoOccurrence,
        DiagnosisEvidenceKind.ConditionalProbability => EvidenceKindConditional,
        DiagnosisEvidenceKind.Sequence => EvidenceKindSequence,
        DiagnosisEvidenceKind.Feedback => EvidenceKindFeedback,
        DiagnosisEvidenceKind.Topology => EvidenceKindTopology,
        _ => EvidenceKindFirstOut,
    };

    // ── 证据描述模板 ──
    public const string EvidenceFirstOut = "首发报警「{0}」最早发生（{1:HH:mm:ss}）{2}。";
    public const string EvidenceFirstOutTailSubsequent = "，比后续报警早 {0:0.#} 秒";
    public const string EvidenceFirstOutTailSingle = "，无后续报警";
    public const string EvidenceTimeOrder = "「{0}」在首发报警后 {1:0.#} 秒发生（{2:HH:mm:ss}）。";
    public const string EvidenceCoOccurrence = "历史共现：「{0}」与「{1}」在 {2} 次事件中同时出现（共 {3} 次含「{0}」）。";
    public const string EvidenceConditional = "条件概率：历史上 {0} 次含「{1}」的事件中，{2} 次随后出现「{3}」（P={4:0%}，提升度 {5:0.0}）。";
    public const string EvidenceSequence = "历史相似报警序列 {0} 次，最高相似度 {1:0%}（最近一次 {2:yyyy-MM-dd HH:mm}）。";
    public const string EvidenceFeedback = "维修反馈：{0} 于 {1:yyyy-MM-dd HH:mm} 确认真实原因为「{2}」{3}。";
    public const string EvidenceFeedbackNotes = "（备注：{0}）";
    public const string EvidenceFeedbackRelated = "历史反馈：同一首发报警「{0}」曾于 {1:yyyy-MM-dd} 由 {2} 确认真实原因为「{3}」。";
    public const string EvidenceTopology = "设备关联：同时间窗内设备 {0} 更早出现报警「{1}」（早 {2:0.#} 秒），可能存在上下游影响。";
    public const string EvidenceSourceAlarm = "alarm_events";
    public const string EvidenceSourceStatus = "status_transitions";
    public const string EvidenceSourceFeedback = "diagnosis_feedback";
    public const string EvidenceSourceHistory = "alarm_events_history";

    // ── 候选原因名称与建议排查 ──
    public const string CausePressureLow = "气压不足（气源或气路异常）";
    public static readonly string[] ChecksPressureLow =
    [
        "优先检查气源压力与供气管路是否正常",
        "检查减压阀、压力开关设定和过滤杯",
        "检查气缸、接头和气管是否漏气",
    ];

    public const string CauseFixture = "夹具动作异常（气路或机械卡滞）";
    public static readonly string[] ChecksFixture =
    [
        "检查夹具气路压力与电磁阀动作",
        "检查夹具机械导向、限位和到位反馈",
    ];

    public const string CauseSensor = "工件定位或检测传感器异常";
    public static readonly string[] ChecksSensor =
    [
        "检查到位传感器与检测开关信号",
        "检查工件定位工装是否偏移或有异物",
    ];

    public const string CauseTimeout = "动作超时（机械卡滞或联锁条件未满足）";
    public static readonly string[] ChecksTimeout =
    [
        "检查动作机构是否卡滞或负载过大",
        "检查动作允许的联锁条件是否满足",
    ];

    public const string CauseSafety = "安全回路或急停被触发";
    public static readonly string[] ChecksSafety =
    [
        "检查急停按钮、安全门和安全光栅状态",
        "检查安全继电器回路与复位条件",
    ];

    public const string CauseTemperature = "温度异常（加热或冷却回路）";
    public static readonly string[] ChecksTemperature =
    [
        "检查温控表设定与温度传感器读数",
        "检查加热/冷却回路与冷却水流量",
    ];

    public const string CauseMaterial = "物料供应不足";
    public static readonly string[] ChecksMaterial =
    [
        "检查料仓料位与上料机构",
        "检查送料路径是否堵塞",
    ];

    public const string CauseCommunication = "通信链路异常";
    public static readonly string[] ChecksCommunication =
    [
        "检查设备网络与通信线缆连接",
        "检查 PLC 通信参数和远程 IO 状态",
    ];

    public const string CauseOverload = "驱动或电机过载";
    public static readonly string[] ChecksOverload =
    [
        "检查电机/伺服驱动器报警代码与负载",
        "检查传动机构是否卡滞或阻力异常",
    ];

    public const string CauseVacuum = "真空吸附不足";
    public static readonly string[] ChecksVacuum =
    [
        "检查真空发生器与吸盘是否漏气",
        "检查真空压力开关设定与过滤芯",
    ];

    public const string CauseLubrication = "润滑或液压系统异常";
    public static readonly string[] ChecksLubrication =
    [
        "检查油位、油压与润滑泵工作状态",
        "检查液压管路是否泄漏",
    ];

    public const string CauseVision = "扫码或视觉识别异常";
    public static readonly string[] ChecksVision =
    [
        "检查镜头清洁度、光源和焦距",
        "检查条码/工件位置与识别参数",
    ];

    public const string CausePlc = "PLC 或控制系统异常";
    public static readonly string[] ChecksPlc =
    [
        "检查 PLC 运行状态与故障代码",
        "检查控制柜供电与后备电池",
    ];

    public const string CauseCycleStop = "自动循环停止（联锁条件未满足）";
    public static readonly string[] ChecksCycleStop =
    [
        "检查循环启动条件与联锁信号",
        "检查启动按钮与复位回路",
    ];

    public const string FallbackCause = "「{0}」所指向的故障（需现场确认）";
    public static readonly string[] DefaultChecks =
    [
        "查看报警前后的设备状态与动作顺序",
        "检查相关传感器、执行机构与联锁条件",
        "查看历史相似报警的处理记录",
    ];

    /// <summary>报警名称关键词到候选根因的映射。顺序敏感：更具体的关键词排在前面。</summary>
    public static readonly (string[] Keywords, string Cause, string[] Checks)[] CausePatterns =
    [
        (["气压", "气源", "压力低", "供气", "压缩空气"], CausePressureLow, ChecksPressureLow),
        (["夹具", "夹爪", "夹紧"], CauseFixture, ChecksFixture),
        (["工件未到位", "未到位", "到位", "定位", "传感器", "光电", "接近开关"], CauseSensor, ChecksSensor),
        (["急停", "安全门", "安全回路", "安全光栅"], CauseSafety, ChecksSafety),
        (["温度", "过热", "超温", "低温"], CauseTemperature, ChecksTemperature),
        (["缺料", "料位", "料空", "物料", "缺件"], CauseMaterial, ChecksMaterial),
        (["通信", "通讯", "离线", "连接", "网络", "断线"], CauseCommunication, ChecksCommunication),
        (["过载", "电机", "伺服", "驱动", "变频", "马达"], CauseOverload, ChecksOverload),
        (["真空", "吸盘", "吸附"], CauseVacuum, ChecksVacuum),
        (["润滑", "油压", "油位", "液压"], CauseLubrication, ChecksLubrication),
        (["扫码", "读码", "识别", "相机", "视觉"], CauseVision, ChecksVision),
        (["PLC", "程序", "电池"], CausePlc, ChecksPlc),
        (["循环停止", "自动停止", "停止"], CauseCycleStop, ChecksCycleStop),
        (["等待超时", "动作超时", "超时"], CauseTimeout, ChecksTimeout),
    ];

    /// <summary>后果性报警关键词：通常由前面的报警引发，作为后续报警时不再单独提出根因。</summary>
    public static readonly string[] ConsequenceKeywords =
    [
        "等待超时", "循环停止", "自动停止", "暂停", "机器人等待",
    ];

    public static string FallbackCauseName(string alarmName) => string.Format(FallbackCause, alarmName);

    // ── 报告文本 ──
    public const string HeaderLine = "报警事件：{0}，{1:yyyy-MM-dd HH:mm:ss} 至 {2:HH:mm:ss}，共 {3} 条报警，事件编号 {4}。";
    public const string FirstOutLine = "首发报警：{0:HH:mm:ss} {1}（最早发生，后续报警 {2} 条）。";
    public const string TimelineHeader = "事件时间轴：";
    public const string CandidatesHeader = "候选原因：";
    public const string EvidencePrefix = "  证据：";
    public const string ChecksPrefix = "  建议排查：";
    public const string ConclusionPrefix = "结论：";
    public const string TimelineAlarmFirst = "{0:HH:mm:ss} 报警 {1}（首发）";
    public const string TimelineAlarm = "{0:HH:mm:ss} 报警 {1}（+{2:0.#}秒）";
    public const string TimelineRecovery = "{0:HH:mm:ss} 恢复 {1}";
    public const string TimelineStatus = "{0:HH:mm:ss} 状态 {1}";
    public const string StatusTransitionFormat = "{0}→{1}";
    public const string CandidateLine = "{0}. {1}｜{2}｜置信度 {3:0%}";
    public const string TimelineMore = "…… 还有 {0} 条时间轴记录。";
    public const string CandidatesMore = "…… 还有 {0} 个候选原因未列出。";

    public static string StateName(int statusWord) => statusWord switch
    {
        0 => "离线",
        1 => "运行",
        2 => "报警",
        3 => "待机",
        _ => "未知",
    };

    public static string FormatStatusTransition(int previous, int current)
        => string.Format(StatusTransitionFormat, StateName(previous), StateName(current));

    public static string FormatTimelineItem(DiagnosisTimelineItem item) => item.Kind switch
    {
        DiagnosisTimelineKind.Alarm when item.IsFirstOut => string.Format(TimelineAlarmFirst, item.Time, item.Label),
        DiagnosisTimelineKind.Alarm => string.Format(TimelineAlarm, item.Time, item.Label, item.OffsetSeconds),
        DiagnosisTimelineKind.Recovery => string.Format(TimelineRecovery, item.Time, item.Label),
        _ => string.Format(TimelineStatus, item.Time, item.Detail),
    };

    public static string FormatEvidence(DiagnosisEvidence evidence)
        => string.Format("[{0}] {1}", EvidenceKindName(evidence.Kind), evidence.Description);

    public static string FormatCauseLine(int index, CandidateCause cause)
        => string.Format(CandidateLine, index, cause.Name, CauseStatusName(cause.Status), cause.Confidence);

    public static string FormatReport(DiagnosisReport report)
    {
        if (report.Incident == null)
            return string.IsNullOrEmpty(report.ConclusionText) ? ConclusionNoIncident : report.ConclusionText;

        var incident = report.Incident;
        var lines = new List<string>
        {
            string.Format(HeaderLine, incident.DeviceName, incident.StartTime, incident.EndTime, incident.AlarmCount, incident.Id),
            string.Format(FirstOutLine, incident.FirstOutTime, incident.FirstOutAlarmName, Math.Max(0, incident.AlarmCount - 1)),
            TimelineHeader,
        };
        foreach (var item in report.Timeline)
            lines.Add(FormatTimelineItem(item));

        if (report.Candidates.Count == 0)
        {
            lines.Add(ConclusionPrefix + report.ConclusionText);
            return string.Join("\n", lines);
        }

        lines.Add(CandidatesHeader);
        var index = 1;
        foreach (var candidate in report.Candidates)
        {
            lines.Add(FormatCauseLine(index++, candidate));
            foreach (var evidence in candidate.Evidence)
                lines.Add(EvidencePrefix + FormatEvidence(evidence));
            if (candidate.RecommendedChecks.Count > 0)
                lines.Add(ChecksPrefix + string.Join("；", candidate.RecommendedChecks));
        }

        lines.Add(ConclusionPrefix + report.ConclusionText);
        return string.Join("\n", lines);
    }
}
