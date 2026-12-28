using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kanban.Collector.Core.Models;
using MainAPP.Resources;

namespace MainAPP.Services;

public sealed record AssistantToolParam(string Name, string Description, bool Required);

/// <summary>工具声明。RequiredRole 必须显式给出（null 表示所有角色可读），不允许遗漏。</summary>
public sealed record AssistantToolSpec(
    string Name,
    string Title,
    string Description,
    IReadOnlyList<AssistantToolParam> Parameters,
    UserRole? RequiredRole);

public sealed record AssistantToolCall(string Id, string Name, string ArgumentsJson);

public sealed record AssistantChatMessage(
    string Role,
    string? Content,
    IReadOnlyList<AssistantToolCall>? ToolCalls = null,
    string? ToolCallId = null,
    string? Name = null);

public readonly record struct AssistantChatDelta(string? Text, IReadOnlyList<AssistantToolCall>? ToolCalls);

public static class AssistantToolCatalog
{
    private static AssistantToolParam Period { get; } = new(
        "period",
        "问句里的时间，例如昨天、当前班次、近7天。",
        false);

    private static AssistantToolParam Device { get; } = new(
        "device",
        "设备名。这台表示当前选中的设备。",
        false);

    private static AssistantToolParam Database { get; } = new(
        "database",
        "只读数据库名：" + string.Join("、", AssistantSqlExecutor.ReadDatabases.Keys) + "。",
        true);

    private static AssistantToolParam Sql { get; } = new(
        "sql",
        "单条 SQL 语句。",
        true);

    private static AssistantToolParam LogDate { get; } = new(
        "date",
        "日志日期：今天、昨天、前天或 yyyy-MM-dd；留空看最近一份日志。",
        false);

    private static AssistantToolParam LogLevel { get; } = new(
        "level",
        "日志级别：信息、警告、错误、致命、调试；留空看全部。",
        false);

    private static AssistantToolParam Keyword { get; } = new(
        "keyword",
        "只保留包含这个词的行。",
        false);

    private static AssistantToolParam ExportName { get; } = new(
        "name",
        "导出文件名，可带 Exports/ 或 Reports/ 前缀；只写文件名，不能带路径。",
        true);

    private static AssistantToolParam ManualTopic { get; } = new(
        "topic",
        "手册章节标题或正文关键词；留空列出手册目录。",
        false);

    private static AssistantToolParam ChartType { get; } = new(
        "type",
        "图表类型：line 折线图、bar 柱状图、pie 饼图。",
        true);

    private static AssistantToolParam ChartTitle { get; } = new(
        "title",
        "图表标题，可留空。",
        false);

    private static AssistantToolParam ChartLabels { get; } = new(
        "labels",
        "JSON 字符串数组（或 JSON 数组），横轴类目或饼图分片名，如 [\"08:00\",\"09:00\"]，最多 60 项。",
        true);

    private static AssistantToolParam ChartSeries { get; } = new(
        "series",
        "JSON 数组，每项 {\"name\":\"序列名\",\"values\":[数值...]}，values 与 labels 等长，最多 6 个序列。数值必须来自本次查询结果，不得编造。",
        true);

    private static AssistantToolParam WebQuery { get; } = new(
        "query",
        "搜索关键词，尽量具体。",
        true);

    private static AssistantToolParam WebUrl { get; } = new(
        "url",
        "要打开的完整网页地址，以 http:// 或 https:// 开头。",
        true);

    private static AssistantToolParam ActionDeviceRequired { get; } = new(
        "device",
        AssistantActionVocabulary.ParamDeviceDesc,
        true);

    private static AssistantToolParam ActionTitle { get; } = new(
        "title",
        AssistantActionVocabulary.ParamTitleDesc,
        true);

    private static AssistantToolParam ActionDescription { get; } = new(
        "description",
        AssistantActionVocabulary.ParamDescriptionDesc,
        false);

    private static AssistantToolParam ActionPriority { get; } = new(
        "priority",
        AssistantActionVocabulary.ParamPriorityDesc,
        false);

    private static AssistantToolParam OrderId { get; } = new(
        "order_id",
        AssistantActionVocabulary.ParamOrderIdDesc,
        false);

    private static AssistantToolParam Note { get; } = new(
        "note",
        AssistantActionVocabulary.ParamNoteDesc,
        true);

    private static AssistantToolParam Issue { get; } = new(
        "issue",
        AssistantActionVocabulary.ParamIssueDesc,
        true);

    private static AssistantToolParam Severity { get; } = new(
        "severity",
        AssistantActionVocabulary.ParamSeverityDesc,
        false);

    private static AssistantToolParam ReportContent { get; } = new(
        "content",
        AssistantActionVocabulary.ParamReportContentDesc,
        true);

    private static AssistantToolParam DueDate { get; } = new(
        "due_date",
        AssistantActionVocabulary.ParamDueDateDesc,
        false);

    private static AssistantToolParam Assignee { get; } = new(
        "assignee",
        AssistantActionVocabulary.ParamAssigneeDesc,
        false);

    private static AssistantToolParam DiagnosisCause { get; } = new(
        "cause",
        AssistantDiagnosisVocabulary.ParamCauseDesc,
        true);

    private static AssistantToolParam DiagnosisIncident { get; } = new(
        "incident_id",
        AssistantDiagnosisVocabulary.ParamIncidentDesc,
        false);

    private static AssistantToolParam DiagnosisNotes { get; } = new(
        "notes",
        AssistantDiagnosisVocabulary.ParamNotesDesc,
        false);

    // ── 设备知识库工具参数 ──
    private static AssistantToolParam KnowledgeQuery { get; } = new(
        "query",
        AssistantKnowledgeVocabulary.ParamQueryDesc,
        true);

    private static AssistantToolParam KnowledgeDevice { get; } = new(
        "device",
        AssistantKnowledgeVocabulary.ParamDeviceDesc,
        false);

    private static AssistantToolParam KnowledgeModel { get; } = new(
        "model",
        AssistantKnowledgeVocabulary.ParamModelDesc,
        false);

    private static AssistantToolParam KnowledgeVersion { get; } = new(
        "version",
        AssistantKnowledgeVocabulary.ParamVersionDesc,
        false);

    private static AssistantToolParam KnowledgeDocType { get; } = new(
        "doc_type",
        AssistantKnowledgeVocabulary.ParamDocTypeDesc,
        false);

    private static AssistantToolParam KnowledgePath { get; } = new(
        "path",
        AssistantKnowledgeVocabulary.ParamPathDesc,
        true);

    private static AssistantToolParam KnowledgeTitle { get; } = new(
        "title",
        AssistantKnowledgeVocabulary.ParamTitleDesc,
        false);

    private static AssistantToolParam KnowledgeId { get; } = new(
        "id",
        AssistantKnowledgeVocabulary.ParamIdDesc,
        true);

    // ── 历史维修经验工具参数 ──
    private static AssistantToolParam FaultCaseId { get; } = new(
        "case_id",
        AssistantFaultExperienceVocabulary.ParamCaseIdDesc,
        false);

    private static AssistantToolParam FaultDevice { get; } = new(
        "device",
        AssistantFaultExperienceVocabulary.ParamDeviceDesc,
        false);

    private static AssistantToolParam FaultAction { get; } = new(
        "action",
        AssistantFaultExperienceVocabulary.ParamActionDesc,
        true);

    private static AssistantToolParam FaultTechnician { get; } = new(
        "technician",
        AssistantFaultExperienceVocabulary.ParamTechnicianDesc,
        false);

    private static AssistantToolParam FaultDuration { get; } = new(
        "duration_minutes",
        AssistantFaultExperienceVocabulary.ParamDurationDesc,
        false);

    private static AssistantToolParam FaultCause { get; } = new(
        "cause",
        AssistantFaultExperienceVocabulary.ParamCauseDesc,
        true);

    private static AssistantToolParam FaultSolution { get; } = new(
        "solution",
        AssistantFaultExperienceVocabulary.ParamSolutionDesc,
        true);

