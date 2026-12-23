using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>AI 操作等级：L0 只读 / L1 自动执行并记录 / L2 需人工确认 / L3 禁止 AI 直接执行。</summary>
public enum AssistantActionLevel
{
    L0 = 0,
    L1 = 1,
    L2 = 2,
    L3 = 3,
}

/// <summary>单个数据库的写入分级：内容说明与等级（L3 任何角色都不可写）。</summary>
public sealed record AssistantDatabasePolicy(string Database, string Content, AssistantActionLevel Level);

/// <summary>工具或数据库写入的裁决结果。</summary>
public sealed record AssistantActionDecision(
    string Tool,
    AssistantActionLevel Level,
    bool Allowed,
    bool RequiresApproval,
    string Reason)
{
    public static AssistantActionDecision Allow(string tool, AssistantActionLevel level, string reason)
        => new(tool, level, true, level == AssistantActionLevel.L2, reason);

    public static AssistantActionDecision Deny(string tool, AssistantActionLevel level, string reason)
        => new(tool, level, false, false, reason);
}

/// <summary>
/// AI 操作权限策略：
/// - 默认只读：通用 SQL 写入白名单为空，任何数据库都不允许 AI 直接写；
/// - 业务写入只走专用工具：L1 自动执行并记录，L2 需人工确认，L3 一律禁止；
/// - 生产历史、质量记录、审计记录属于 L3，即使管理员或显式白名单也不可经 AI 修改。
/// </summary>
public sealed class AssistantActionPolicy
{
    public const string ToolCreateMaintenanceOrder = "create_maintenance_order";
    public const string ToolAddMaintenanceNote = "add_maintenance_note";
    public const string ToolCreateQualityInvestigation = "create_quality_investigation";
    public const string ToolSaveAnalysisReport = "save_analysis_report";
    public const string ToolCreateFollowupTask = "create_followup_task";
    /// <summary>维修人员根因反馈：写入本机根因反馈库，L1 自动执行并记录审计。</summary>
    public const string ToolSubmitDiagnosisFeedback = "submit_diagnosis_feedback";
    public const string ToolExecuteSql = "execute_sql";
    public const string ToolQuerySql = "query_sql";

    /// <summary>AI 助手记忆工具：写入本机记忆文件（非生产数据库），L1 自动执行并记录。</summary>
    public const string ToolSaveMemory = "save_memory";
    public const string ToolFollowTopic = "follow_topic";
    public const string ToolListMemories = "list_memories";
    public const string ToolForgetMemory = "forget_memory";

    /// <summary>交接班报告：查看只读（L0），导出到本机 Reports 目录自动记录（L1）。</summary>
    public const string ToolQueryShiftReport = "query_shift_report";
    public const string ToolExportShiftReport = "export_shift_report";

    /// <summary>设备知识库工具：检索与目录只读；导入资料 L1 自动记录；删除资料 L2 需人工确认。</summary>
    public const string ToolSearchKnowledge = "search_knowledge";
    public const string ToolListKnowledge = "list_knowledge";
    public const string ToolImportKnowledge = "import_knowledge";
    public const string ToolDeleteKnowledge = "delete_knowledge";

    /// <summary>历史维修经验工具（P1-02）：查询与列表只读；记录措施/结果、提交反馈 L1 自动记录并审计。</summary>
    public const string ToolQueryFaultExperience = "query_fault_experience";
    public const string ToolListFaultCases = "list_fault_cases";
    public const string ToolRecordRepairAction = "record_repair_action";
    public const string ToolRecordRepairResult = "record_repair_result";
    public const string ToolSubmitCaseFeedback = "submit_case_feedback";

    /// <summary>生产损失及经济价值分析工具（P1-03）：全部只读，派生指标由 C# 计算，恢复比例与利润为估算假设。</summary>
    public const string ToolAnalyzeCapacityLoss = "analyze_capacity_loss";
    public const string ToolAnalyzeQualityLoss = "analyze_quality_loss";
    public const string ToolAnalyzeSpeedLoss = "analyze_speed_loss";
    public const string ToolAnalyzeIdleLoss = "analyze_idle_loss";
    public const string ToolRankImprovementOpportunities = "rank_improvement_opportunities";
    public const string ToolEstimateImprovementBenefit = "estimate_improvement_benefit";

