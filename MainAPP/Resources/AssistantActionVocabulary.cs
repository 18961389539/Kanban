using System.Globalization;
using System.Text;
using MainAPP.Services;

namespace MainAPP.Resources;

/// <summary>
/// AI 操作分级、审批与业务写入的显示文案。
/// 文案统一维护在 Localization.csv（AssistantAct_*），本类只提供强类型访问入口。
/// </summary>
public static class AssistantActionVocabulary
{
    public static string None => Strings.AssistantAct_None;
    public static string Separator => Strings.AssistantAct_Separator;

    // ── 操作等级说明 ──
    public static string LevelRead => Strings.AssistantAct_LevelRead;
    public static string LevelRecord => Strings.AssistantAct_LevelRecord;
    public static string LevelApprove => Strings.AssistantAct_LevelApprove;
    public static string LevelForbidden => Strings.AssistantAct_LevelForbidden;

    // ── 数据库内容与禁止原因 ──
    public static string KeywordAlarm => Strings.AssistantAct_KeywordAlarm;
    public static string DbProductionLogs => Strings.AssistantAct_DbProductionLogs;
    public static string DbAlarmEvents => Strings.AssistantAct_DbAlarmEvents;
    public static string DbStatusTransitions => Strings.AssistantAct_DbStatusTransitions;
    public static string DbWorkOrders => Strings.AssistantAct_DbWorkOrders;
    public static string DbDefectHistory => Strings.AssistantAct_DbDefectHistory;
    public static string DbAuditLogs => Strings.AssistantAct_DbAuditLogs;
    public static string DbDatasourceSnapshots => Strings.AssistantAct_DbDatasourceSnapshots;
    public static string DbSnEvents => Strings.AssistantAct_DbSnEvents;
    public static string DbQuality => Strings.AssistantAct_DbQuality;

    public static string ReasonProductionHistory => Strings.AssistantAct_ReasonProductionHistory;
    public static string ReasonAlarmHistory => Strings.AssistantAct_ReasonAlarmHistory;
    public static string ReasonStatusHistory => Strings.AssistantAct_ReasonStatusHistory;
    public static string ReasonDefectHistory => Strings.AssistantAct_ReasonDefectHistory;
    public static string ReasonAuditLogs => Strings.AssistantAct_ReasonAuditLogs;
    public static string ReasonSnapshots => Strings.AssistantAct_ReasonSnapshots;
    public static string ReasonSnEvents => Strings.AssistantAct_ReasonSnEvents;
    public static string ReasonQuality => Strings.AssistantAct_ReasonQuality;
    public static string ReasonWorkOrders => Strings.AssistantAct_ReasonWorkOrders;
    public static string ReasonDefaultReadOnly => Strings.AssistantAct_ReasonDefaultReadOnly;
    public static string ReasonUnknownDatabase => Strings.AssistantAct_ReasonUnknownDatabase;
    public static string ReasonApprovalRequired => Strings.AssistantAct_ReasonApprovalRequired;
    public static string ReasonToolForbidden => Strings.AssistantAct_ReasonToolForbidden;
    public static string ApprovalUnavailable => Strings.AssistantAct_ApprovalUnavailable;

    public static string DatabaseContent(string database) => (database ?? "").Trim().ToLowerInvariant() switch
    {
        "production_logs" => DbProductionLogs,
        "alarm_events" => DbAlarmEvents,
        "status_transitions" => DbStatusTransitions,
        "work_orders" => DbWorkOrders,
        "defect_history" => DbDefectHistory,
        "audit_logs" => DbAuditLogs,
        "datasource_snapshots" => DbDatasourceSnapshots,
        "sn_events" => DbSnEvents,
        "quality" => DbQuality,
        _ => "",
    };

    public static string DatabaseReason(string database) => (database ?? "").Trim().ToLowerInvariant() switch
    {
        "production_logs" => ReasonProductionHistory,
        "alarm_events" => ReasonAlarmHistory,
        "status_transitions" => ReasonStatusHistory,
        "work_orders" => ReasonWorkOrders,
        "defect_history" => ReasonDefectHistory,
        "audit_logs" => ReasonAuditLogs,
        "datasource_snapshots" => ReasonSnapshots,
        "sn_events" => ReasonSnEvents,
        "quality" => ReasonQuality,
        _ => ReasonUnknownDatabase,
    };