    private static AssistantToolParam FaultRecovered { get; } = new(
        "recovered",
        AssistantFaultExperienceVocabulary.ParamRecoveredDesc,
        false);

    private static AssistantToolParam FaultVerdict { get; } = new(
        "verdict",
        AssistantFaultExperienceVocabulary.ParamVerdictDesc,
        true);

    private static AssistantToolParam FaultComment { get; } = new(
        "comment",
        AssistantFaultExperienceVocabulary.ParamCommentDesc,
        false);

    private static AssistantToolParam FaultStatus { get; } = new(
        "status",
        AssistantFaultExperienceVocabulary.ParamStatusDesc,
        false);

    private static AssistantToolParam FaultNotes { get; } = new(
        "notes",
        AssistantFaultExperienceVocabulary.ParamNotesDesc,
        false);

    // ── 记忆工具参数 ──
    private static AssistantToolParam MemoryKind { get; } = new(
        "kind",
        AssistantMemoryVocabulary.ParamKindDesc,
        false);

    private static AssistantToolParam MemoryListKind { get; } = new(
        "kind",
        AssistantMemoryVocabulary.ParamListKindDesc,
        false);

    private static AssistantToolParam MemoryContent { get; } = new(
        "content",
        AssistantMemoryVocabulary.ParamContentDesc,
        true);

    private static AssistantToolParam MemoryDevice { get; } = new(
        "device",
        AssistantMemoryVocabulary.ParamDeviceOptionalDesc,
        false);

    private static AssistantToolParam WatchDevice { get; } = new(
        "device",
        AssistantMemoryVocabulary.ParamDeviceRequiredDesc,
        true);

    private static AssistantToolParam MemoryTopic { get; } = new(
        "topic",
        AssistantMemoryVocabulary.ParamTopicDesc,
        false);

    private static AssistantToolParam MemoryMetric { get; } = new(
        "metric",
        AssistantMemoryVocabulary.ParamMetricDesc,
        false);

    private static AssistantToolParam MemoryChartType { get; } = new(
        "chart_type",
        AssistantMemoryVocabulary.ParamChartTypeDesc,
        false);

    private static AssistantToolParam WatchTopic { get; } = new(
        "topic",
        AssistantMemoryVocabulary.ParamWatchTopicDesc,
        true);

    private static AssistantToolParam WatchQueryTool { get; } = new(
        "query_tool",
        AssistantMemoryVocabulary.ParamWatchToolDesc,
        false);

    private static AssistantToolParam WatchQueryArgs { get; } = new(
        "query_arguments",
        AssistantMemoryVocabulary.ParamWatchArgsDesc,
        false);

    private static AssistantToolParam MemoryId { get; } = new(
        "id",
        AssistantMemoryVocabulary.ParamIdDesc,
        true);

    private static AssistantToolParam ShiftReportPeriod { get; } = new(
        "period",
        AssistantShiftReportPromptVocabulary.ParamReportPeriod,
        false);

    private static AssistantToolParam ShiftReportFormat { get; } = new(
        "format",
        AssistantShiftReportPromptVocabulary.ParamReportFormat,
        false);

    // ── 生产损失与收益估算工具参数（P1-03）──
    private static AssistantToolParam LossPeriod { get; } = new(
        "period",
        AssistantLossAnalysisVocabulary.ParamPeriodDesc,
        false);

    private static AssistantToolParam LossDevice { get; } = new(
        "device",
        AssistantLossAnalysisVocabulary.ParamDeviceDesc,
        false);

    private static AssistantToolParam LossUnitProfit { get; } = new(
        "unit_profit",
        AssistantLossAnalysisVocabulary.ParamUnitProfitDesc,
        false);

    private static AssistantToolParam LossMonthDays { get; } = new(
        "month_days",
        AssistantLossAnalysisVocabulary.ParamMonthDaysDesc,
        false);

    // ── P1-05 质量分析工具参数 ──
    private static AssistantToolParam QualityPeriod { get; } = new(
        "period", AssistantQualityVocabulary.ParamPeriod, false);

    private static AssistantToolParam QualityDevice { get; } = new(
        "device", AssistantQualityVocabulary.ParamDevice, false);

    private static AssistantToolParam QualityProduct { get; } = new(
        "product", AssistantQualityVocabulary.ParamProduct, false);

    private static AssistantToolParam QualityBatch { get; } = new(
        "batch", AssistantQualityVocabulary.ParamBatch, false);

    private static AssistantToolParam QualityRecipe { get; } = new(
        "recipe", AssistantQualityVocabulary.ParamRecipe, false);

    private static AssistantToolParam QualityShift { get; } = new(
        "shift", AssistantQualityVocabulary.ParamShift, false);

    private static AssistantToolParam QualityDefect { get; } = new(
        "defect", AssistantQualityVocabulary.ParamDefect, false);

    private static AssistantToolParam QualityItem { get; } = new(
        "item", AssistantQualityVocabulary.ParamItem, false);

    private static AssistantToolParam QualityKeyword { get; } = new(
        "keyword", AssistantQualityVocabulary.ParamKeyword, false);

    private static AssistantToolParam QualityStatus { get; } = new(
        "status", AssistantQualityVocabulary.ParamStatus, false);

    private static AssistantToolParam QualityLimit { get; } = new(
        "limit", AssistantQualityVocabulary.ParamLimit, false);

    /// <summary>不在工具清单里、但会被直接调用的工具权限（默认拒绝，fail-closed）。</summary>
    private static readonly IReadOnlyDictionary<string, UserRole?> SpecialRoles =
        new Dictionary<string, UserRole?>(StringComparer.OrdinalIgnoreCase)
        {
            [AssistantActionPolicy.ToolExecuteSql] = UserRole.Admin,
        };