    /// <summary>明确的业务写入工具（替代通用 SQL 写入）。</summary>
    public static readonly IReadOnlyList<string> BusinessTools =
    [
        ToolCreateMaintenanceOrder,
        ToolAddMaintenanceNote,
        ToolCreateQualityInvestigation,
        ToolSaveAnalysisReport,
        ToolCreateFollowupTask,
        ToolSubmitDiagnosisFeedback,
        ToolImportKnowledge,
        ToolDeleteKnowledge,
        ToolRecordRepairAction,
        ToolRecordRepairResult,
        ToolSubmitCaseFeedback,
    ];

    private static readonly IReadOnlyDictionary<string, AssistantActionLevel> ToolLevels =
        new Dictionary<string, AssistantActionLevel>(StringComparer.OrdinalIgnoreCase)
        {
            [ToolSaveAnalysisReport] = AssistantActionLevel.L1,
            [ToolSubmitDiagnosisFeedback] = AssistantActionLevel.L1,
            [ToolCreateMaintenanceOrder] = AssistantActionLevel.L2,
            [ToolAddMaintenanceNote] = AssistantActionLevel.L2,
            [ToolCreateQualityInvestigation] = AssistantActionLevel.L2,
            [ToolCreateFollowupTask] = AssistantActionLevel.L2,
            [ToolExecuteSql] = AssistantActionLevel.L3,
            [ToolSaveMemory] = AssistantActionLevel.L1,
            [ToolFollowTopic] = AssistantActionLevel.L1,
            [ToolListMemories] = AssistantActionLevel.L1,
            [ToolForgetMemory] = AssistantActionLevel.L1,
            [ToolSearchKnowledge] = AssistantActionLevel.L0,
            [ToolListKnowledge] = AssistantActionLevel.L0,
            [ToolImportKnowledge] = AssistantActionLevel.L1,
            [ToolDeleteKnowledge] = AssistantActionLevel.L2,
            [ToolQueryFaultExperience] = AssistantActionLevel.L0,
            [ToolListFaultCases] = AssistantActionLevel.L0,
            [ToolRecordRepairAction] = AssistantActionLevel.L1,
            [ToolRecordRepairResult] = AssistantActionLevel.L1,
            [ToolSubmitCaseFeedback] = AssistantActionLevel.L1,
            [ToolQueryShiftReport] = AssistantActionLevel.L0,
            [ToolExportShiftReport] = AssistantActionLevel.L1,
            [ToolAnalyzeCapacityLoss] = AssistantActionLevel.L0,
            [ToolAnalyzeQualityLoss] = AssistantActionLevel.L0,
            [ToolAnalyzeSpeedLoss] = AssistantActionLevel.L0,
            [ToolAnalyzeIdleLoss] = AssistantActionLevel.L0,
            [ToolRankImprovementOpportunities] = AssistantActionLevel.L0,
            [ToolEstimateImprovementBenefit] = AssistantActionLevel.L0,
            // P1-05 质量分析（全部只读 L0，显式声明，未知 analyze_/compare_ 工具仍按 fail-closed 拒绝）
            [AssistantQualityVocabulary.ToolQualityOverview] = AssistantActionLevel.L0,
            [AssistantQualityVocabulary.ToolQueryInspections] = AssistantActionLevel.L0,
            [AssistantQualityVocabulary.ToolQueryNcr] = AssistantActionLevel.L0,
            [AssistantQualityVocabulary.ToolDefectPareto] = AssistantActionLevel.L0,
            [AssistantQualityVocabulary.ToolQualityTrend] = AssistantActionLevel.L0,
            [AssistantQualityVocabulary.ToolAnalyzeSpc] = AssistantActionLevel.L0,
            [AssistantQualityVocabulary.ToolAnalyzeCpk] = AssistantActionLevel.L0,
            [AssistantQualityVocabulary.ToolCompareRecipe] = AssistantActionLevel.L0,
            [AssistantQualityVocabulary.ToolCompareShift] = AssistantActionLevel.L0,
            [AssistantQualityVocabulary.ToolTraceBatch] = AssistantActionLevel.L0,
            [AssistantQualityVocabulary.ToolDiagnoseRise] = AssistantActionLevel.L0,
        };

