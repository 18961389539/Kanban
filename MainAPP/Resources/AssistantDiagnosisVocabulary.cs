using MainAPP.Services;

namespace MainAPP.Resources;

/// <summary>
/// AI 报警根因分析的显示文案与诊断文案。
/// 文案统一维护在 Localization.csv（AssistantDiag_*），本类只提供强类型访问入口与关键词匹配规则。
/// </summary>
public static class AssistantDiagnosisVocabulary
{
    // ── 工具与参数 ──
    public static string ToolTitleDiagnosis => Strings.AssistantDiag_ToolTitleDiagnosis;
    public static string ToolDescDiagnosis => Strings.AssistantDiag_ToolDescDiagnosis;
    public static string ToolTitleFeedback => Strings.AssistantDiag_ToolTitleFeedback;
    public static string ToolDescFeedback => Strings.AssistantDiag_ToolDescFeedback;
    public static string ParamPeriodDesc => Strings.AssistantDiag_ParamPeriodDesc;
    public static string ParamDeviceDesc => Strings.AssistantDiag_ParamDeviceDesc;
    public static string ParamCauseDesc => Strings.AssistantDiag_ParamCauseDesc;
    public static string ParamIncidentDesc => Strings.AssistantDiag_ParamIncidentDesc;
    public static string ParamNotesDesc => Strings.AssistantDiag_ParamNotesDesc;

    // ── 根因反馈工具消息 ──
    public static string FeedbackCauseRequired => Strings.AssistantDiag_FeedbackCauseRequired;
    public static string FeedbackCauseTooLong => Strings.AssistantDiag_FeedbackCauseTooLong;
    public static string FeedbackNotesTooLong => Strings.AssistantDiag_FeedbackNotesTooLong;
    public static string FeedbackNotConfigured => Strings.AssistantDiag_FeedbackNotConfigured;
    public static string FeedbackSaved => Strings.AssistantDiag_FeedbackSaved;
    public static string FeedbackDuplicate => Strings.AssistantDiag_FeedbackDuplicate;
    public static string FeedbackTitle => ToolTitleFeedback;
    public static string FeedbackSummary => Strings.AssistantDiag_FeedbackSummary;
    public static string FieldFeedbackId => Strings.AssistantDiag_FieldFeedbackId;
    public static string FieldDevice => Strings.AssistantDiag_FieldDevice;
    public static string FieldIncident => Strings.AssistantDiag_FieldIncident;
    public static string FieldConfirmedCause => Strings.AssistantDiag_FieldConfirmedCause;
    public static string FieldNotes => Strings.AssistantDiag_FieldNotes;
    public static string FieldSignature => Strings.AssistantDiag_FieldSignature;
    public static string FieldNone => Strings.AssistantDiag_FieldNone;
    public static string FeedbackTargetMissing => Strings.AssistantDiag_FeedbackTargetMissing;

    // ── 状态与结论 ──
    public static string CauseConfirmed => Strings.AssistantDiag_CauseConfirmed;
    public static string CauseSuspected => Strings.AssistantDiag_CauseSuspected;
    public static string ConclusionNoIncident => Strings.AssistantDiag_ConclusionNoIncident;
    public static string ConclusionInsufficient => Strings.AssistantDiag_ConclusionInsufficient;
    public static string ConclusionInsufficientDetail => Strings.AssistantDiag_ConclusionInsufficientDetail;
    public static string ConclusionSuspected => Strings.AssistantDiag_ConclusionSuspected;
    public static string ConclusionConfirmed => Strings.AssistantDiag_ConclusionConfirmed;
    public static string DeviceNotFound => Strings.AssistantDiag_DeviceNotFound;

    public static string CauseStatusName(CauseStatus status) => status switch
    {
        CauseStatus.Confirmed => CauseConfirmed,
        CauseStatus.HighlyCorrelated => "高度相关",
        CauseStatus.InsufficientData => "数据不足",
        _ => CauseSuspected,
    };