    public static IReadOnlyList<AssistantToolSpec> All { get; } =
    [
        Tool(null, "render_chart", "图表", "把查到的数据画成图表显示在回答气泡里。用户要求画图、看趋势、对比或占比时调用；labels 和 values 必须取自本次查询工具的结果，按原顺序填。", ChartType, ChartTitle, ChartLabels, ChartSeries),
        Tool(null, "query_output", "产量", "查询产量和合格率。", Period, Device),
        Tool(null, "query_alarm_duration", "报警时长", "查询状态为报警的小时。", Period, Device),
        Tool(null, "query_oee", "OEE", "按时间窗查询每台设备的 OEE：良品率、性能率、开动率、综合 OEE，以及合格和不良件数、运行和报警时长。", Period, Device),
        Tool(null, "query_downtime", "停机", "按时间窗查询停机：停机时长（报警加待机）、运行、报警、待机、离线时长，以及最长的停机报警。", Period, Device),
        Tool(null, "query_alarm_diagnosis", AssistantDiagnosisVocabulary.ToolTitleDiagnosis, AssistantDiagnosisVocabulary.ToolDescDiagnosis, Period, Device),
        Tool(null, AssistantActionPolicy.ToolQueryShiftReport, AssistantShiftReportVocabulary.ToolTitleQueryReport, AssistantShiftReportPromptVocabulary.ToolDescQueryReport, ShiftReportPeriod),
        Tool(null, AssistantActionPolicy.ToolExportShiftReport, AssistantShiftReportVocabulary.ToolTitleExportReport, AssistantShiftReportPromptVocabulary.ToolDescExportReport, ShiftReportPeriod, ShiftReportFormat),
        Tool(null, "list_alarms", "报警记录", "列出报警的触发和恢复，以及当前还没恢复的报警。", Period, Device),
        Tool(null, "list_status", "状态记录", "列出运行、报警、暂停、离线的状态切换。", Period, Device),
        Tool(null, "list_defects", "缺陷", "查询这段时间的缺陷件数。", Period, Device),
        Tool(null, AssistantQualityVocabulary.ToolQualityOverview, AssistantQualityVocabulary.TitleQualityOverview, AssistantQualityVocabulary.DescQualityOverview, QualityPeriod, QualityDevice),
        Tool(null, AssistantQualityVocabulary.ToolQueryInspections, AssistantQualityVocabulary.TitleQueryInspections, AssistantQualityVocabulary.DescQueryInspections, QualityPeriod, QualityDevice, QualityProduct, QualityBatch, QualityStatus, QualityKeyword, QualityLimit),
        Tool(null, AssistantQualityVocabulary.ToolQueryNcr, AssistantQualityVocabulary.TitleQueryNcr, AssistantQualityVocabulary.DescQueryNcr, QualityPeriod, QualityDevice, QualityProduct, QualityBatch, QualityDefect, QualityStatus, QualityKeyword, QualityLimit),
        Tool(null, AssistantQualityVocabulary.ToolDefectPareto, AssistantQualityVocabulary.TitleDefectPareto, AssistantQualityVocabulary.DescDefectPareto, QualityPeriod, QualityDevice, QualityShift, QualityDefect, QualityLimit),
        Tool(null, AssistantQualityVocabulary.ToolQualityTrend, AssistantQualityVocabulary.TitleQualityTrend, AssistantQualityVocabulary.DescQualityTrend, QualityPeriod, QualityDevice, QualityShift, QualityProduct),
        Tool(null, AssistantQualityVocabulary.ToolAnalyzeSpc, AssistantQualityVocabulary.TitleAnalyzeSpc, AssistantQualityVocabulary.DescAnalyzeSpc, QualityPeriod, QualityDevice, QualityItem, QualityProduct, QualityBatch, QualityLimit),
        Tool(null, AssistantQualityVocabulary.ToolAnalyzeCpk, AssistantQualityVocabulary.TitleAnalyzeCpk, AssistantQualityVocabulary.DescAnalyzeCpk, QualityPeriod, QualityDevice, QualityItem, QualityProduct, QualityBatch, QualityLimit),
        Tool(null, AssistantQualityVocabulary.ToolCompareRecipe, AssistantQualityVocabulary.TitleCompareRecipe, AssistantQualityVocabulary.DescCompareRecipe, QualityPeriod, QualityDevice, QualityRecipe, QualityProduct, QualityShift, QualityLimit),
        Tool(null, AssistantQualityVocabulary.ToolCompareShift, AssistantQualityVocabulary.TitleCompareShift, AssistantQualityVocabulary.DescCompareShift, QualityPeriod, QualityDevice, QualityShift, QualityLimit),
        Tool(null, AssistantQualityVocabulary.ToolTraceBatch, AssistantQualityVocabulary.TitleTraceBatch, AssistantQualityVocabulary.DescTraceBatch, QualityPeriod, QualityDevice, QualityBatch, QualityProduct, QualityDefect, QualityKeyword, QualityLimit),
        Tool(null, AssistantQualityVocabulary.ToolDiagnoseRise, AssistantQualityVocabulary.TitleDiagnoseRise, AssistantQualityVocabulary.DescDiagnoseRise, QualityPeriod, QualityDevice, QualityProduct, QualityShift),
        Tool(null, "list_work_orders", "工单", "查询工单进度，并对进行中工单做延期预测：预计完成时间、延期分钟、风险因素与预测区间；用今天已完成工单回放评估预测误差。", Device),
        Tool(null, "list_snapshots", "产量快照", "列出产量快照。", Period, Device),
        Tool(null, "list_runtime", "当前运行", "查询当前班次、配方、性能率、开动率和综合 OEE。", Device),
        Tool(null, "list_barcodes", "条码", "查询条码记录。", Period),
        Tool(UserRole.Admin, "list_accounts", "账号", "查询账号。"),
        Tool(null, "list_audit", "审计", "查询审计。", Period),
        Tool(UserRole.Engineer, "list_addresses", "设备地址", "查询设备点位地址。"),
        Tool(UserRole.Engineer, "list_device_config", "设备配置", "查询设备配置：机型、连接档案、目标产能、复位地址和各类点位数量，以及各连接档案的 PLC 品牌、地址、端口和超时。", Device),
        Tool(UserRole.Engineer, "list_recipes", "配方", "查询配方库：配方名称、适用机型、各参数项的值、范围和单位；带设备名时只看适合这台设备机型的配方。", Device),
        Tool(UserRole.Admin, "list_config", "系统配置", "查询系统配置：采集参数、运行与显示设置、日报设置、班次、KPI 阈值、授权状态和 AI 模型配置（密钥只显示是否已配置）。"),
        Tool(UserRole.Admin, "read_log", "运行日志", "读取本机运行日志：按日期取一份日志（默认最近一份），可按级别和关键词筛选，从新到旧显示最近一段。只读。", LogDate, LogLevel, Keyword),
        Tool(UserRole.Engineer, "list_exports", "导出文件", "列出本机数据目录下 Exports（历史查询导出）和 Reports（自动日报）里的文件名称、大小和修改时间。只读。"),
        Tool(UserRole.Engineer, "read_export", "读取导出文件", "读取一个导出文件的内容：CSV、JSON、TXT、MD 等文本文件显示开头若干行，可用关键词筛选；PDF 等非文本文件只返回文件名、大小和修改时间。只读。", ExportName, Keyword),
        Tool(null, "read_manual", "使用手册", "读取内置用户使用手册：留空列出手册目录；带 topic 按章节标题或正文关键词返回匹配的章节内容。所有角色可读。", ManualTopic),
        Tool(null, AssistantActionPolicy.ToolSearchKnowledge, AssistantKnowledgeVocabulary.ToolTitleSearch, AssistantKnowledgeVocabulary.ToolDescSearch, KnowledgeQuery, KnowledgeDevice, KnowledgeModel, KnowledgeVersion, KnowledgeDocType),
        Tool(null, "query_maintenance_assistant", "设备维修知识助手", "结合设备型号、报警代码、适用手册版本与历史维修案例给出带依据和适用条件的维修建议。", KnowledgeQuery, KnowledgeDevice, KnowledgeModel, KnowledgeVersion),
        Tool(null, "query_line_bottleneck", "整线瓶颈分析", "结合设备拓扑、运行状态、报警时序、过站记录、缓存区状态和末站产量分析整线瓶颈、等待上游、缓存区收益及优先改善设备。", Period),
        Tool(null, AssistantActionPolicy.ToolListKnowledge, AssistantKnowledgeVocabulary.ToolTitleList, AssistantKnowledgeVocabulary.ToolDescList, KnowledgeDevice, KnowledgeModel, KnowledgeVersion, KnowledgeDocType),
        Tool(UserRole.Engineer, AssistantActionPolicy.ToolImportKnowledge, AssistantKnowledgeVocabulary.ToolTitleImport, AssistantKnowledgeVocabulary.ToolDescImport, KnowledgePath, KnowledgeDevice, KnowledgeModel, KnowledgeVersion, KnowledgeDocType, KnowledgeTitle),
        Tool(UserRole.Engineer, AssistantActionPolicy.ToolDeleteKnowledge, AssistantKnowledgeVocabulary.ToolTitleDelete, AssistantKnowledgeVocabulary.ToolDescDelete, KnowledgeId),
        Tool(null, AssistantActionPolicy.ToolQueryFaultExperience, AssistantFaultExperienceVocabulary.ToolTitleQuery, AssistantFaultExperienceVocabulary.ToolDescQuery, Period, FaultDevice),
        Tool(null, AssistantActionPolicy.ToolListFaultCases, AssistantFaultExperienceVocabulary.ToolTitleList, AssistantFaultExperienceVocabulary.ToolDescList, FaultDevice, FaultStatus, Period),
        Tool(UserRole.Engineer, AssistantActionPolicy.ToolRecordRepairAction, AssistantFaultExperienceVocabulary.ToolTitleAction, AssistantFaultExperienceVocabulary.ToolDescAction, FaultCaseId, FaultDevice, FaultAction, FaultTechnician, FaultDuration, FaultNotes),
        Tool(UserRole.Engineer, AssistantActionPolicy.ToolRecordRepairResult, AssistantFaultExperienceVocabulary.ToolTitleResult, AssistantFaultExperienceVocabulary.ToolDescResult, FaultCaseId, FaultDevice, FaultCause, FaultSolution, FaultRecovered, FaultDuration, FaultNotes),
        Tool(null, AssistantActionPolicy.ToolSubmitCaseFeedback, AssistantFaultExperienceVocabulary.ToolTitleFeedback, AssistantFaultExperienceVocabulary.ToolDescFeedback, FaultCaseId, FaultDevice, FaultVerdict, FaultComment),
        Tool(UserRole.Admin, "query_sql", "SQL 查询", "在指定 SQLite 数据库上执行一条只读 SELECT / WITH 查询，最多返回 200 行。需要先看表名和字段时，查该库的 sqlite_master（如 SELECT name, sql FROM sqlite_master WHERE type='table'）。", Database, Sql),
        Tool(UserRole.Engineer, AssistantActionPolicy.ToolCreateMaintenanceOrder, AssistantActionVocabulary.ToolTitleMaintenanceOrder, AssistantActionVocabulary.ToolDescMaintenanceOrder, ActionDeviceRequired, ActionTitle, ActionDescription, ActionPriority),
        Tool(UserRole.Engineer, AssistantActionPolicy.ToolAddMaintenanceNote, AssistantActionVocabulary.ToolTitleMaintenanceNote, AssistantActionVocabulary.ToolDescMaintenanceNote, OrderId, Device, Note),
        Tool(UserRole.Engineer, AssistantActionPolicy.ToolCreateQualityInvestigation, AssistantActionVocabulary.ToolTitleQualityInvestigation, AssistantActionVocabulary.ToolDescQualityInvestigation, ActionDeviceRequired, Issue, ActionDescription, Severity),
        Tool(null, AssistantActionPolicy.ToolSaveAnalysisReport, AssistantActionVocabulary.ToolTitleAnalysisReport, AssistantActionVocabulary.ToolDescAnalysisReport, ActionTitle, ReportContent, Device, Period),
        Tool(null, AssistantActionPolicy.ToolSubmitDiagnosisFeedback, AssistantDiagnosisVocabulary.ToolTitleFeedback, AssistantDiagnosisVocabulary.ToolDescFeedback, DiagnosisCause, DiagnosisIncident, DiagnosisNotes, Device),
        Tool(UserRole.Engineer, AssistantActionPolicy.ToolCreateFollowupTask, AssistantActionVocabulary.ToolTitleFollowupTask, AssistantActionVocabulary.ToolDescFollowupTask, ActionTitle, ActionDescription, Device, DueDate, Assignee),
        Tool(null, "web_search", "联网搜索", "联网搜索公开资料，返回若干条结果的标题、链接和摘要。用户问到本机看板数据之外的信息（新闻、标准规范、技术资料、常识等）时调用；摘要只是线索，需要细节时再用 web_fetch 打开链接。", WebQuery),
        Tool(null, "web_fetch", "网页读取", "打开一个公网网页并读取正文文本（只带前面一段）。用于读取用户给出的链接或 web_search 结果里的链接；只能访问公网 http/https 地址。", WebUrl),
        Tool(null, AssistantActionPolicy.ToolSaveMemory, AssistantMemoryVocabulary.TitleSaveMemory, AssistantMemoryVocabulary.DescSaveMemory, MemoryKind, MemoryContent, MemoryDevice, MemoryTopic, MemoryMetric, MemoryChartType),
        Tool(null, AssistantActionPolicy.ToolFollowTopic, AssistantMemoryVocabulary.TitleFollowTopic, AssistantMemoryVocabulary.DescFollowTopic, WatchDevice, WatchTopic, WatchQueryTool, WatchQueryArgs),
        Tool(null, AssistantActionPolicy.ToolListMemories, AssistantMemoryVocabulary.TitleListMemories, AssistantMemoryVocabulary.DescListMemories, MemoryListKind, MemoryDevice),
        Tool(null, AssistantActionPolicy.ToolForgetMemory, AssistantMemoryVocabulary.TitleForgetMemory, AssistantMemoryVocabulary.DescForgetMemory, MemoryId),
        Tool(null, AssistantActionPolicy.ToolAnalyzeCapacityLoss, AssistantLossAnalysisVocabulary.ToolTitleCapacity, AssistantLossAnalysisVocabulary.ToolDescCapacity, LossPeriod, LossDevice),
        Tool(null, AssistantActionPolicy.ToolAnalyzeQualityLoss, AssistantLossAnalysisVocabulary.ToolTitleQuality, AssistantLossAnalysisVocabulary.ToolDescQuality, LossPeriod, LossDevice),
        Tool(null, AssistantActionPolicy.ToolAnalyzeSpeedLoss, AssistantLossAnalysisVocabulary.ToolTitleSpeed, AssistantLossAnalysisVocabulary.ToolDescSpeed, LossPeriod, LossDevice),
        Tool(null, AssistantActionPolicy.ToolAnalyzeIdleLoss, AssistantLossAnalysisVocabulary.ToolTitleIdle, AssistantLossAnalysisVocabulary.ToolDescIdle, LossPeriod, LossDevice),
        Tool(null, AssistantActionPolicy.ToolRankImprovementOpportunities, AssistantLossAnalysisVocabulary.ToolTitleRank, AssistantLossAnalysisVocabulary.ToolDescRank, LossPeriod, LossDevice, LossUnitProfit, LossMonthDays),
        Tool(null, AssistantActionPolicy.ToolEstimateImprovementBenefit, AssistantLossAnalysisVocabulary.ToolTitleBenefit, AssistantLossAnalysisVocabulary.ToolDescBenefit, LossPeriod, LossDevice, LossUnitProfit, LossMonthDays),
    ];