    /// <summary>9 个数据库的写入分级：工单 L2（仅业务工具/显式白名单 + 审批），其余全部 L3。</summary>
    public static readonly IReadOnlyDictionary<string, AssistantDatabasePolicy> DatabasePolicies =
        new Dictionary<string, AssistantDatabasePolicy>(StringComparer.OrdinalIgnoreCase)
        {
            ["production_logs"] = new("production_logs", AssistantActionVocabulary.DbProductionLogs, AssistantActionLevel.L3),
            ["alarm_events"] = new("alarm_events", AssistantActionVocabulary.DbAlarmEvents, AssistantActionLevel.L3),
            ["status_transitions"] = new("status_transitions", AssistantActionVocabulary.DbStatusTransitions, AssistantActionLevel.L3),
            ["work_orders"] = new("work_orders", AssistantActionVocabulary.DbWorkOrders, AssistantActionLevel.L2),
            ["defect_history"] = new("defect_history", AssistantActionVocabulary.DbDefectHistory, AssistantActionLevel.L3),
            ["audit_logs"] = new("audit_logs", AssistantActionVocabulary.DbAuditLogs, AssistantActionLevel.L3),
            ["datasource_snapshots"] = new("datasource_snapshots", AssistantActionVocabulary.DbDatasourceSnapshots, AssistantActionLevel.L3),
            ["sn_events"] = new("sn_events", AssistantActionVocabulary.DbSnEvents, AssistantActionLevel.L3),
            ["quality"] = new("quality", AssistantActionVocabulary.DbQuality, AssistantActionLevel.L3),
        };

    private readonly HashSet<string> _sqlWritable;

    /// <summary>
    /// 构造策略。<paramref name="sqlWritableDatabases"/> 是允许通用 SQL 写入的显式白名单，
    /// 默认空集合（AI 只读）。L3 数据库即使出现在白名单里也仍然禁止写入。
    /// </summary>
    public AssistantActionPolicy(IEnumerable<string>? sqlWritableDatabases = null)
    {
        _sqlWritable = new HashSet<string>(sqlWritableDatabases ?? [], StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>默认策略：AI 只读，通用 SQL 写入全部停用。</summary>
    public static AssistantActionPolicy Default { get; } = new();

    public static AssistantActionLevel Classify(string? tool)
    {
        if (string.IsNullOrWhiteSpace(tool))
            return AssistantActionLevel.L3;
        var name = tool.Trim();
        if (ToolLevels.TryGetValue(name, out var level))
            return level;
        if (string.Equals(name, "render_chart", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("query_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("list_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("read_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("web_", StringComparison.OrdinalIgnoreCase))
            return AssistantActionLevel.L0;
        return AssistantActionLevel.L3;
    }

    public static bool IsBusinessTool(string? tool)
        => !string.IsNullOrWhiteSpace(tool)
           && BusinessTools.Contains(tool.Trim(), StringComparer.OrdinalIgnoreCase);

    public static bool IsToolAvailable(string? tool) => Classify(tool) != AssistantActionLevel.L3;

    public static string LevelName(AssistantActionLevel level) => level switch
    {
        AssistantActionLevel.L0 => AssistantActionVocabulary.LevelRead,
        AssistantActionLevel.L1 => AssistantActionVocabulary.LevelRecord,
        AssistantActionLevel.L2 => AssistantActionVocabulary.LevelApprove,
        _ => AssistantActionVocabulary.LevelForbidden,
    };

    /// <summary>工具是否允许调用；L2 允许调用但必须经过人工确认。</summary>
    public static AssistantActionDecision DecideTool(string tool)
    {
        var level = Classify(tool);
        return level switch
        {
            AssistantActionLevel.L3 => AssistantActionDecision.Deny(tool, level, AssistantActionVocabulary.ReasonToolForbidden),
            AssistantActionLevel.L2 => AssistantActionDecision.Allow(tool, level, AssistantActionVocabulary.ReasonApprovalRequired),
            _ => AssistantActionDecision.Allow(tool, level, LevelName(level)),
        };
    }

    /// <summary>
    /// 通用 SQL 写入裁决：默认只读拒绝；只有显式白名单内且等级为 L2 的数据库才允许，
    /// 且必须经过人工确认。L3（生产历史、质量、审计等）永远拒绝。
    /// </summary>
    public AssistantActionDecision DecideSqlWrite(string database)
    {
        var name = (database ?? "").Trim();
        if (!DatabasePolicies.TryGetValue(name, out var policy))
            return AssistantActionDecision.Deny(name, AssistantActionLevel.L3, AssistantActionVocabulary.ReasonUnknownDatabase);
        if (policy.Level == AssistantActionLevel.L3)
            return AssistantActionDecision.Deny(name, policy.Level, AssistantActionVocabulary.DatabaseReason(name));
        if (!_sqlWritable.Contains(name))
            return AssistantActionDecision.Deny(name, policy.Level,
                AssistantActionVocabulary.ReasonDefaultReadOnly + AssistantActionVocabulary.DatabaseReason(name));
        return new AssistantActionDecision(name, policy.Level, true, true, AssistantActionVocabulary.DatabaseReason(name));
    }

    public bool IsSqlWritable(string database)
        => DecideSqlWrite(database).Allowed;
}