    public static string DiagnosisLevelName(DiagnosisLevel level) => level switch
    {
        DiagnosisLevel.Confirmed => "已确认",
        DiagnosisLevel.HighlyCorrelated => "高度相关",
        DiagnosisLevel.Suspected => "疑似原因",
        _ => "数据不足",
    };

    // ── 证据类型 ──
    public static string EvidenceKindFirstOut => Strings.AssistantDiag_EvidenceKindFirstOut;
    public static string EvidenceKindTimeOrder => Strings.AssistantDiag_EvidenceKindTimeOrder;
    public static string EvidenceKindCoOccurrence => Strings.AssistantDiag_EvidenceKindCoOccurrence;
    public static string EvidenceKindConditional => Strings.AssistantDiag_EvidenceKindConditional;
    public static string EvidenceKindSequence => Strings.AssistantDiag_EvidenceKindSequence;
    public static string EvidenceKindFeedback => Strings.AssistantDiag_EvidenceKindFeedback;
    public static string EvidenceKindTopology => Strings.AssistantDiag_EvidenceKindTopology;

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
    public static string EvidenceFirstOut => Strings.AssistantDiag_EvidenceFirstOut;
    public static string EvidenceFirstOutTailSubsequent => Strings.AssistantDiag_EvidenceFirstOutTailSubsequent;
    public static string EvidenceFirstOutTailSingle => Strings.AssistantDiag_EvidenceFirstOutTailSingle;
    public static string EvidenceTimeOrder => Strings.AssistantDiag_EvidenceTimeOrder;
    public static string EvidenceCoOccurrence => Strings.AssistantDiag_EvidenceCoOccurrence;
    public static string EvidenceConditional => Strings.AssistantDiag_EvidenceConditional;
    public static string EvidenceSequence => Strings.AssistantDiag_EvidenceSequence;
    public static string EvidenceFeedback => Strings.AssistantDiag_EvidenceFeedback;
    public static string EvidenceFeedbackNotes => Strings.AssistantDiag_EvidenceFeedbackNotes;
    public static string EvidenceFeedbackRelated => Strings.AssistantDiag_EvidenceFeedbackRelated;
    public static string EvidenceTopology => Strings.AssistantDiag_EvidenceTopology;
    public const string EvidenceSourceAlarm = "alarm_events";
    public const string EvidenceSourceStatus = "status_transitions";
    public const string EvidenceSourceFeedback = "diagnosis_feedback";
    public const string EvidenceSourceHistory = "alarm_events_history";

    // ── 候选原因名称与建议排查 ──
    public static string CausePressureLow => Strings.AssistantDiag_CausePressureLow;
    public static string[] ChecksPressureLow =>
    [
        Strings.AssistantDiag_CheckPressure1,
        Strings.AssistantDiag_CheckPressure2,
        Strings.AssistantDiag_CheckPressure3,
    ];

    public static string CauseFixture => Strings.AssistantDiag_CauseFixture;
    public static string[] ChecksFixture =>
    [
        Strings.AssistantDiag_CheckFixture1,
        Strings.AssistantDiag_CheckFixture2,
    ];

    public static string CauseSensor => Strings.AssistantDiag_CauseSensor;
    public static string[] ChecksSensor =>
    [
        Strings.AssistantDiag_CheckSensor1,
        Strings.AssistantDiag_CheckSensor2,
    ];

    public static string CauseTimeout => Strings.AssistantDiag_CauseTimeout;
    public static string[] ChecksTimeout =>
    [
        Strings.AssistantDiag_CheckTimeout1,
        Strings.AssistantDiag_CheckTimeout2,
    ];

    public static string CauseSafety => Strings.AssistantDiag_CauseSafety;
    public static string[] ChecksSafety =>
    [
        Strings.AssistantDiag_CheckSafety1,
        Strings.AssistantDiag_CheckSafety2,
    ];