    /// <summary>
    /// 权限必须在注册工具时显式声明：requiredRole 没有默认值，新工具无法悄悄获得「所有角色可读」。
    /// null 表示对所有角色开放，但仍需显式写 null。
    /// </summary>
    private static AssistantToolSpec Tool(
        UserRole? requiredRole,
        string name,
        string title,
        string description,
        params AssistantToolParam[] parameters)
        => new(name, title, description, parameters, requiredRole);

    /// <summary>
    /// 审计、手册、联网搜索、业务查询与 L1 保存分析报告所有角色都能读；账号、系统配置、运行日志和只读 SQL 只给管理员，
    /// 点位地址、设备配置、配方、导出文件和需要审批的业务写入工具只给工程师及以上。
    /// 未声明权限的工具按最小权限回落到管理员（不默认放开）。
    /// </summary>
    public static UserRole? RequiredRole(string name)
    {
        var spec = All.FirstOrDefault(tool => string.Equals(tool.Name, name, StringComparison.OrdinalIgnoreCase));
        if (spec != null)
            return spec.RequiredRole;
        return SpecialRoles.TryGetValue(name ?? "", out var role) ? role : UserRole.Admin;
    }

    public static bool IsAllowed(string name, UserRole role)
    {
        if (!All.Any(tool => string.Equals(tool.Name, name, StringComparison.Ordinal)))
            return false;
        var required = RequiredRole(name);
        return required == null || role.AtLeast(required.Value);
    }

    public static IReadOnlyList<AssistantToolSpec> ForRole(UserRole role)
        => All.Where(tool => IsAllowed(tool.Name, role) && AssistantActionPolicy.IsToolAvailable(tool.Name)).ToList();

    /// <summary>界面显示用的本地化工具标题；缺失翻译时回退工具目录里的中文主题词。</summary>
    public static string DisplayTitle(string? toolName)
    {
        var name = toolName ?? "";
        var spec = All.FirstOrDefault(tool => string.Equals(tool.Name, name, StringComparison.OrdinalIgnoreCase));
        return spec is null ? name : Strings.S("AssistantToolTitle_" + spec.Name, spec.Title);
    }
}