    // ── 工具目录（标题 / 描述 / 参数说明）──
    public static string ToolTitleMaintenanceOrder => Strings.AssistantAct_ToolTitleMaintenanceOrder;
    public static string ToolTitleMaintenanceNote => Strings.AssistantAct_ToolTitleMaintenanceNote;
    public static string ToolTitleQualityInvestigation => Strings.AssistantAct_ToolTitleQualityInvestigation;
    public static string ToolTitleAnalysisReport => Strings.AssistantAct_ToolTitleAnalysisReport;
    public static string ToolTitleFollowupTask => Strings.AssistantAct_ToolTitleFollowupTask;

    public static string ToolDescMaintenanceOrder => Strings.AssistantAct_ToolDescMaintenanceOrder;
    public static string ToolDescMaintenanceNote => Strings.AssistantAct_ToolDescMaintenanceNote;
    public static string ToolDescQualityInvestigation => Strings.AssistantAct_ToolDescQualityInvestigation;
    public static string ToolDescAnalysisReport => Strings.AssistantAct_ToolDescAnalysisReport;
    public static string ToolDescFollowupTask => Strings.AssistantAct_ToolDescFollowupTask;

    public static string ParamDeviceDesc => Strings.AssistantAct_ParamDeviceDesc;
    public static string ParamTitleDesc => Strings.AssistantAct_ParamTitleDesc;
    public static string ParamDescriptionDesc => Strings.AssistantAct_ParamDescriptionDesc;
    public static string ParamPriorityDesc => Strings.AssistantAct_ParamPriorityDesc;
    public static string ParamOrderIdDesc => Strings.AssistantAct_ParamOrderIdDesc;
    public static string ParamNoteDesc => Strings.AssistantAct_ParamNoteDesc;
    public static string ParamIssueDesc => Strings.AssistantAct_ParamIssueDesc;
    public static string ParamSeverityDesc => Strings.AssistantAct_ParamSeverityDesc;
    public static string ParamReportContentDesc => Strings.AssistantAct_ParamReportContentDesc;
    public static string ParamPeriodDesc => Strings.AssistantAct_ParamPeriodDesc;
    public static string ParamDueDateDesc => Strings.AssistantAct_ParamDueDateDesc;
    public static string ParamAssigneeDesc => Strings.AssistantAct_ParamAssigneeDesc;

    // ── 预览标题与字段名 ──
    public static string TitleCreateMaintenanceOrder => Strings.AssistantAct_TitleCreateMaintenanceOrder;
    public static string TitleAddMaintenanceNote => Strings.AssistantAct_TitleAddMaintenanceNote;
    public static string TitleCreateQualityInvestigation => Strings.AssistantAct_TitleCreateQualityInvestigation;
    public static string TitleSaveAnalysisReport => Strings.AssistantAct_TitleSaveAnalysisReport;
    public static string TitleCreateFollowupTask => Strings.AssistantAct_TitleCreateFollowupTask;
    public static string TitleSqlWrite => Strings.AssistantAct_TitleSqlWrite;

    public static string FieldOrderId => Strings.AssistantAct_FieldOrderId;
    public static string FieldDevice => Strings.AssistantAct_FieldDevice;
    public static string FieldTitle => Strings.AssistantAct_FieldTitle;
    public static string FieldDescription => Strings.AssistantAct_FieldDescription;
    public static string FieldPriority => Strings.AssistantAct_FieldPriority;
    public static string FieldStatus => Strings.AssistantAct_FieldStatus;
    public static string FieldNote => Strings.AssistantAct_FieldNote;
    public static string FieldInvestigationId => Strings.AssistantAct_FieldInvestigationId;
    public static string FieldIssue => Strings.AssistantAct_FieldIssue;
    public static string FieldSeverity => Strings.AssistantAct_FieldSeverity;
    public static string FieldReportId => Strings.AssistantAct_FieldReportId;
    public static string FieldReportTitle => Strings.AssistantAct_FieldReportTitle;
    public static string FieldPeriod => Strings.AssistantAct_FieldPeriod;
    public static string FieldContent => Strings.AssistantAct_FieldContent;
    public static string FieldTaskId => Strings.AssistantAct_FieldTaskId;
    public static string FieldDueDate => Strings.AssistantAct_FieldDueDate;
    public static string FieldAssignee => Strings.AssistantAct_FieldAssignee;
    public const string FieldSql = "SQL";