    public static string CauseTemperature => Strings.AssistantDiag_CauseTemperature;
    public static string[] ChecksTemperature =>
    [
        Strings.AssistantDiag_CheckTemperature1,
        Strings.AssistantDiag_CheckTemperature2,
    ];

    public static string CauseMaterial => Strings.AssistantDiag_CauseMaterial;
    public static string[] ChecksMaterial =>
    [
        Strings.AssistantDiag_CheckMaterial1,
        Strings.AssistantDiag_CheckMaterial2,
    ];

    public static string CauseCommunication => Strings.AssistantDiag_CauseCommunication;
    public static string[] ChecksCommunication =>
    [
        Strings.AssistantDiag_CheckCommunication1,
        Strings.AssistantDiag_CheckCommunication2,
    ];

    public static string CauseOverload => Strings.AssistantDiag_CauseOverload;
    public static string[] ChecksOverload =>
    [
        Strings.AssistantDiag_CheckOverload1,
        Strings.AssistantDiag_CheckOverload2,
    ];

    public static string CauseVacuum => Strings.AssistantDiag_CauseVacuum;
    public static string[] ChecksVacuum =>
    [
        Strings.AssistantDiag_CheckVacuum1,
        Strings.AssistantDiag_CheckVacuum2,
    ];

    public static string CauseLubrication => Strings.AssistantDiag_CauseLubrication;
    public static string[] ChecksLubrication =>
    [
        Strings.AssistantDiag_CheckLubrication1,
        Strings.AssistantDiag_CheckLubrication2,
    ];

    public static string CauseVision => Strings.AssistantDiag_CauseVision;
    public static string[] ChecksVision =>
    [
        Strings.AssistantDiag_CheckVision1,
        Strings.AssistantDiag_CheckVision2,
    ];

    public static string CausePlc => Strings.AssistantDiag_CausePlc;
    public static string[] ChecksPlc =>
    [
        Strings.AssistantDiag_CheckPlc1,
        Strings.AssistantDiag_CheckPlc2,
    ];

    public static string CauseCycleStop => Strings.AssistantDiag_CauseCycleStop;
    public static string[] ChecksCycleStop =>
    [
        Strings.AssistantDiag_CheckCycleStop1,
        Strings.AssistantDiag_CheckCycleStop2,
    ];

    public static string FallbackCause => Strings.AssistantDiag_FallbackCause;
    public static string[] DefaultChecks =>
    [
        Strings.AssistantDiag_DefaultCheck1,
        Strings.AssistantDiag_DefaultCheck2,
        Strings.AssistantDiag_DefaultCheck3,
    ];