public static class AssistantToolQuestions
{
    public static string ForMetric(string tool, string? period, string? device, string userQuestion)
    {
        var metric = tool == "query_alarm_duration" ? "报警时长" : "产量";
        var when = string.IsNullOrWhiteSpace(period) ? "" : period.Trim();
        var who = string.IsNullOrWhiteSpace(device) ? "" : device.Trim();
        if (who is "全厂" or "整个厂")
            who = "";
        if (when.Length == 0 && who.Length == 0)
            return string.IsNullOrWhiteSpace(userQuestion) ? "今天的" + metric : userQuestion.Trim();
        if (when.Contains("产量", StringComparison.Ordinal)
            || when.Contains("合格率", StringComparison.Ordinal)
            || when.Contains("报警时长", StringComparison.Ordinal))
            return who.Length == 0 ? when : who + when;
        var head = who.Length == 0 ? when : who + when;
        return head + "的" + metric;
    }
}

public static class AssistantToolXml
{
    private static readonly Regex FunctionPattern = new(
        "<function\\s+name=\"([^\"]+)\">(.*?)</function>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ParamPattern = new(
        "<param\\s+name=\"([^\"]+)\">(.*?)</param>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static IReadOnlyList<AssistantToolCall> ReadCalls(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("<function", StringComparison.Ordinal))
            return [];
        var calls = new List<AssistantToolCall>();
        var index = 0;
        foreach (Match function in FunctionPattern.Matches(text))
        {
            var arguments = new Dictionary<string, string>();
            foreach (Match param in ParamPattern.Matches(function.Groups[2].Value))
            {
                var value = param.Groups[2].Value.Trim();
                const string start = "<![CDATA[";
                if (value.StartsWith(start, StringComparison.Ordinal) && value.EndsWith("]]>", StringComparison.Ordinal))
                    value = value[start.Length..^3];
                arguments[param.Groups[1].Value.Trim()] = value;
            }

            calls.Add(new AssistantToolCall(
                "call_" + index,
                function.Groups[1].Value.Trim(),
                JsonSerializer.Serialize(arguments)));
            index++;
        }

        return calls;
    }
}

public interface IAssistantToolBroker
{
    IReadOnlyList<AssistantToolSpec> Tools { get; }

    string Execute(
        string name,
        string argumentsJson,
        DateTime now,
        string? selectedDeviceName,
        string userQuestion,
        CancellationToken cancellationToken);

    /// <summary>异步执行工具。默认实现兼容旧的同步测试替身，真实 Broker 全链路异步。</summary>
    Task<string> ExecuteAsync(
        string name,
        string argumentsJson,
        DateTime now,
        string? selectedDeviceName,
        string userQuestion,
        CancellationToken cancellationToken)
        => Task.FromResult(Execute(name, argumentsJson, now, selectedDeviceName, userQuestion, cancellationToken));
}

public sealed class AssistantToolBroker : IAssistantToolBroker, IAssistantEvidenceScope
{
    private static readonly AsyncLocal<AssistantEvidenceStore?> CurrentEvidence = new();

    public AssistantEvidenceStore? Current => CurrentEvidence.Value;

    public void Begin(AssistantEvidenceStore store) => CurrentEvidence.Value = store;

    public void End() => CurrentEvidence.Value = null;

    /// <summary>单次工具结果的字符上限。再长就截断，避免一轮查询把上下文撑满。</summary>
    public const int MaxResultChars = 1500;

    /// <summary>联网工具（搜索摘要 / 网页正文）的字符上限，比本机查询结果放宽一些。</summary>
    public const int MaxWebResultChars = 4200;

    /// <summary>质量分析单项工具的字符上限（含置信区间与口径提示）。</summary>
    public const int MaxQualityAnalysisResultChars = 2400;

    /// <summary>不良率升高 8 步综合排查的字符上限，避免关键步骤被分页摘要截断。</summary>
    public const int MaxQualityDiagnosisResultChars = 6000;

    /// <summary>生产损失与收益估算工具字符上限，保证估算前提不被分页摘要截断。</summary>
    public const int MaxLossAnalysisResultChars = 3200;

    private readonly IAssistantQueryEngine _engine;
    private readonly IAssistantFactSheet _facts;
    private readonly IAuthorizationService _authorization;
    private readonly IAssistantSqlExecutor? _sql;
    private readonly IAssistantFileReader? _files;
    private readonly IAssistantWebTools? _web;
    private readonly IAssistantActionService? _actions;
    private readonly AssistantMemoryService? _memory;
    private readonly RootCauseAnalyzer? _diagnosis;
    private readonly AssistantQueryCache? _cache;
    private readonly KnowledgeBaseService? _knowledge;
    private readonly FaultExperienceService? _faultExperience;
    private readonly AssistantReportRepository? _reports;
    private readonly ProductionLossAnalyzer? _lossAnalysis;
    private readonly QualityAnalysisService? _qualityAnalysis;
    private readonly DeviceMaintenanceAssistantService? _maintenanceAssistant;
    private readonly LineBottleneckAnalyzerService? _lineBottleneck;

    public AssistantToolBroker(
        IAssistantQueryEngine engine,
        IAssistantFactSheet facts,
        IAuthorizationService authorization,
        IAssistantSqlExecutor? sql = null,
        IAssistantFileReader? files = null,
        IAssistantWebTools? web = null,
        IAssistantActionService? actions = null,
        AssistantMemoryService? memory = null,
        RootCauseAnalyzer? diagnosis = null,
        AssistantQueryCache? cache = null,
        KnowledgeBaseService? knowledge = null,
        FaultExperienceService? faultExperience = null,
        AssistantReportRepository? reports = null,
        ProductionLossAnalyzer? lossAnalysis = null,
        QualityAnalysisService? qualityAnalysis = null,
        DeviceMaintenanceAssistantService? maintenanceAssistant = null,
        LineBottleneckAnalyzerService? lineBottleneck = null)
    {
        _engine = engine;
        _facts = facts;
        _authorization = authorization;
        _sql = sql;
        _files = files;
        _web = web;
        _actions = actions;
        _memory = memory;
        _diagnosis = diagnosis;
        _cache = cache;
        _knowledge = knowledge;
        _faultExperience = faultExperience;
        _reports = reports;
        _lossAnalysis = lossAnalysis;
        _qualityAnalysis = qualityAnalysis;
        _maintenanceAssistant = maintenanceAssistant;
        _lineBottleneck = lineBottleneck;
    }

    public IReadOnlyList<AssistantToolSpec> Tools => AssistantToolCatalog.ForRole(CurrentRole);

    /// <summary>同步门面：供现有测试与同步调用点使用；问答主链路使用 ExecuteAsync。</summary>
    public string Execute(
        string name,
        string argumentsJson,
        DateTime now,
        string? selectedDeviceName,
        string userQuestion,
        CancellationToken cancellationToken)
        => ExecuteAsync(name, argumentsJson, now, selectedDeviceName, userQuestion, cancellationToken)
            .GetAwaiter().GetResult();

