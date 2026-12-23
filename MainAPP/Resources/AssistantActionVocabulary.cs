using System.Globalization;
using System.Text;
using MainAPP.Services;

namespace MainAPP.Resources;

/// <summary>
/// AI 操作分级、审批与业务写入的显示文案。
/// Services 目录受本地化守卫扫描，中文统一放在这里，业务代码只引用常量。
/// </summary>
public static class AssistantActionVocabulary
{
    public const string None = "无";
    public const string Separator = "；";

    // ── 操作等级说明 ──
    public const string LevelRead = "只读查询";
    public const string LevelRecord = "自动执行并记录";
    public const string LevelApprove = "需要人工确认";
    public const string LevelForbidden = "禁止 AI 直接执行";

    // ── 数据库内容与禁止原因 ──
    public const string KeywordAlarm = "报警";
    public const string DbProductionLogs = "生产记录";
    public const string DbAlarmEvents = "报警记录";
    public const string DbStatusTransitions = "状态记录";
    public const string DbWorkOrders = "工单";
    public const string DbDefectHistory = "缺陷记录";
    public const string DbAuditLogs = "审计记录";
    public const string DbDatasourceSnapshots = "数据快照";
    public const string DbSnEvents = "产品追溯";
    public const string DbQuality = "质量数据";

    public const string ReasonProductionHistory = "生产历史数据默认禁止修改。";
    public const string ReasonAlarmHistory = "报警历史数据默认禁止修改。";
    public const string ReasonStatusHistory = "状态历史数据默认禁止修改。";
    public const string ReasonDefectHistory = "质量记录禁止修改。";
    public const string ReasonAuditLogs = "审计记录任何角色都不可通过 AI 修改。";
    public const string ReasonSnapshots = "数据快照默认禁止修改。";
    public const string ReasonSnEvents = "产品追溯记录默认禁止修改。";
    public const string ReasonQuality = "质量记录禁止修改。";
    public const string ReasonWorkOrders = "工单需通过专用业务工具并按权限确认。";
    public const string ReasonDefaultReadOnly = "AI 默认只读，通用 SQL 写入已停用。";
    public const string ReasonUnknownDatabase = "不在可写入数据库白名单内。";
    public const string ReasonApprovalRequired = "需要人工确认。";
    public const string ReasonToolForbidden = "该操作属于禁止等级。";
    public const string ApprovalUnavailable = "需要人工确认，但当前没有可用的确认界面，操作未执行。";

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
    public const string ToolTitleMaintenanceOrder = "维修工单";
    public const string ToolTitleMaintenanceNote = "维修备注";
    public const string ToolTitleQualityInvestigation = "质量调查";
    public const string ToolTitleAnalysisReport = "分析报告";
    public const string ToolTitleFollowupTask = "跟进任务";

    public const string ToolDescMaintenanceOrder = "为设备创建维修工单（工程师及以上可用）。属于需要审批的操作：执行前会弹出修改前后差异，用户确认后才写入。";
    public const string ToolDescMaintenanceNote = "给已有维修工单或设备追加一条备注（工程师及以上可用）。需要审批，执行前显示修改前后差异。";
    public const string ToolDescQualityInvestigation = "为设备创建质量调查单（工程师及以上可用）。需要审批，执行前显示修改前后差异；同一设备同类待处理调查不会重复创建。";
    public const string ToolDescAnalysisReport = "保存一段分析结论为报告（自动执行并记录审计）。标题和内容必填。";
    public const string ToolDescFollowupTask = "创建一条跟进任务（工程师及以上可用）。需要审批，执行前显示修改前后差异。";

    public const string ParamDeviceDesc = "设备名或设备 Id。这台表示当前选中的设备。";
    public const string ParamTitleDesc = "标题，必填，例如 主轴异响。";
    public const string ParamDescriptionDesc = "补充说明，可留空。";
    public const string ParamPriorityDesc = "优先级：低、普通、高、紧急；留空按普通。";
    public const string ParamOrderIdDesc = "维修工单号，例如 MO-20261222-001；与 device 二选一。";
    public const string ParamNoteDesc = "备注内容，必填。";
    public const string ParamIssueDesc = "质量问题描述，必填。";
    public const string ParamSeverityDesc = "严重度：低、中、高；留空按中。";
    public const string ParamReportContentDesc = "报告正文或分析结论，必填。";
    public const string ParamPeriodDesc = "分析覆盖的时间范围，例如 今天、昨天、近7天；可留空。";
    public const string ParamDueDateDesc = "截止日期，yyyy-MM-dd；可留空。";
    public const string ParamAssigneeDesc = "负责人；可留空。";

    // ── 预览标题与字段名 ──
    public const string TitleCreateMaintenanceOrder = "创建维修工单";
    public const string TitleAddMaintenanceNote = "添加维修备注";
    public const string TitleCreateQualityInvestigation = "创建质量调查";
    public const string TitleSaveAnalysisReport = "保存分析报告";
    public const string TitleCreateFollowupTask = "创建跟进任务";
    public const string TitleSqlWrite = "执行 SQL 写入";

    public const string FieldOrderId = "工单号";
    public const string FieldDevice = "设备";
    public const string FieldTitle = "标题";
    public const string FieldDescription = "描述";
    public const string FieldPriority = "优先级";
    public const string FieldStatus = "状态";
    public const string FieldNote = "备注";
    public const string FieldInvestigationId = "调查单号";
    public const string FieldIssue = "问题";
    public const string FieldSeverity = "严重度";
    public const string FieldReportId = "报告编号";
    public const string FieldReportTitle = "报告标题";
    public const string FieldPeriod = "时间范围";
    public const string FieldContent = "内容";
    public const string FieldTaskId = "任务号";
    public const string FieldDueDate = "截止日期";
    public const string FieldAssignee = "负责人";
    public const string FieldSql = "SQL";