    /// <summary>报警名称关键词到候选根因的映射。顺序敏感：更具体的关键词排在前面。</summary>
    public static (string[] Keywords, string Cause, string[] Checks)[] CausePatterns =>
    [
        (["气压", "气源", "压力低", "供气", "压缩空气", "air pressure", "pneumatic", "low pressure", "空気圧", "エア圧", "pressão de ar"], CausePressureLow, ChecksPressureLow),
        (["夹具", "夹爪", "夹紧", "fixture", "clamp", "クランプ", "fixação", "garra"], CauseFixture, ChecksFixture),
        (["工件未到位", "未到位", "到位", "定位", "传感器", "光电", "接近开关", "sensor", "position", "センサ", "posição"], CauseSensor, ChecksSensor),
        (["急停", "安全门", "安全回路", "安全光栅", "e-stop", "emergency stop", "safety door", "light curtain", "非常停止", "安全扉", "emergência", "segurança"], CauseSafety, ChecksSafety),
        (["温度", "过热", "超温", "低温", "temperature", "overheat", "温度", "過熱", "temperatura", "superaquecimento"], CauseTemperature, ChecksTemperature),
        (["缺料", "料位", "料空", "物料", "缺件", "material", "shortage", "lack of part", "欠品", "材料", "falta de material"], CauseMaterial, ChecksMaterial),
        (["通信", "通讯", "离线", "连接", "网络", "断线", "communication", "offline", "disconnect", "network", "通信", "オフライン", "comunicação", "desconectado"], CauseCommunication, ChecksCommunication),
        (["过载", "电机", "伺服", "驱动", "变频", "马达", "overload", "servo", "motor", "drive", "過負荷", "サーボ", "sobrecarga"], CauseOverload, ChecksOverload),
        (["真空", "吸盘", "吸附", "vacuum", "suction", "真空", "吸着", "vácuo"], CauseVacuum, ChecksVacuum),
        (["润滑", "油压", "油位", "液压", "lubricat", "hydraulic", "oil pressure", "潤滑", "油圧", "lubrificação", "hidráulic"], CauseLubrication, ChecksLubrication),
        (["扫码", "读码", "识别", "相机", "视觉", "barcode", "scanner", "vision", "camera", "バーコード", "画像", "código de barras", "visão"], CauseVision, ChecksVision),
        (["PLC", "程序", "电池", "program", "battery", "プログラム", "電池", "bateria"], CausePlc, ChecksPlc),
        (["循环停止", "自动停止", "停止", "cycle stop", "auto stop", "サイクル停止", "自動停止", "parada de ciclo"], CauseCycleStop, ChecksCycleStop),
        (["等待超时", "动作超时", "超时", "timeout", "タイムアウト", "tempo limite"], CauseTimeout, ChecksTimeout),
    ];

    /// <summary>后果性报警关键词：通常由前面的报警引发，作为后续报警时不再单独提出根因。</summary>
    public static readonly string[] ConsequenceKeywords =
    [
        "等待超时", "循环停止", "自动停止", "暂停", "机器人等待",
        "wait timeout", "cycle stop", "auto stop", "robot wait",
        "タイムアウト", "サイクル停止", "tempo limite", "parada de ciclo",
    ];

    public static string FallbackCauseName(string alarmName) => string.Format(FallbackCause, alarmName);

    // ── 报告文本 ──
    public static string HeaderLine => Strings.AssistantDiag_HeaderLine;
    public static string FirstOutLine => Strings.AssistantDiag_FirstOutLine;
    public static string TimelineHeader => Strings.AssistantDiag_TimelineHeader;
    public static string CandidatesHeader => Strings.AssistantDiag_CandidatesHeader;
    public static string EvidencePrefix => Strings.AssistantDiag_EvidencePrefix;
    public static string ChecksPrefix => Strings.AssistantDiag_ChecksPrefix;
    public static string ConclusionPrefix => Strings.AssistantDiag_ConclusionPrefix;
    public static string TimelineAlarmFirst => Strings.AssistantDiag_TimelineAlarmFirst;
    public static string TimelineAlarm => Strings.AssistantDiag_TimelineAlarm;
    public static string TimelineRecovery => Strings.AssistantDiag_TimelineRecovery;
    public static string TimelineStatus => Strings.AssistantDiag_TimelineStatus;
    public const string StatusTransitionFormat = "{0}→{1}";
    public static string CandidateLine => Strings.AssistantDiag_CandidateLine;
    public static string TimelineMore => Strings.AssistantDiag_TimelineMore;
    public static string CandidatesMore => Strings.AssistantDiag_CandidatesMore;

    public static string StateName(int statusWord) => statusWord switch
    {
        0 => Strings.Status_Offline,
        1 => Strings.Status_Running,
        2 => Strings.Status_Alarm,
        3 => Strings.Status_Paused,
        _ => Strings.AssistantDiag_StateUnknown,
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
                lines.Add(ChecksPrefix + string.Join(Strings.AssistantDiag_CheckSep, candidate.RecommendedChecks));
        }

        lines.Add(ConclusionPrefix + report.ConclusionText);
        return string.Join("\n", lines);
    }
}