    public async Task<string> ExecuteAsync(
        string name,
        string argumentsJson,
        DateTime now,
        string? selectedDeviceName,
        string userQuestion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var required = AssistantToolCatalog.RequiredRole(name);
        if (required != null && !CurrentRole.AtLeast(required.Value))
            return "没有权限查询这项。";
        var decision = AssistantActionPolicy.DecideTool(name);
        if (!decision.Allowed)
            return string.Format(AssistantActionVocabulary.ToolForbidden, name, decision.Reason);
        if (!AssistantToolCatalog.IsAllowed(name, CurrentRole))
            return "没有权限查询这项。";
        try
        {
            var cacheable = _cache != null && AssistantQueryCache.IsCacheable(name);
            if (cacheable && _cache!.TryGet(name, argumentsJson, selectedDeviceName, now, out var cached))
                return cached;
            var (period, device) = ReadArgs(argumentsJson);
            string text;
            if (name is "web_search" or "web_fetch")
                text = await ExecuteWebAsync(name, argumentsJson, cancellationToken).ConfigureAwait(false);
            else
                text = await Task.Run(
                    () => ExecuteLocal(name, argumentsJson, now, selectedDeviceName, userQuestion, period, device, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
            var maxChars = name is "web_search" or "web_fetch" ? MaxWebResultChars
                : IsLossAnalysisTool(name) ? MaxLossAnalysisResultChars
                : name == AssistantQualityVocabulary.ToolDiagnoseRise ? MaxQualityDiagnosisResultChars
                : IsQualityAnalysisTool(name) ? MaxQualityAnalysisResultChars
                : MaxResultChars;
            var limited = Limit(text, maxChars, name);
            if (cacheable)
                _cache!.Set(name, argumentsJson, selectedDeviceName, now, limited);
            return limited;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return DescribeFailure(name, ex, cancellationToken);
        }
    }

    private string ExecuteLocal(
        string name,
        string argumentsJson,
        DateTime now,
        string? selectedDeviceName,
        string userQuestion,
        string period,
        string device,
        CancellationToken cancellationToken)
        => name switch
        {
            "query_output" or "query_alarm_duration" => Metric(name, period, device, userQuestion, now, selectedDeviceName, cancellationToken),
            "query_alarm_diagnosis" => Diagnosis(period, device, now, selectedDeviceName),
            AssistantActionPolicy.ToolAnalyzeCapacityLoss
                or AssistantActionPolicy.ToolAnalyzeQualityLoss
                or AssistantActionPolicy.ToolAnalyzeSpeedLoss
                or AssistantActionPolicy.ToolAnalyzeIdleLoss
                => LossAnalysis(name, argumentsJson, now, selectedDeviceName),
            AssistantActionPolicy.ToolRankImprovementOpportunities
                or AssistantActionPolicy.ToolEstimateImprovementBenefit
                => ImprovementAnalysis(name, argumentsJson, now, selectedDeviceName),
            AssistantActionPolicy.ToolQueryShiftReport => QueryShiftReport(period, now),
            AssistantActionPolicy.ToolExportShiftReport => ExportShiftReport(argumentsJson, now),
            "query_sql" or "execute_sql" => ExecuteSql(name, argumentsJson, cancellationToken),
            AssistantActionPolicy.ToolCreateMaintenanceOrder
                or AssistantActionPolicy.ToolAddMaintenanceNote
                or AssistantActionPolicy.ToolCreateQualityInvestigation
                or AssistantActionPolicy.ToolSaveAnalysisReport
                or AssistantActionPolicy.ToolSubmitDiagnosisFeedback
                or AssistantActionPolicy.ToolImportKnowledge
                or AssistantActionPolicy.ToolDeleteKnowledge
                or AssistantActionPolicy.ToolRecordRepairAction
                or AssistantActionPolicy.ToolRecordRepairResult
                or AssistantActionPolicy.ToolSubmitCaseFeedback
                or AssistantActionPolicy.ToolCreateFollowupTask => ExecuteAction(name, argumentsJson, now, selectedDeviceName, cancellationToken),
            "read_log" or "list_exports" or "read_export" or "read_manual" => ReadFile(name, argumentsJson),
            AssistantActionPolicy.ToolSearchKnowledge => SearchKnowledge(argumentsJson, selectedDeviceName),
            "query_maintenance_assistant" => QueryMaintenanceAssistant(argumentsJson, now, selectedDeviceName),
            "query_line_bottleneck" => QueryLineBottleneck(argumentsJson, now),
            AssistantActionPolicy.ToolListKnowledge => ListKnowledge(argumentsJson, selectedDeviceName),
            AssistantActionPolicy.ToolQueryFaultExperience => QueryFaultExperience(now, period, device, selectedDeviceName),
            AssistantActionPolicy.ToolListFaultCases => ListFaultCases(argumentsJson, now, selectedDeviceName),
            AssistantActionPolicy.ToolSaveMemory or AssistantActionPolicy.ToolFollowTopic
                or AssistantActionPolicy.ToolListMemories or AssistantActionPolicy.ToolForgetMemory
                => ExecuteMemory(name, argumentsJson, now, selectedDeviceName),
            "render_chart" => AssistantChartFactory.Describe(argumentsJson),
            _ when IsQualityAnalysisTool(name) => QualityAnalysis(name, argumentsJson, now, selectedDeviceName),
            _ => _facts.ReadSection(name, now, selectedDeviceName, period, device, CurrentEvidence.Value),
        };

    /// <summary>P1-05 质量分析工具集合（10 个专项工具 + 不良率升高综合排查）。</summary>
    public static bool IsQualityAnalysisTool(string? name)
        => !string.IsNullOrWhiteSpace(name)
           && Array.IndexOf(AssistantQualityVocabulary.ToolNames, name) >= 0;

    /// <summary>执行质量分析工具；服务缺失时给出明确提示而不是静默无结果。</summary>
    private string QualityAnalysis(string name, string argumentsJson, DateTime now, string? selectedDeviceName)
        => _qualityAnalysis != null
            ? _qualityAnalysis.Execute(name, argumentsJson, now, selectedDeviceName)
            : AssistantQualityVocabulary.ServiceUnavailable;

    /// <summary>把异常按超时 / 网络 / 权限 / 条件无效 / 查询失败分类，避免全部混成「没有查到」。</summary>
    internal static string DescribeFailure(string tool, Exception ex, CancellationToken cancellationToken)
    {
        if (ex is TimeoutException || ex is TaskCanceledException && !cancellationToken.IsCancellationRequested)
            return $"{tool} 查询超时 / Query timed out: source data did not return in time; narrow the time range or keywords and retry.";
        if (ex is HttpRequestException)
            return $"{tool} 联网查询失败（网络或服务不可用）/ Web query failed: network or service unavailable ({ex.Message}).";
        if (ex is UnauthorizedAccessException)
            return $"{tool} 没有权限访问这项数据 / Permission denied for this data.";
        if (ex is ArgumentException or InvalidOperationException)
            return $"{tool} 查询条件无效 / Invalid query condition: {ex.Message}";
        return $"{tool} 查询失败 / Query failed: {ex.Message}";
    }

    private UserRole CurrentRole
        => _authorization.IsInRole(UserRole.Admin) ? UserRole.Admin
        : _authorization.IsInRole(UserRole.Engineer) ? UserRole.Engineer
        : UserRole.Operator;

    private string Metric(
        string name,
        string period,
        string device,
        string userQuestion,
        DateTime now,
        string? selectedDeviceName,
        CancellationToken cancellationToken)
    {
        var question = AssistantToolQuestions.ForMetric(name, period, device, userQuestion);
        var text = _engine.Answer(now, question, selectedDeviceName, cancellationToken);
        return text;
    }

    private string Diagnosis(string period, string device, DateTime now, string? selectedDeviceName)
    {
        if (_diagnosis == null)
            return AssistantDiagnosisVocabulary.ToolDescDiagnosis;
        var report = _diagnosis.Analyze(now, device, period, selectedDeviceName);
        return AssistantDiagnosisVocabulary.FormatReport(report);
    }

    private string LossAnalysis(string name, string argumentsJson, DateTime now, string? selectedDeviceName)
    {
        if (_lossAnalysis == null)
            return AssistantLossAnalysisVocabulary.NoDevices;
        var (period, device) = ReadArgs(argumentsJson);
        var kind = name switch
        {
            AssistantActionPolicy.ToolAnalyzeCapacityLoss => ProductionLossKind.Capacity,
            AssistantActionPolicy.ToolAnalyzeQualityLoss => ProductionLossKind.Quality,
            AssistantActionPolicy.ToolAnalyzeSpeedLoss => ProductionLossKind.Speed,
            AssistantActionPolicy.ToolAnalyzeIdleLoss => ProductionLossKind.Idle,
            _ => ProductionLossKind.Capacity,
        };
        return _lossAnalysis.Analyze(kind, now, period, device, selectedDeviceName);
    }

    private string ImprovementAnalysis(string name, string argumentsJson, DateTime now, string? selectedDeviceName)
    {
        if (_lossAnalysis == null)
            return AssistantLossAnalysisVocabulary.NoDevices;
        var (period, device) = ReadArgs(argumentsJson);
        var profitText = ArgValue(argumentsJson, "unit_profit").Trim();
        decimal? unitProfit = null;
        if (profitText.Length > 0)
        {
            if (!decimal.TryParse(profitText, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
                || parsed <= 0)
                return AssistantLossAnalysisVocabulary.InvalidUnitProfit;
            unitProfit = parsed;
        }
        var daysText = ArgValue(argumentsJson, "month_days").Trim();
        int? monthDays = null;
        if (daysText.Length > 0)
        {
            if (!int.TryParse(daysText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedDays)
                || parsedDays < 1 || parsedDays > 31)
                return AssistantLossAnalysisVocabulary.InvalidMonthDays;
            monthDays = parsedDays;
        }
        if (name == AssistantActionPolicy.ToolRankImprovementOpportunities)
        {
            var ranking = _lossAnalysis.Rank(now, period, device, selectedDeviceName, unitProfit, monthDays);
            return _lossAnalysis.FormatRank(ranking);
        }
        var estimate = _lossAnalysis.EstimateBenefit(now, period, device, selectedDeviceName, unitProfit, monthDays);
        return _lossAnalysis.FormatBenefit(estimate);
    }

    private string SearchKnowledge(string argumentsJson, string? selectedDeviceName)
    {
        if (_knowledge == null)
            return AssistantKnowledgeVocabulary.NotConfigured;
        if (!AssistantKnowledgeVocabulary.TryParseDocType(Arg(argumentsJson, "doc_type"), out var docType))
            return AssistantKnowledgeVocabulary.FormatDocTypeInvalid(Arg(argumentsJson, "doc_type"));
        var device = AssistantKnowledgeVocabulary.ResolveDeviceFilter(Arg(argumentsJson, "device"), selectedDeviceName);
        var result = _knowledge.Search(new KnowledgeSearchRequest(
            Arg(argumentsJson, "query"),
            "",
            device,
            Arg(argumentsJson, "model"),
            Arg(argumentsJson, "version"),
            docType));
        return AssistantKnowledgeVocabulary.FormatSearchResult(result);
    }

    private string QueryMaintenanceAssistant(string argumentsJson, DateTime now, string? selectedDeviceName)
    {
        if (_maintenanceAssistant == null)
            return AssistantKnowledgeVocabulary.NotConfigured;
        var result = _maintenanceAssistant.Assist(new MaintenanceAssistRequest(
            Query: Arg(argumentsJson, "query"),
            DeviceName: Arg(argumentsJson, "device"),
            SelectedDeviceName: selectedDeviceName,
            DeviceModel: Arg(argumentsJson, "model"),
            Version: Arg(argumentsJson, "version")), now);
        return result.FormatReport();
    }

    private string QueryLineBottleneck(string argumentsJson, DateTime now)
    {
        if (_lineBottleneck == null)
            return "整线瓶颈分析服务未配置。";
        var period = Arg(argumentsJson, "period");
        var from = now.Date;
        var to = now;
        if (!string.IsNullOrWhiteSpace(period))
        {
            var windows = AssistantQuery.ReadWindows(period, now);
            if (windows.Count > 0)
            {
                from = windows.Min(w => w.From);
                to = windows.Max(w => w.To);
            }
        }
        return _lineBottleneck.Analyze(new LineBottleneckRequest(from, to)).FormatReport();
    }

    private string ListKnowledge(string argumentsJson, string? selectedDeviceName)
    {
        if (_knowledge == null)
            return AssistantKnowledgeVocabulary.NotConfigured;
        if (!AssistantKnowledgeVocabulary.TryParseDocType(Arg(argumentsJson, "doc_type"), out var docType))
            return AssistantKnowledgeVocabulary.FormatDocTypeInvalid(Arg(argumentsJson, "doc_type"));
        var device = AssistantKnowledgeVocabulary.ResolveDeviceFilter(Arg(argumentsJson, "device"), selectedDeviceName);
        var model = Arg(argumentsJson, "model");
        var version = Arg(argumentsJson, "version");
        var documents = _knowledge.List(null, device, model, version, docType);
        return AssistantKnowledgeVocabulary.FormatDocumentList(documents, _knowledge.CustomerId, device, model, version, docType);
    }

    private string QueryFaultExperience(DateTime now, string period, string device, string? selectedDeviceName)
    {
        if (_faultExperience == null)
            return AssistantFaultExperienceVocabulary.NotConfigured;
        var report = _faultExperience.Analyze(now, device, period, selectedDeviceName);
        return AssistantFaultExperienceVocabulary.FormatReport(report);
    }

    private string ListFaultCases(string argumentsJson, DateTime now, string? selectedDeviceName)
    {
        if (_faultExperience == null)
            return AssistantFaultExperienceVocabulary.NotConfigured;
        if (!AssistantFaultExperienceVocabulary.TryParseStatusFilter(Arg(argumentsJson, "status"), out var status))
            return AssistantFaultExperienceVocabulary.FormatStatusInvalid(Arg(argumentsJson, "status"));
        var device = AssistantKnowledgeVocabulary.ResolveDeviceFilter(Arg(argumentsJson, "device"), selectedDeviceName);
        var period = Arg(argumentsJson, "period");
        var cases = _faultExperience.ListCases(device, status, period, now);
        return AssistantFaultExperienceVocabulary.FormatCaseList(cases, _faultExperience.CustomerId, device, status);
    }

    private string ExecuteSql(string name, string argumentsJson, CancellationToken cancellationToken)
    {
        if (_sql == null)
            return "SQL 工具没有配置。";
        var (database, sql) = ReadSqlArgs(argumentsJson);
        return _sql.Execute(name, database, sql, cancellationToken);
    }

    private string ExecuteAction(
        string name,
        string argumentsJson,
        DateTime now,
        string? selectedDeviceName,
        CancellationToken cancellationToken)
    {
        if (_actions == null)
            return AssistantActionVocabulary.ActionNotConfigured;
        var result = _actions.Execute(name, argumentsJson, now, selectedDeviceName, CurrentRole, cancellationToken);
        _memory?.NoteAction(name, argumentsJson, result, now, selectedDeviceName);
        return result.Message;
    }

    private string ExecuteMemory(string name, string argumentsJson, DateTime now, string? selectedDeviceName)
    {
        if (_memory == null)
            return AssistantMemoryVocabulary.MemoryNotConfigured;
        try
        {
            return _memory.ExecuteTool(name, argumentsJson, now, selectedDeviceName);
        }
        catch (IOException)
        {
            return AssistantMemoryVocabulary.MemorySaveFailed;
        }
        catch (UnauthorizedAccessException)
        {
            return AssistantMemoryVocabulary.MemorySaveFailed;
        }
        catch (JsonException)
        {
            return AssistantMemoryVocabulary.MemorySaveFailed;
        }
    }

    private async Task<string> ExecuteWebAsync(string name, string argumentsJson, CancellationToken cancellationToken)
    {
        if (_web == null)
            return "联网工具没有配置。";
        return name == "web_search"
            ? await _web.SearchAsync(Arg(argumentsJson, "query"), cancellationToken).ConfigureAwait(false)
            : await _web.FetchAsync(Arg(argumentsJson, "url"), cancellationToken).ConfigureAwait(false);
    }

    private string ReadFile(string name, string argumentsJson)
    {
        if (_files == null)
            return "文件读取工具没有配置。";
        return name switch
        {
            "read_log" => _files.ReadLog(Arg(argumentsJson, "date"), Arg(argumentsJson, "level"), Arg(argumentsJson, "keyword")),
            "list_exports" => _files.ListExports(),
            "read_export" => _files.ReadExport(Arg(argumentsJson, "name"), Arg(argumentsJson, "keyword")),
            _ => _files.ReadManual(Arg(argumentsJson, "topic")),
        };
    }

    private static string Arg(string? json, string name)
    {
        if (string.IsNullOrWhiteSpace(json))
            return "";
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return "";
            return Text(document.RootElement, name);
        }
        catch (JsonException)
        {
            return "";
        }
    }

    private static (string Database, string Sql) ReadSqlArgs(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return ("", "");
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return ("", "");
            return (Text(document.RootElement, "database"), Text(document.RootElement, "sql"));
        }
        catch (JsonException)
        {
            return ("", "");
        }
    }

    private string QueryShiftReport(string period, DateTime now)
    {
        var repo = _reports;
        if (repo is null)
            return AssistantShiftReportVocabulary.QueryNoReport;
        var report = ResolveShiftReport(repo, period, now);
        return report is null
            ? AssistantShiftReportVocabulary.QueryNotFound
            : report.Content;
    }

    private string ExportShiftReport(string argumentsJson, DateTime now)
    {
        var repo = _reports;
        if (repo is null)
            return AssistantShiftReportVocabulary.ExportNoReports;
        var (period, format) = ReadReportArgs(argumentsJson);
        var report = ResolveShiftReport(repo, period, now);
        if (report is null)
            return AssistantShiftReportVocabulary.QueryNotFound;
        var path = repo.Export(report, format);
        return string.Format(AssistantShiftReportVocabulary.ExportSaved, path);
    }

    private static AssistantShiftReport? ResolveShiftReport(
        AssistantReportRepository repo,
        string period,
        DateTime now)
    {
        var key = (period ?? "").Trim();
        if (key.StartsWith("SHIFT-", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("DAILY-", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("WEEKLY-", StringComparison.OrdinalIgnoreCase))
            return repo.GetByKey(key);

        if (key.Contains(AssistantShiftReportPromptVocabulary.PeriodKeywordWeekly, StringComparison.Ordinal))
            return repo.List(AssistantReportType.Weekly, limit: 1).FirstOrDefault();

        if (key.Contains(AssistantShiftReportPromptVocabulary.PeriodKeywordDaily, StringComparison.Ordinal)
            || key.Contains(AssistantShiftReportPromptVocabulary.PeriodKeywordYesterday, StringComparison.Ordinal)
            || key.Contains(AssistantShiftReportPromptVocabulary.PeriodKeywordWeek, StringComparison.Ordinal)
            || key.Contains(AssistantShiftReportPromptVocabulary.PeriodKeywordRecent7, StringComparison.Ordinal))
        {
            var from = key.Contains(AssistantShiftReportPromptVocabulary.PeriodKeywordRecent7, StringComparison.Ordinal)
                ? now.Date.AddDays(-7)
                : key.Contains(AssistantShiftReportPromptVocabulary.PeriodKeywordWeek, StringComparison.Ordinal)
                    ? AssistantWeeklyReportService.WeekStart(now)
                    : now.Date.AddDays(-1);
            return repo.List(from: from, limit: 1).FirstOrDefault();
        }

        if (DateTime.TryParseExact(key, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var date))
        {
            return repo.List(from: date, to: date.AddDays(1).AddTicks(-1), limit: 1).FirstOrDefault();
        }

        if (key.Contains(AssistantShiftReportPromptVocabulary.PeriodKeywordPreviousShift, StringComparison.Ordinal))
        {
            var shifts = repo.List(AssistantReportType.Shift, limit: 2);
            return shifts.Count > 1 ? shifts[1] : shifts.FirstOrDefault();
        }

        return repo.List(AssistantReportType.Shift, limit: 1).FirstOrDefault()
            ?? repo.List(limit: 1).FirstOrDefault();
    }

    private static (string Period, string Format) ReadReportArgs(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return ("", "md");
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return ("", "md");
            return (Text(document.RootElement, "period"), Text(document.RootElement, "format"));
        }
        catch (JsonException)
        {
            return ("", "md");
        }
    }

    private static (string Period, string Device) ReadArgs(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return ("", "");
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return ("", "");
            return (Text(document.RootElement, "period"), Text(document.RootElement, "device"));
        }
        catch (JsonException)
        {
            return ("", "");
        }
    }

    private static string Text(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    /// <summary>读取字符串或数字参数（如 unit_profit、month_days 可能由模型传成 JSON 数字）。</summary>
    private static string ArgValue(string? json, string name)
    {
        if (string.IsNullOrWhiteSpace(json))
            return "";
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty(name, out var value))
                return "";
            return value.ValueKind == JsonValueKind.String ? value.GetString() ?? ""
                : value.ValueKind == JsonValueKind.Number ? value.GetRawText()
                : "";
        }
        catch (JsonException)
        {
            return "";
        }
    }

