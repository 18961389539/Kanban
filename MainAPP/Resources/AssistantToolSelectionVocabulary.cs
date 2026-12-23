namespace MainAPP.Resources;

/// <summary>
/// 工具集裁剪用的中文关键词与文案（P1-07）。
/// 放在 Resources 目录，避免在 Services/ViewModels 里硬编码中文显示串。
/// </summary>
public static class AssistantToolSelectionVocabulary
{
    /// <summary>问题关键词 → 额外加权工具的权重。</summary>
    public static readonly (string Keyword, int Weight)[] KeywordHints =
    [
        ("质量", 40),
        ("不良", 40),
        ("合格率", 20),
        ("缺陷", 40),
        ("故障", 40),
        ("根因", 40),
        ("报警", 40),
        ("停机", 40),
        ("维修", 40),
        ("知识", 40),
        ("手册", 30),
        ("工单", 40),
        ("产量", 20),
        ("节拍", 20),
        ("损失", 40),
        ("机会", 40),
        ("诊断", 40),
        ("报告", 30),
        ("班次", 30),
        ("交接", 30),
        ("日志", 30),
        ("导出", 30),
    ];

    /// <summary>
    /// 问题关键词 → 专用工具名。工具名是英文标识符，问题里出现对应中文关键词时，
    /// 对应的专用工具必须保留，否则该类问题会因裁剪而失去专属能力。
    /// </summary>
    public static readonly (string Keyword, string[] Tools)[] KeywordToolHints =
    [
        ("质量", ["query_quality_overview", "query_inspections", "query_ncr"]),
        ("不良", ["query_inspections", "query_ncr", "analyze_defect_pareto", "analyze_quality_trend"]),
        ("合格率", ["query_quality_overview", "analyze_quality_trend"]),
        ("缺陷", ["analyze_defect_pareto", "query_inspections", "query_ncr", "analyze_quality_trend"]),
        ("spc", ["analyze_spc"]),
        ("cpk", ["analyze_cpk"]),
        ("工艺能力", ["analyze_cpk", "analyze_spc"]),
        ("配方", ["compare_recipe_quality"]),
        ("追溯", ["trace_defect_batch"]),
        ("批次", ["trace_defect_batch", "query_inspections"]),
        ("不良率升高", ["diagnose_defect_rate_rise", "analyze_quality_trend", "analyze_defect_pareto"]),
        ("升高", ["diagnose_defect_rate_rise", "analyze_quality_trend"]),
        ("变差", ["diagnose_defect_rate_rise", "analyze_quality_trend"]),
        ("故障", ["query_fault_experience", "list_fault_cases"]),
        ("维修", ["query_fault_experience", "list_fault_cases", "record_repair_action", "record_repair_result"]),
        ("根因", ["query_alarm_diagnosis", "query_fault_experience", "list_alarms"]),
        ("报警", ["list_alarms", "query_alarm_duration", "query_alarm_diagnosis"]),
        ("停机", ["query_downtime", "query_alarm_duration"]),
        ("损失", ["analyze_capacity_loss", "analyze_quality_loss", "analyze_speed_loss", "analyze_idle_loss"]),
        ("机会", ["rank_improvement_opportunities", "analyze_capacity_loss", "analyze_quality_loss"]),
        ("收益", ["estimate_improvement_benefit", "rank_improvement_opportunities"]),
        ("知识", ["search_knowledge", "list_knowledge"]),
        ("手册", ["read_manual", "search_knowledge"]),
        ("工单", ["list_work_orders"]),
        ("报告", ["save_analysis_report", "query_shift_report", "export_shift_report"]),
        ("班次", ["query_shift_report", "export_shift_report"]),
        ("交接", ["query_shift_report", "export_shift_report"]),
        ("日志", ["read_log"]),
        ("导出", ["list_exports", "read_export"]),
        ("账户", ["list_accounts"]),
        ("账号", ["list_accounts"]),
        ("审计", ["list_audit"]),
        ("地址", ["list_addresses"]),
        ("配方库", ["list_recipes"]),
        ("sql", ["query_sql"]),
    ];
}