    public static string StatusOpenMaintenance => Strings.AssistantAct_StatusOpenMaintenance;
    public static string StatusOpenQuality => Strings.AssistantAct_StatusOpenQuality;
    public static string StatusOpenTask => Strings.AssistantAct_StatusOpenMaintenance;
    public static string StatusSaved => Strings.AssistantAct_StatusSaved;

    public static string SqlBefore => Strings.AssistantAct_SqlBefore;

    // ── 优先级 / 严重度别名 ──
    public static readonly IReadOnlyDictionary<string, string> PriorityAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["低"] = "low",
        ["普通"] = "normal",
        ["中"] = "normal",
        ["高"] = "high",
        ["紧急"] = "urgent",
        ["low"] = "low",
        ["normal"] = "normal",
        ["medium"] = "normal",
        ["high"] = "high",
        ["urgent"] = "urgent",
    };

    public static readonly IReadOnlyDictionary<string, string> SeverityAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["低"] = "low",
        ["中"] = "medium",
        ["高"] = "high",
        ["low"] = "low",
        ["medium"] = "medium",
        ["high"] = "high",
    };

    public static string PriorityDisplay(string canonical) => canonical switch
    {
        "low" => Strings.AssistantAct_PriorityLow,
        "high" => Strings.AssistantAct_PriorityHigh,
        "urgent" => Strings.AssistantAct_PriorityUrgent,
        _ => Strings.AssistantAct_PriorityNormal,
    };

    public static string SeverityDisplay(string canonical) => canonical switch
    {
        "low" => Strings.AssistantAct_PriorityLow,
        "high" => Strings.AssistantAct_PriorityHigh,
        _ => Strings.AssistantAct_SeverityMedium,
    };

    // ── 预览（修改前后差异）格式 ──
    public static string ApprovalDialogTitle => Strings.AssistantAct_ApprovalDialogTitle;
    public static string PreviewHeader => Strings.AssistantAct_PreviewHeader;
    public static string PreviewTarget => Strings.AssistantAct_PreviewTarget;
    public static string PreviewSummary => Strings.AssistantAct_PreviewSummary;
    public static string PreviewChangesHeader => Strings.AssistantAct_PreviewChangesHeader;
    public static string PreviewChangeLine => "- {0}：{1} → {2}";
    public static string PreviewConfirm => Strings.AssistantAct_PreviewConfirm;
    public static string PreviewNoChanges => Strings.AssistantAct_PreviewNoChanges;

    public static string FormatPreview(AssistantActionPreview preview)
    {
        var builder = new StringBuilder();
        builder.AppendLine(string.Format(CultureInfo.InvariantCulture, PreviewHeader, preview.Title));
        builder.AppendLine(string.Format(CultureInfo.InvariantCulture, PreviewTarget,
            string.IsNullOrWhiteSpace(preview.Target) ? None : preview.Target));
        if (!string.IsNullOrWhiteSpace(preview.Summary))
            builder.AppendLine(string.Format(CultureInfo.InvariantCulture, PreviewSummary, preview.Summary));
        builder.AppendLine(PreviewChangesHeader);
        if (preview.Changes.Count == 0)
            builder.AppendLine(PreviewNoChanges);
        foreach (var change in preview.Changes)
        {
            var before = string.IsNullOrWhiteSpace(change.Before) ? None : change.Before;
            var after = string.IsNullOrWhiteSpace(change.After) ? None : change.After;
            builder.AppendLine(string.Format(CultureInfo.InvariantCulture, PreviewChangeLine, change.Field, before, after));
        }

        builder.Append(PreviewConfirm);
        return builder.ToString();
    }

    // ── 预览说明 ──
    public static string SummaryMaintenanceOrder => Strings.AssistantAct_SummaryMaintenanceOrder;
    public static string SummaryMaintenanceNoteOrder => Strings.AssistantAct_SummaryMaintenanceNoteOrder;
    public static string SummaryMaintenanceNoteDevice => Strings.AssistantAct_SummaryMaintenanceNoteDevice;
    public static string SummaryQualityInvestigation => Strings.AssistantAct_SummaryQualityInvestigation;
    public static string SummaryAnalysisReport => Strings.AssistantAct_SummaryAnalysisReport;
    public static string SummaryFollowupTask => Strings.AssistantAct_SummaryFollowupTask;

    // ── 执行结果与拦截提示 ──
    public static string MaintenanceOrderCreated => Strings.AssistantAct_MaintenanceOrderCreated;
    public static string MaintenanceOrderDuplicate => Strings.AssistantAct_MaintenanceOrderDuplicate;
    public static string MaintenanceNoteAddedToOrder => Strings.AssistantAct_MaintenanceNoteAddedToOrder;
    public static string MaintenanceNoteAddedToDevice => Strings.AssistantAct_MaintenanceNoteAddedToDevice;
    public static string MaintenanceNoteDuplicate => Strings.AssistantAct_MaintenanceNoteDuplicate;
    public static string QualityInvestigationCreated => Strings.AssistantAct_QualityInvestigationCreated;
    public static string QualityInvestigationExists => Strings.AssistantAct_QualityInvestigationExists;
    public static string QualityInvestigationDuplicate => Strings.AssistantAct_QualityInvestigationDuplicate;
    public static string AnalysisReportSaved => Strings.AssistantAct_AnalysisReportSaved;
    public static string AnalysisReportDuplicate => Strings.AssistantAct_AnalysisReportDuplicate;
    public static string FollowupTaskCreated => Strings.AssistantAct_FollowupTaskCreated;
    public static string FollowupTaskDuplicate => Strings.AssistantAct_FollowupTaskDuplicate;
    public static string DuplicateNotExecuted => Strings.AssistantAct_DuplicateNotExecuted;
    public static string ActionCancelled => Strings.AssistantAct_ActionCancelled;
    public static string ActionForbidden => Strings.AssistantAct_ActionForbidden;
    public static string ToolForbidden => Strings.AssistantAct_ToolForbidden;
    public static string ActionNoPermission => Strings.AssistantAct_ActionNoPermission;
    public static string ActionNotConfigured => Strings.AssistantAct_ActionNotConfigured;
    public static string ActionFailed => Strings.AssistantAct_ActionFailed;
    public static string SqlWriteForbidden => Strings.AssistantAct_SqlWriteForbidden;

    // ── 参数校验提示 ──
    public static string DeviceRequired => Strings.AssistantAct_DeviceRequired;
    public static string DeviceNotFound => Strings.AssistantAct_DeviceNotFound;
    public static string TitleRequired => Strings.AssistantAct_TitleRequired;
    public static string TitleTooLong => Strings.AssistantAct_TitleTooLong;
    public static string DescriptionTooLong => Strings.AssistantAct_DescriptionTooLong;
    public static string NoteRequired => Strings.AssistantAct_NoteRequired;
    public static string NoteTooLong => Strings.AssistantAct_NoteTooLong;
    public static string NoteTargetRequired => Strings.AssistantAct_NoteTargetRequired;
    public static string MaintenanceOrderNotFound => Strings.AssistantAct_MaintenanceOrderNotFound;
    public static string MaintenanceOrderClosed => Strings.AssistantAct_MaintenanceOrderClosed;
    public static string PriorityInvalid => Strings.AssistantAct_PriorityInvalid;
    public static string IssueRequired => Strings.AssistantAct_IssueRequired;
    public static string IssueTooLong => Strings.AssistantAct_IssueTooLong;
    public static string SeverityInvalid => Strings.AssistantAct_SeverityInvalid;
    public static string ReportTitleRequired => Strings.AssistantAct_ReportTitleRequired;
    public static string ReportContentRequired => Strings.AssistantAct_ReportContentRequired;
    public static string ReportTooLong => Strings.AssistantAct_ReportTooLong;
    public static string TaskTitleRequired => Strings.AssistantAct_TaskTitleRequired;
    public static string DueDateInvalid => Strings.AssistantAct_DueDateInvalid;
    public static string AssigneeTooLong => Strings.AssistantAct_AssigneeTooLong;
}