    /// <summary>常见记录行的前缀，用于截断时生成结构化摘要。</summary>
    private static readonly string[] RecordPrefixes =
        ["报警记录", "状态记录", "产量快照", "审计 ", "条码 ", "配方 ", "账号 ", "设备 ", "运行 ", "错误 ", "警告 "];

    /// <summary>
    /// 限制单次工具结果长度；超限时附带结构化摘要与分页指引，摘要计入总字符预算，
    /// 不会把结果撑大。只有真正没有数据时才返回「这次没有查到。」
    /// </summary>
    private static bool IsLossAnalysisTool(string name) => name is
        AssistantActionPolicy.ToolAnalyzeCapacityLoss
        or AssistantActionPolicy.ToolAnalyzeQualityLoss
        or AssistantActionPolicy.ToolAnalyzeSpeedLoss
        or AssistantActionPolicy.ToolAnalyzeIdleLoss
        or AssistantActionPolicy.ToolRankImprovementOpportunities
        or AssistantActionPolicy.ToolEstimateImprovementBenefit;

    internal static string Limit(string? text, int maxChars = MaxResultChars, string? toolName = null)
    {
        var lines = (text ?? "").Split('\n').Select(AssistantPrompt.CleanFact).OfType<string>().ToList();
        var joined = string.Join("\n", lines);
        if (joined.Length == 0)
            return "这次没有查到。";
        if (joined.Length <= maxChars)
            return joined;

        var summary = BuildPageSummary(lines, maxChars, toolName);
        var bodyChars = Math.Max(80, maxChars - summary.Length - 1);
        bodyChars = Math.Min(bodyChars, joined.Length);
        return joined[..bodyChars] + "\n" + summary;
    }

