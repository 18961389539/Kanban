using System.Globalization;
using System.Text;
using MainAPP.Services;

namespace MainAPP.Resources;

/// <summary>AI 历史维修经验（P1-02）相关文案：工具说明、案例状态、统计结论与维修记录格式化。文案统一维护在 Localization.csv（AssistantFault_*）。</summary>
public static class AssistantFaultExperienceVocabulary
{
    // ── 工具说明 ──
    public static string ToolTitleQuery => Strings.AssistantFault_ToolTitleQuery;
    public static string ToolDescQuery => Strings.AssistantFault_ToolDescQuery;
    public static string ToolTitleList => Strings.AssistantFault_ToolTitleList;
    public static string ToolDescList => Strings.AssistantFault_ToolDescList;
    public static string ToolTitleAction => Strings.AssistantFault_ToolTitleAction;
    public static string ToolDescAction => Strings.AssistantFault_ToolDescAction;
    public static string ToolTitleResult => Strings.AssistantFault_ToolTitleResult;
    public static string ToolDescResult => Strings.AssistantFault_ToolDescResult;
    public static string ToolTitleFeedback => Strings.AssistantFault_ToolTitleFeedback;
    public static string ToolDescFeedback => Strings.AssistantFault_ToolDescFeedback;

    // ── 参数说明 ──
    public static string ParamCaseIdDesc => Strings.AssistantFault_ParamCaseIdDesc;
    public static string ParamDeviceDesc => Strings.AssistantFault_ParamDeviceDesc;
    public static string ParamActionDesc => Strings.AssistantFault_ParamActionDesc;
    public static string ParamTechnicianDesc => Strings.AssistantFault_ParamTechnicianDesc;
    public static string ParamDurationDesc => Strings.AssistantFault_ParamDurationDesc;
    public static string ParamCauseDesc => Strings.AssistantFault_ParamCauseDesc;
    public static string ParamSolutionDesc => Strings.AssistantFault_ParamSolutionDesc;
    public static string ParamRecoveredDesc => Strings.AssistantFault_ParamRecoveredDesc;
    public static string ParamVerdictDesc => Strings.AssistantFault_ParamVerdictDesc;
    public static string ParamCommentDesc => Strings.AssistantFault_ParamCommentDesc;
    public static string ParamStatusDesc => Strings.AssistantFault_ParamStatusDesc;
    public static string ParamNotesDesc => Strings.AssistantFault_ParamNotesDesc;

    // ── 案例状态 ──
    public static string StatusPending => Strings.AssistantFault_StatusPending;
    public static string StatusConfirmed => Strings.AssistantFault_StatusConfirmed;
    public static string StatusRejected => Strings.AssistantFault_StatusRejected;

    public static string StatusName(FaultCaseStatus status) => status switch
    {
        FaultCaseStatus.Pending => StatusPending,
        FaultCaseStatus.Confirmed => StatusConfirmed,
        FaultCaseStatus.Rejected => StatusRejected,
        _ => status.ToString(),
    };

