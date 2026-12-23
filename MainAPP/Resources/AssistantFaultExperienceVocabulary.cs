using System.Globalization;
using System.Text;
using MainAPP.Services;

namespace MainAPP.Resources;

/// <summary>AI 历史维修经验（P1-02）相关文案：工具说明、案例状态、统计结论与维修记录格式化。</summary>
public static class AssistantFaultExperienceVocabulary
{
    // ── 工具说明 ──
    public const string ToolTitleQuery = "故障维修经验";
    public const string ToolDescQuery = "分析当前设备故障并检索历史维修经验：自动收集报警和生产数据，给出过去3个月内相似故障次数、已确认的历史原因分布、上次同类故障时间与维修耗时、排查建议、相关维修记录和相关手册出处。设备发生报警或故障时调用；当前案例由 AI 自动生成，状态为待确认。";
    public const string ToolTitleList = "故障案例列表";
    public const string ToolDescList = "列出故障案例（维修经验库）：案例编号、设备、首发报警、状态（待确认/已确认/已排除）、实际原因、维修耗时；可按设备、状态和时间筛选。只读。";
    public const string ToolTitleAction = "记录维修措施";
    public const string ToolDescAction = "为故障案例记录维修人员采取的维修措施（步骤、耗时）。需要提供案例编号，或提供设备名取该设备最新待确认案例。";
    public const string ToolTitleResult = "记录维修结果";
    public const string ToolDescResult = "为故障案例记录实际故障原因、解决方法和设备恢复验证结果。设备已验证恢复的案例转为已确认的正式维修经验；未恢复的保持待确认。";
    public const string ToolTitleFeedback = "故障案例反馈";
    public const string ToolDescFeedback = "对故障案例或 AI 排查建议提交反馈（有帮助、没帮助、原因不对），用于改进后续诊断。";

    // ── 参数说明 ──
    public const string ParamCaseIdDesc = "故障案例编号，例如 FC-20261223-102301-dev-robot；留空时按设备取最新待确认案例。";
    public const string ParamDeviceDesc = "设备名，这台表示当前选中的设备。";
    public const string ParamActionDesc = "维修措施，例如 更换夹具磁性开关并调整位置。";
    public const string ParamTechnicianDesc = "维修人员姓名，可留空。";
    public const string ParamDurationDesc = "维修耗时（分钟），可留空。";
    public const string ParamCauseDesc = "实际故障原因，例如 磁性开关位置异常。";
    public const string ParamSolutionDesc = "解决方法，例如 更换磁性开关并重新调整感应位置。";
    public const string ParamRecoveredDesc = "设备是否已验证恢复：true 或 false，默认 true。";
    public const string ParamVerdictDesc = "反馈结论：有帮助、没帮助、原因不对。";
    public const string ParamCommentDesc = "反馈说明，可留空。";
    public const string ParamStatusDesc = "案例状态：待确认、已确认、已排除；留空看全部。";
    public const string ParamNotesDesc = "备注，可留空。";