    private static string BuildPageSummary(IReadOnlyList<string> lines, int maxChars, string? toolName)
    {
        var counts = new List<(string Prefix, int Count)>();
        foreach (var prefix in RecordPrefixes)
        {
            var count = lines.Count(line => line.StartsWith(prefix, StringComparison.Ordinal));
            if (count > 0)
                counts.Add((prefix.Trim(), count));
        }

        var parts = new List<string> { "（后面还有，这次只带了前面一段。）", $"[摘要] 共 {lines.Count} 行。" };
        if (counts.Count > 0)
        {
            var top = counts.OrderByDescending(item => item.Count).Take(3)
                .Select(item => $"{item.Prefix} {item.Count} 条");
            parts.Add("主要记录：" + string.Join("、", top) + "。");
        }

        var paging = toolName is "web_search" or "web_fetch"
            ? "[分页] 用更具体的 web_search 关键词或 web_fetch 指定链接读取剩余内容。"
            : toolName == "query_sql"
                ? "[分页] 加 LIMIT / OFFSET 或 WHERE 条件分段查询，避免一次带全表。"
                : "[分页] 缩小 period / device / date / level / keyword 范围后再查，或改用 query_sql 分段读取。";
        parts.Add(paging);

        var summary = string.Join("\n", parts);
        var budget = Math.Max(60, maxChars / 3);
        return summary.Length <= budget ? summary : summary[..budget] + "…";
    }
}