    public static bool TryParseStatusFilter(string? text, out FaultCaseStatus? status)
    {
        status = null;
        var value = (text ?? "").Trim();
        if (value.Length == 0)
            return true;
        if (Enum.TryParse<FaultCaseStatus>(value, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
        {
            status = parsed;
            return true;
        }
        switch (value.ToLowerInvariant())
        {
            case "待确认":
            case "pending":
            case "open":
            case "未确认":
                status = FaultCaseStatus.Pending;
                return true;
            case "已确认":
            case "confirmed":
            case "verified":
            case "正式":
                status = FaultCaseStatus.Confirmed;
                return true;
            case "已排除":
            case "rejected":
            case "无效":
                status = FaultCaseStatus.Rejected;
                return true;
            default:
                return false;
        }
    }

    // ── 反馈结论 ──
    public static string VerdictHelpful => Strings.AssistantFault_VerdictHelpful;
    public static string VerdictNotHelpful => Strings.AssistantFault_VerdictNotHelpful;
    public static string VerdictWrongCause => Strings.AssistantFault_VerdictWrongCause;

    public static string VerdictName(CaseFeedbackVerdict verdict) => verdict switch
    {
        CaseFeedbackVerdict.Helpful => VerdictHelpful,
        CaseFeedbackVerdict.NotHelpful => VerdictNotHelpful,
        CaseFeedbackVerdict.WrongCause => VerdictWrongCause,
        _ => verdict.ToString(),
    };

    public static bool TryParseVerdict(string? text, out CaseFeedbackVerdict verdict)
    {
        verdict = CaseFeedbackVerdict.Helpful;
        var value = (text ?? "").Trim();
        if (value.Length == 0)
            return false;
        if (Enum.TryParse<CaseFeedbackVerdict>(value, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
        {
            verdict = parsed;
            return true;
        }
        switch (value.ToLowerInvariant())
        {
            case "有帮助":
            case "有用":
            case "准确":
            case "helpful":
            case "useful":
                verdict = CaseFeedbackVerdict.Helpful;
                return true;
            case "没帮助":
            case "无用":
            case "不准确":
            case "not_helpful":
            case "nothelpful":
            case "unhelpful":
                verdict = CaseFeedbackVerdict.NotHelpful;
                return true;
            case "原因不对":
            case "错误":
            case "wrong":
            case "wrong_cause":
            case "wrongcause":
                verdict = CaseFeedbackVerdict.WrongCause;
                return true;
            default:
                return false;
        }
    }

    // ── 证据类型 ──
    public static string EvidenceTypeName(FaultEvidenceType type) => type switch
    {
        FaultEvidenceType.Alarm => Strings.AssistantFault_EvAlarm,
        FaultEvidenceType.StatusTransition => Strings.AssistantFault_EvStatus,
        FaultEvidenceType.Production => Strings.AssistantFault_EvProduction,
        FaultEvidenceType.Diagnosis => Strings.AssistantFault_EvDiagnosis,
        FaultEvidenceType.SimilarCase => Strings.AssistantFault_EvSimilarCase,
        FaultEvidenceType.Manual => Strings.AssistantFault_EvManual,
        _ => type.ToString(),
    };

    // ── 通用提示 ──
    public static string NotConfigured => Strings.AssistantFault_NotConfigured;
    public static string NoIncident => Strings.AssistantFault_NoIncident;
    public static string CaseNotFound => Strings.AssistantFault_CaseNotFound;
    public static string NoPendingCase => Strings.AssistantFault_NoPendingCase;
    public static string CaseIdRequired => Strings.AssistantFault_CaseIdRequired;
    public static string StatusInvalid => Strings.AssistantFault_StatusInvalid;

    public static string FormatStatusInvalid(string? value)
        => string.Format(CultureInfo.InvariantCulture, StatusInvalid, value ?? "");
    public static string FieldNone => Strings.AssistantFault_FieldNone;
    public const string Dash = "-";

    // ── 维修措施 ──
    public static string ActionRequired => Strings.AssistantFault_ActionRequired;
    public static string ActionTooLong => Strings.AssistantFault_ActionTooLong;
    public static string ActionSaved => Strings.AssistantFault_ActionSaved;

    // ── 维修结果 ──
    public static string CauseRequired => Strings.AssistantFault_CauseRequired;
    public static string CauseTooLong => Strings.AssistantFault_CauseTooLong;
    public static string SolutionRequired => Strings.AssistantFault_SolutionRequired;
    public static string SolutionTooLong => Strings.AssistantFault_SolutionTooLong;
    public static string NotesTooLong => Strings.AssistantFault_NotesTooLong;
    public static string TechnicianTooLong => Strings.AssistantFault_TechnicianTooLong;
    public static string DurationInvalid => Strings.AssistantFault_DurationInvalid;
    public static string RecoveredInvalid => Strings.AssistantFault_RecoveredInvalid;

    public static bool TryParseRecovered(string? text, out bool recovered)
    {
        recovered = true;
        var value = (text ?? "").Trim().ToLowerInvariant();
        if (value.Length == 0)
            return true;
        switch (value)
        {
            case "false":
            case "0":
            case "no":
            case "n":
            case "否":
            case "未恢复":
            case "没有":
            case "未验证":
                recovered = false;
                return true;
            case "true":
            case "1":
            case "yes":
            case "y":
            case "是":
            case "已恢复":
            case "恢复":
            case "已验证":
                recovered = true;
                return true;
            default:
                return false;
        }
    }
    public static string ResultSavedConfirmed => Strings.AssistantFault_ResultSavedConfirmed;
    public static string ResultSavedPending => Strings.AssistantFault_ResultSavedPending;

    // ── 反馈 ──
    public static string FeedbackVerdictInvalid => Strings.AssistantFault_FeedbackVerdictInvalid;
    public static string FeedbackCommentTooLong => Strings.AssistantFault_FeedbackCommentTooLong;
    public static string FeedbackSaved => Strings.AssistantFault_FeedbackSaved;

    // ── 预览字段与摘要 ──
    public static string FieldCaseId => Strings.AssistantFault_FieldCaseId;
    public static string FieldDevice => Strings.AssistantFault_FieldDevice;
    public static string FieldAction => Strings.AssistantFault_FieldAction;
    public static string FieldTechnician => Strings.AssistantFault_FieldTechnician;
    public static string FieldCause => Strings.AssistantFault_FieldCause;
    public static string FieldSolution => Strings.AssistantFault_FieldSolution;
    public static string FieldRecovered => Strings.AssistantFault_FieldRecovered;
    public static string FieldDuration => Strings.AssistantFault_FieldDuration;
    public static string FieldVerdict => Strings.AssistantFault_FieldVerdict;
    public static string FieldComment => Strings.AssistantFault_FieldComment;
    public static string FieldStatus => Strings.AssistantFault_FieldStatus;
    public static string FieldKnowledgeVersion => Strings.AssistantFault_FieldKnowledgeVersion;
    public static string RecoveredYes => Strings.AssistantFault_RecoveredYes;
    public static string RecoveredNo => Strings.AssistantFault_RecoveredNo;
    public static string DurationMinutes => Strings.AssistantFault_DurationMinutes;

    public static string ActionPreviewTitle => Strings.AssistantFault_ActionPreviewTitle;
    public static string ActionPreviewSummary => Strings.AssistantFault_ActionPreviewSummary;
    public static string ResultPreviewTitle => Strings.AssistantFault_ResultPreviewTitle;
    public static string ResultPreviewSummary => Strings.AssistantFault_ResultPreviewSummary;
    public static string FeedbackPreviewTitle => Strings.AssistantFault_FeedbackPreviewTitle;
    public static string FeedbackPreviewSummary => Strings.AssistantFault_FeedbackPreviewSummary;

    // ── 相似度原因 ──
    public static string ReasonDeviceFirstOut => Strings.AssistantFault_ReasonDeviceFirstOut;
    public static string ReasonDeviceSequence => Strings.AssistantFault_ReasonDeviceSequence;
    public static string ReasonFirstOut => Strings.AssistantFault_ReasonFirstOut;
    public static string ReasonSequence => Strings.AssistantFault_ReasonSequence;
    public static string ReasonSequenceExactSuffix => Strings.AssistantFault_ReasonSequenceExactSuffix;
    public static string ReasonSequenceSuffix => Strings.AssistantFault_ReasonSequenceSuffix;

    // ── 证据描述 ──
    public static string EvidenceIncidentSummary => Strings.AssistantFault_EvidenceIncidentSummary;
    public static string EvidenceAlarm => Strings.AssistantFault_EvidenceAlarm;
    public static string EvidenceStatus => Strings.AssistantFault_EvidenceStatus;
    public static string EvidenceProductionSummary => Strings.AssistantFault_EvidenceProductionSummary;
    public static string EvidenceProductionDrop => Strings.AssistantFault_EvidenceProductionDrop;
    public static string EvidenceNoProduction => Strings.AssistantFault_EvidenceNoProduction;
    public static string EvidenceManual => Strings.AssistantFault_EvidenceManual;
    public static string EvidenceManualLine => Strings.AssistantFault_EvidenceManualLine;
    public static string EvidenceSimilarSummary => Strings.AssistantFault_EvidenceSimilarSummary;
    public static string EvidenceSourceAlarm => Strings.AssistantFault_EvidenceSourceAlarm;
    public static string EvidenceSourceStatus => Strings.AssistantFault_EvidenceSourceStatus;
    public static string EvidenceSourceProduction => Strings.AssistantFault_EvidenceSourceProduction;
    public static string EvidenceSourceDiagnosis => Strings.AssistantFault_EvidenceSourceDiagnosis;
    public static string EvidenceSourceKnowledge => Strings.AssistantFault_EvidenceSourceKnowledge;

    // ── 排查建议 ──
    public static string SuggestionHistoricalTop => Strings.AssistantFault_SuggestionHistoricalTop;
    public static string SuggestionDiagnosis => Strings.AssistantFault_SuggestionDiagnosis;
    public static string SuggestionNoHistory => Strings.AssistantFault_SuggestionNoHistory;

    // ── 报告正文 ──
    public static string ReportCurrentFault => Strings.AssistantFault_ReportCurrentFault;
    public static string ReportCaseLine => Strings.AssistantFault_ReportCaseLine;
    public static string ReportCaseConfirmed => Strings.AssistantFault_ReportCaseConfirmed;
    public static string ReportAiSuggestion => Strings.AssistantFault_ReportAiSuggestion;
    public static string ReportAiInsufficient => Strings.AssistantFault_ReportAiInsufficient;
    public static string ReportSimilarWithCount => Strings.AssistantFault_ReportSimilarWithCount;
    public static string ReportSimilarNone => Strings.AssistantFault_ReportSimilarNone;
    public static string ReportConfirmedHeader => Strings.AssistantFault_ReportConfirmedHeader;
    public static string ReportConfirmedNone => Strings.AssistantFault_ReportConfirmedNone;
    public static string ReportCauseLine => Strings.AssistantFault_ReportCauseLine;
    public static string ReportLastWithDuration => Strings.AssistantFault_ReportLastWithDuration;
    public static string ReportLastOnly => Strings.AssistantFault_ReportLastOnly;
    public static string ReportAverageDuration => Strings.AssistantFault_ReportAverageDuration;
    public static string ReportSimilarHeader => Strings.AssistantFault_ReportSimilarHeader;
    public static string ReportSimilarConfirmed => Strings.AssistantFault_ReportSimilarConfirmed;
    public static string ReportSimilarPending => Strings.AssistantFault_ReportSimilarPending;
    public static string ReportSimilarMore => Strings.AssistantFault_ReportSimilarMore;
    public static string ReportSuggestionsHeader => Strings.AssistantFault_ReportSuggestionsHeader;
    public static string ReportEvidenceHeader => Strings.AssistantFault_ReportEvidenceHeader;
    public static string ReportManualsHeader => Strings.AssistantFault_ReportManualsHeader;
    public static string ReportManualLine => Strings.AssistantFault_ReportManualLine;
    public static string ReportFooter => Strings.AssistantFault_ReportFooter;
    public static string ReportRecordHint => Strings.AssistantFault_ReportRecordHint;

    // ── 列表 ──
    public static string ListEmpty => Strings.AssistantFault_ListEmpty;
    public static string ListHeader => Strings.AssistantFault_ListHeader;
    public static string ListFilterSuffix => Strings.AssistantFault_ListFilterSuffix;
    public static string ListFilterDevice => Strings.AssistantFault_ListFilterDevice;
    public static string ListFilterStatus => Strings.AssistantFault_ListFilterStatus;
    public static string ListFilterJoiner => Strings.AssistantFault_ListFilterJoiner;
    public static string ListItem => Strings.AssistantFault_ListItem;
    public static string ListDurationSuffix => Strings.AssistantFault_ListDurationSuffix;

    // ── 知识版本 ──
    public static string VersionInitialKind => Strings.AssistantFault_VersionInitialKind;
    public static string VersionInitialSummary => Strings.AssistantFault_VersionInitialSummary;
    public static string VersionConfirmKind => Strings.AssistantFault_VersionConfirmKind;
    public static string VersionConfirmSummary => Strings.AssistantFault_VersionConfirmSummary;
    public const string VersionPrefix = "KV-";
    public const string VersionFormat = "KV-{0:D4}";

    public static string FormatMonthDay(DateTime time, DateTime now)
        => time.Year == now.Year
            ? string.Format(CultureInfo.InvariantCulture, Strings.AssistantFault_MonthDaySameYear, time.Month, time.Day)
            : string.Format(CultureInfo.InvariantCulture, Strings.AssistantFault_MonthDayWithYear, time.Year, time.Month, time.Day);

    public static string FormatShortTime(DateTime time)
        => time.ToString(Strings.AssistantFault_ShortTimeFormat, CultureInfo.InvariantCulture);

    public static string FormatDateTime(DateTime time)
        => time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public static string FormatStatusTransitionLabel(int previousState, int currentState)
        => string.Format(CultureInfo.InvariantCulture, "{0}→{1}", StateName(previousState), StateName(currentState));

    private static string StateName(int state) => state switch
    {
        0 => Strings.Status_Offline,
        1 => Strings.Status_Running,
        2 => Strings.Status_Alarm,
        3 => Strings.Status_Paused,
        _ => state.ToString(CultureInfo.InvariantCulture),
    };

    public static string FormatReport(FaultExperienceReport report, int maxCases = 5, int maxEvidence = 6)
    {
        if (!string.IsNullOrWhiteSpace(report.Problem))
            return report.Problem;
        if (report.Case == null)
            return NoIncident;

        var current = report.Case;
        var stats = report.Statistics;
        var builder = new StringBuilder();
        var start = current.OccurredAt;
        builder.Append(string.Format(CultureInfo.InvariantCulture, ReportCurrentFault,
            DisplayOrDash(current.DeviceName), DisplayOrDash(current.FirstOutAlarmName), current.IncidentId,
            FormatMonthDay(start, current.CreatedAt) + " " + start.ToString("HH:mm:ss", CultureInfo.InvariantCulture)));
        builder.Append('\n').Append(string.Format(CultureInfo.InvariantCulture, ReportCaseLine, current.CaseId, StatusName(current.Status)));
        if (current.Status == FaultCaseStatus.Confirmed && current.ActualCause.Length > 0)
            builder.Append('\n').Append(string.Format(CultureInfo.InvariantCulture, ReportCaseConfirmed, current.ActualCause, DisplayOrDash(current.Solution)));
        else if (current.AiSuggestedCause.Length > 0)
            builder.Append('\n').Append(string.Format(CultureInfo.InvariantCulture, ReportAiSuggestion, current.AiSuggestedCause, current.AiConfidence));
        else
            builder.Append('\n').Append(ReportAiInsufficient);

        var months = Math.Max(1, (int)Math.Round(stats.WindowDays / 30.0));
        var alarmName = current.FirstOutAlarmName.Length > 0 ? current.FirstOutAlarmName : current.FirstOutAlarmId;
        if (stats.SimilarCount > 0)
            builder.Append('\n').Append(string.Format(CultureInfo.InvariantCulture, ReportSimilarWithCount, months, stats.SimilarCount, alarmName));
        else
            builder.Append('\n').Append(string.Format(CultureInfo.InvariantCulture, ReportSimilarNone, months, alarmName));

        if (stats.Causes.Count > 0)
        {
            builder.Append('\n').Append(ReportConfirmedHeader);
            foreach (var cause in stats.Causes)
                builder.Append('\n').Append(string.Format(CultureInfo.InvariantCulture, ReportCauseLine, cause.Count, cause.Cause));
        }
        else
        {
            builder.Append('\n').Append(ReportConfirmedNone);
        }

        if (stats.LastOccurrenceAt.HasValue)
        {
            var last = FormatMonthDay(stats.LastOccurrenceAt.Value, current.CreatedAt);
            if (stats.LastRepairDurationMinutes.HasValue)
                builder.Append('\n').Append(string.Format(CultureInfo.InvariantCulture, ReportLastWithDuration, last, stats.LastRepairDurationMinutes.Value));
            else
                builder.Append('\n').Append(string.Format(CultureInfo.InvariantCulture, ReportLastOnly, last));
        }
        if (stats.ConfirmedCount > 1 && stats.AverageRepairDurationMinutes.HasValue)
            builder.Append('\n').Append(string.Format(CultureInfo.InvariantCulture, ReportAverageDuration,
                stats.ConfirmedCount, stats.AverageRepairDurationMinutes.Value));

        if (report.SimilarCases.Count > 0)
        {
            builder.Append('\n').Append(ReportSimilarHeader);
            foreach (var similar in report.SimilarCases.Take(maxCases))
            {
                var item = similar.Case;
                var when = FormatMonthDay(item.OccurredAt, current.CreatedAt);
                if (item.Status == FaultCaseStatus.Confirmed && item.ActualCause.Length > 0)
                {
                    var duration = item.RepairDurationMinutes.HasValue ? item.RepairDurationMinutes.Value.ToString(CultureInfo.InvariantCulture) : Dash;
                    builder.Append('\n').Append(string.Format(CultureInfo.InvariantCulture, ReportSimilarConfirmed,
                        when, item.ActualCause, duration, item.CaseId, similar.Similarity));
                }
                else
                {
                    builder.Append('\n').Append(string.Format(CultureInfo.InvariantCulture, ReportSimilarPending,
                        when, DisplayOrDash(item.FirstOutAlarmName), StatusName(item.Status), item.CaseId, similar.Similarity));
                }
            }
            if (report.SimilarCases.Count > maxCases)
                builder.Append('\n').Append(string.Format(CultureInfo.InvariantCulture, ReportSimilarMore, maxCases));
        }

        if (report.Suggestions.Count > 0)
        {
            builder.Append('\n').Append(ReportSuggestionsHeader);
            var index = 1;
            foreach (var suggestion in report.Suggestions)
                builder.Append('\n').Append(index++).Append(". ").Append(suggestion);
        }

        if (report.Evidence.Count > 0)
        {
            builder.Append('\n').Append(ReportEvidenceHeader);
            foreach (var evidence in report.Evidence.Take(maxEvidence))
                builder.Append('\n').Append("- ").Append(evidence.Description);
        }

        if (report.RelatedManuals.Count > 0)
        {
            builder.Append('\n').Append(ReportManualsHeader);
            foreach (var hit in report.RelatedManuals)
            {
                var locator = AssistantKnowledgeVocabulary.CitationLocator(hit.Document, hit.PageNumber, hit.Section, hit.ChunkIndex);
                builder.Append('\n').Append(string.Format(CultureInfo.InvariantCulture, ReportManualLine,
                    hit.Document.Title, locator, hit.Document.FileName));
            }
        }

        builder.Append('\n').Append(ReportFooter);
        if (current.Status == FaultCaseStatus.Pending)
            builder.Append('\n').Append(string.Format(CultureInfo.InvariantCulture, ReportRecordHint, current.CaseId));
        return builder.ToString();
    }

    public static string FormatCaseList(
        IReadOnlyList<FaultCaseRecord> cases,
        string customerId,
        string device,
        FaultCaseStatus? status)
    {
        var filters = new List<string>();
        if (!string.IsNullOrWhiteSpace(device))
            filters.Add(string.Format(CultureInfo.InvariantCulture, ListFilterDevice, device.Trim()));
        if (status.HasValue)
            filters.Add(string.Format(CultureInfo.InvariantCulture, ListFilterStatus, StatusName(status.Value)));
        var suffix = filters.Count == 0 ? "" : string.Format(CultureInfo.InvariantCulture, ListFilterSuffix, string.Join(ListFilterJoiner, filters));
        if (cases.Count == 0)
            return string.Format(CultureInfo.InvariantCulture, ListEmpty, suffix);

        var builder = new StringBuilder();
        builder.Append(string.Format(CultureInfo.InvariantCulture, ListHeader, customerId, cases.Count, suffix));
        var index = 1;
        foreach (var item in cases)
        {
            var duration = item.RepairDurationMinutes.HasValue
                ? string.Format(CultureInfo.InvariantCulture, ListDurationSuffix, item.RepairDurationMinutes.Value)
                : Dash;
            builder.Append('\n').Append(string.Format(CultureInfo.InvariantCulture, ListItem,
                index++,
                item.CaseId,
                DisplayOrDash(item.DeviceName),
                StatusName(item.Status),
                FormatShortTime(item.OccurredAt),
                DisplayOrDash(item.FirstOutAlarmName),
                DisplayOrDash(item.ActualCause),
                duration));
        }
        return builder.ToString();
    }

    public static string FormatActionSummary(string caseId, string deviceName, string action)
        => string.Format(CultureInfo.InvariantCulture, ActionPreviewSummary, caseId, DisplayOrDash(deviceName), action);

    public static string FormatResultSummary(string caseId, string deviceName, string cause, bool recovered)
        => string.Format(CultureInfo.InvariantCulture, ResultPreviewSummary, caseId, DisplayOrDash(deviceName), cause,
            recovered ? RecoveredYes : RecoveredNo);

    public static string FormatFeedbackSummary(string caseId, CaseFeedbackVerdict verdict)
        => string.Format(CultureInfo.InvariantCulture, FeedbackPreviewSummary, caseId, VerdictName(verdict));

    public static string FormatDuration(int? minutes)
        => minutes.HasValue ? string.Format(CultureInfo.InvariantCulture, DurationMinutes, minutes.Value) : Dash;

    public static string FormatVersionConfirmSummary(string caseId, string cause, string deviceName)
        => string.Format(CultureInfo.InvariantCulture, VersionConfirmSummary, caseId, cause, DisplayOrDash(deviceName));

    public static string FormatCaseNotFound(string query)
        => string.Format(CultureInfo.InvariantCulture, CaseNotFound, query);

    public static string FormatNoPendingCase(string device)
        => string.Format(CultureInfo.InvariantCulture, NoPendingCase, device);

    public static string FormatActionSaved(string caseId, string action)
        => string.Format(CultureInfo.InvariantCulture, ActionSaved, caseId, action);

    public static string FormatResultSavedConfirmed(string caseId, string cause, string version)
        => string.Format(CultureInfo.InvariantCulture, ResultSavedConfirmed, caseId, cause, version);

    public static string FormatResultSavedPending(string caseId, string cause)
        => string.Format(CultureInfo.InvariantCulture, ResultSavedPending, caseId, cause);

    public static string FormatFeedbackSaved(string caseId, CaseFeedbackVerdict verdict)
        => string.Format(CultureInfo.InvariantCulture, FeedbackSaved, caseId, VerdictName(verdict));

    private static string DisplayOrDash(string? value)
        => string.IsNullOrWhiteSpace(value) ? Dash : value.Trim();
}