    // ── 案例状态 ──
    public const string StatusPending = "待确认";
    public const string StatusConfirmed = "已确认";
    public const string StatusRejected = "已排除";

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
    public const string VerdictHelpful = "有帮助";
    public const string VerdictNotHelpful = "没帮助";
    public const string VerdictWrongCause = "原因不对";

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
        FaultEvidenceType.Alarm => "报警",
        FaultEvidenceType.StatusTransition => "状态",
        FaultEvidenceType.Production => "产量",
        FaultEvidenceType.Diagnosis => "诊断",
        FaultEvidenceType.SimilarCase => "相似案例",
        FaultEvidenceType.Manual => "资料",
        _ => type.ToString(),
    };

    // ── 通用提示 ──
    public const string NotConfigured = "维修经验库没有配置。";
    public const string NoIncident = "所选时间范围内没有报警事件，无法生成故障案例。";
    public const string CaseNotFound = "没有找到故障案例 {0}。";
    public const string NoPendingCase = "设备 {0} 当前没有待处理的故障案例。";
    public const string CaseIdRequired = "需要提供案例编号，或提供设备名取最新待确认案例。";
    public const string StatusInvalid = "案例状态「{0}」无效，可选：待确认、已确认、已排除。";

    public static string FormatStatusInvalid(string? value)
        => string.Format(CultureInfo.InvariantCulture, StatusInvalid, value ?? "");
    public const string FieldNone = "无";
    public const string Dash = "-";

    // ── 维修措施 ──
    public const string ActionRequired = "需要填写维修措施。";
    public const string ActionTooLong = "维修措施不能超过 {0} 个字符。";
    public const string ActionSaved = "已为案例 {0} 记录维修措施：{1}。";

    // ── 维修结果 ──
    public const string CauseRequired = "需要填写实际故障原因。";
    public const string CauseTooLong = "故障原因不能超过 {0} 个字符。";
    public const string SolutionRequired = "需要填写解决方法。";
    public const string SolutionTooLong = "解决方法不能超过 {0} 个字符。";
    public const string NotesTooLong = "备注不能超过 {0} 个字符。";
    public const string TechnicianTooLong = "姓名不能超过 {0} 个字符。";
    public const string DurationInvalid = "维修耗时必须是不小于 0 的整数分钟。";
    public const string RecoveredInvalid = "恢复验证只能是 true 或 false。";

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
    public const string ResultSavedConfirmed = "已为案例 {0} 记录维修结果：实际原因「{1}」，设备已验证恢复，案例转为正式维修经验（知识版本 {2}）。";
    public const string ResultSavedPending = "已为案例 {0} 记录维修结果：实际原因「{1}」，设备尚未恢复，案例保持待确认。";

    // ── 反馈 ──
    public const string FeedbackVerdictInvalid = "反馈结论「{0}」无效，可选：有帮助、没帮助、原因不对。";
    public const string FeedbackCommentTooLong = "反馈说明不能超过 {0} 个字符。";
    public const string FeedbackSaved = "已记录对案例 {0} 的反馈：{1}。";

    // ── 预览字段与摘要 ──
    public const string FieldCaseId = "案例编号";
    public const string FieldDevice = "设备";
    public const string FieldAction = "维修措施";
    public const string FieldTechnician = "维修人员";
    public const string FieldCause = "实际原因";
    public const string FieldSolution = "解决方法";
    public const string FieldRecovered = "恢复验证";
    public const string FieldDuration = "维修耗时";
    public const string FieldVerdict = "反馈结论";
    public const string FieldComment = "反馈说明";
    public const string FieldStatus = "案例状态";
    public const string FieldKnowledgeVersion = "知识版本";
    public const string RecoveredYes = "已验证恢复";
    public const string RecoveredNo = "未恢复";
    public const string DurationMinutes = "{0} 分钟";

    public const string ActionPreviewTitle = "记录维修措施";
    public const string ActionPreviewSummary = "为案例 {0}（{1}）记录维修措施：{2}";
    public const string ResultPreviewTitle = "记录维修结果";
    public const string ResultPreviewSummary = "为案例 {0}（{1}）记录维修结果：实际原因「{2}」，{3}";
    public const string FeedbackPreviewTitle = "提交故障案例反馈";
    public const string FeedbackPreviewSummary = "对案例 {0} 提交反馈：{1}";

    // ── 相似度原因 ──
    public const string ReasonDeviceFirstOut = "同设备且首发报警相同";
    public const string ReasonDeviceSequence = "同设备，报警序列相似度 {0:0%}";
    public const string ReasonFirstOut = "首发报警相同，报警序列相似度 {0:0%}";
    public const string ReasonSequence = "报警序列相似度 {0:0%}";
    public const string ReasonSequenceExactSuffix = "，报警序列完全一致";
    public const string ReasonSequenceSuffix = "，报警序列相似度 {0:0%}";

    // ── 证据描述 ──
    public const string EvidenceIncidentSummary = "报警事件 {0}：共 {1} 条报警，首发「{2}」，持续 {3} 分钟";
    public const string EvidenceAlarm = "{0:HH:mm:ss} 触发报警「{1}」";
    public const string EvidenceStatus = "{0:HH:mm:ss} 设备状态：{1}";
    public const string EvidenceProductionSummary = "故障时段（{0:HH:mm}–{1:HH:mm}）产量 {2} 件，上一同等时段 {3} 件";
    public const string EvidenceProductionDrop = "故障期间产量较上一时段下降 {0:0}%（{1}/{2} 件）";
    public const string EvidenceNoProduction = "故障时段没有产量记录";
    public const string EvidenceManual = "相关知识库资料：{0}";
    public const string EvidenceManualLine = "《{0}》 {1}（文件：{2}）";
    public const string EvidenceSimilarSummary = "历史相似故障 {0} 次（过去 {1} 天）";
    public const string EvidenceSourceAlarm = "报警记录";
    public const string EvidenceSourceStatus = "状态记录";
    public const string EvidenceSourceProduction = "生产记录";
    public const string EvidenceSourceDiagnosis = "根因分析";
    public const string EvidenceSourceKnowledge = "设备知识库";

    // ── 排查建议 ──
    public const string SuggestionHistoricalTop = "历史同类故障中「{0}」最常见（已确认 {1} 次），优先按此方向排查。";
    public const string SuggestionDiagnosis = "AI 初步判断：{0}（待确认）。";
    public const string SuggestionNoHistory = "暂无足够的历史维修记录，建议先按设备手册排查并记录本次维修结果。";

    // ── 报告正文 ──
    public const string ReportCurrentFault = "当前故障：{0}「{1}」（报警事件 {2}，开始于 {3}）";
    public const string ReportCaseLine = "案例：{0}（状态：{1}）";
    public const string ReportCaseConfirmed = "已确认维修结果：实际原因「{0}」，解决方法「{1}」";
    public const string ReportAiSuggestion = "AI 初步判断：{0}（置信度 {1:0%}，待确认）";
    public const string ReportAiInsufficient = "AI 初步判断：证据不足，暂未确定原因（待确认）";
    public const string ReportSimilarWithCount = "当前故障与过去{0}个月内的{1}次「{2}」相似。";
    public const string ReportSimilarNone = "过去{0}个月内没有找到与「{1}」相似的历史故障。";
    public const string ReportConfirmedHeader = "已确认的历史维修记录中：";
    public const string ReportConfirmedNone = "已确认的历史维修记录中暂无同类原因。";
    public const string ReportCauseLine = "- {0}次为{1}";
    public const string ReportLastWithDuration = "上次同类故障发生在{0}，维修耗时{1}分钟。";
    public const string ReportLastOnly = "上次同类故障发生在{0}。";
    public const string ReportAverageDuration = "已确认历史案例 {0} 条，平均维修耗时 {1:0.#} 分钟。";
    public const string ReportSimilarHeader = "历史相似案例：";
    public const string ReportSimilarConfirmed = "- {0} {1}（耗时{2}分钟，案例 {3}，相似度 {4:0%}）";
    public const string ReportSimilarPending = "- {0} {1}（{2}，案例 {3}，相似度 {4:0%}）";
    public const string ReportSimilarMore = "（只显示最近 {0} 条）";
    public const string ReportSuggestionsHeader = "排查建议：";
    public const string ReportEvidenceHeader = "故障证据：";
    public const string ReportManualsHeader = "相关手册：";
    public const string ReportManualLine = "- 《{0}》 {1}（文件：{2}）";
    public const string ReportFooter = "（以上结论由 AI 根据历史维修记录自动生成，当前状态为待确认；维修完成后请记录实际原因与解决方法，经确认后才会转为正式维修经验。）";
    public const string ReportRecordHint = "记录维修结果：record_repair_result（case_id={0}）。";

    // ── 列表 ──
    public const string ListEmpty = "维修经验库里还没有故障案例{0}。";
    public const string ListHeader = "故障案例（客户：{0}，共 {1} 条）{2}：";
    public const string ListFilterSuffix = "（{0}）";
    public const string ListFilterDevice = "设备={0}";
    public const string ListFilterStatus = "状态={0}";
    public const string ListFilterJoiner = "，";
    public const string ListItem = "{0}. {1}｜{2}｜{3}｜{4}｜首发：{5}｜实际原因：{6}｜耗时：{7}";
    public const string ListDurationSuffix = "{0}分钟";

    // ── 知识版本 ──
    public const string VersionInitialKind = "初始化";
    public const string VersionInitialSummary = "初始化维修经验库";
    public const string VersionConfirmKind = "案例确认";
    public const string VersionConfirmSummary = "确认故障案例 {0}：{1}（{2}）";
    public const string VersionPrefix = "KV-";
    public const string VersionFormat = "KV-{0:D4}";

    public static string FormatMonthDay(DateTime time, DateTime now)
        => time.Year == now.Year
            ? string.Format(CultureInfo.InvariantCulture, "{0}月{1}日", time.Month, time.Day)
            : string.Format(CultureInfo.InvariantCulture, "{0}年{1}月{2}日", time.Year, time.Month, time.Day);

    public static string FormatShortTime(DateTime time)
        => time.ToString("M月d日 HH:mm", CultureInfo.InvariantCulture);

    public static string FormatDateTime(DateTime time)
        => time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public static string FormatStatusTransitionLabel(int previousState, int currentState)
        => string.Format(CultureInfo.InvariantCulture, "{0}→{1}", StateName(previousState), StateName(currentState));

    private static string StateName(int state) => state switch
    {
        0 => "离线",
        1 => "运行",
        2 => "报警",
        3 => "暂停",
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