    public const string StatusOpenMaintenance = "待处理";
    public const string StatusOpenQuality = "待调查";
    public const string StatusOpenTask = "待处理";
    public const string StatusSaved = "已保存";

    public const string SqlBefore = "未执行";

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
        "low" => "低",
        "high" => "高",
        "urgent" => "紧急",
        _ => "普通",
    };

    public static string SeverityDisplay(string canonical) => canonical switch
    {
        "low" => "低",
        "high" => "高",
        _ => "中",
    };

    // ── 预览（修改前后差异）格式 ──
    public const string ApprovalDialogTitle = "确认 AI 操作";
    public const string PreviewHeader = "【{0}】需要人工确认";
    public const string PreviewTarget = "操作对象：{0}";
    public const string PreviewSummary = "说明：{0}";
    public const string PreviewChangesHeader = "修改前 → 修改后：";
    public const string PreviewChangeLine = "- {0}：{1} → {2}";
    public const string PreviewConfirm = "确认执行吗？点取消则不改动任何数据。";
    public const string PreviewNoChanges = "（无字段变化）";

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
    public const string SummaryMaintenanceOrder = "为设备 {0} 创建维修工单：{1}";
    public const string SummaryMaintenanceNoteOrder = "为维修工单 {0} 追加备注";
    public const string SummaryMaintenanceNoteDevice = "为设备 {0} 追加备注";
    public const string SummaryQualityInvestigation = "为设备 {0} 创建质量调查：{1}";
    public const string SummaryAnalysisReport = "保存分析报告：{0}";
    public const string SummaryFollowupTask = "创建跟进任务：{0}";

    // ── 执行结果与拦截提示 ──
    public const string MaintenanceOrderCreated = "已创建维修工单 {0}（设备：{1}，事项：{2}），状态：{3}。";
    public const string MaintenanceOrderDuplicate = "维修工单 {0} 已存在，未重复创建。";
    public const string MaintenanceNoteAddedToOrder = "已为维修工单 {0} 添加备注。";
    public const string MaintenanceNoteAddedToDevice = "已为设备 {0} 添加备注。";
    public const string MaintenanceNoteDuplicate = "备注 {0} 已存在，未重复添加。";
    public const string QualityInvestigationCreated = "已创建质量调查 {0}（设备：{1}，问题：{2}），状态：{3}。";
    public const string QualityInvestigationExists = "该设备已有同类待处理质量调查 {0}，未重复创建。";
    public const string QualityInvestigationDuplicate = "质量调查 {0} 已存在，未重复创建。";
    public const string AnalysisReportSaved = "已保存分析报告 {0}：{1}。";
    public const string AnalysisReportDuplicate = "分析报告 {0} 已保存过，未重复保存。";
    public const string FollowupTaskCreated = "已创建跟进任务 {0}：{1}。";
    public const string FollowupTaskDuplicate = "跟进任务 {0} 已存在，未重复创建。";
    public const string DuplicateNotExecuted = "重复操作未执行：{0}";
    public const string ActionCancelled = "用户已取消「{0}」，数据库没有改动。";
    public const string ActionForbidden = "这项操作禁止 AI 直接执行：{0}。";
    public const string ToolForbidden = "这项操作禁止 AI 直接执行：{0}（{1}）";
    public const string ActionNoPermission = "当前账号没有权限执行这项写入。";
    public const string ActionNotConfigured = "这项操作没有配置。";
    public const string ActionFailed = "操作执行失败，数据没有写入。";
    public const string SqlWriteForbidden = "AI 默认只读，不能直接写入数据库 {0}。{1}";

    // ── 参数校验提示 ──
    public const string DeviceRequired = "缺少设备名称。";
    public const string DeviceNotFound = "找不到设备：{0}。";
    public const string TitleRequired = "缺少标题。";
    public const string TitleTooLong = "标题太长（最多 {0} 个字符）。";
    public const string DescriptionTooLong = "说明太长（最多 {0} 个字符）。";
    public const string NoteRequired = "缺少备注内容。";
    public const string NoteTooLong = "备注太长（最多 {0} 个字符）。";
    public const string NoteTargetRequired = "请提供维修工单号（order_id）或设备（device）。";
    public const string MaintenanceOrderNotFound = "找不到维修工单：{0}。";
    public const string MaintenanceOrderClosed = "维修工单 {0} 已关闭，不能追加备注。";
    public const string PriorityInvalid = "优先级只能是 低 / 普通 / 高 / 紧急。";
    public const string IssueRequired = "缺少质量问题描述。";
    public const string IssueTooLong = "质量问题描述太长（最多 {0} 个字符）。";
    public const string SeverityInvalid = "严重度只能是 低 / 中 / 高。";
    public const string ReportTitleRequired = "缺少报告标题。";
    public const string ReportContentRequired = "缺少报告内容。";
    public const string ReportTooLong = "报告太长（最多 {0} 个字符）。";
    public const string TaskTitleRequired = "缺少任务标题。";
    public const string DueDateInvalid = "截止日期格式不对，请用 yyyy-MM-dd。";
    public const string AssigneeTooLong = "负责人太长（最多 {0} 个字符）。";
}
