using MainAPP.Resources;

namespace MainAPP.Services;

public enum AssistantIntentKind
{
    Unknown,
    ProductionQuery,
    DeviceStatus,
    OeeQuery,
    Comparison,
    RootCause,
    FaultAnalysis,
    ReportGeneration,
    AlarmQuery,
    WorkOrderQuery,
    QualityQuery,
    WebLookup,
    ActionWrite,
    MemoryCommand,
}

/// <summary>一个问题识别出的意图，以及该意图是否允许本地确定性回答。</summary>
public sealed record AssistantIntent(
    AssistantIntentKind Kind,
    string Name,
    bool Deterministic,
    string? LocalTool,
    int SignalCount);

/// <summary>
/// 仅用规则判断问题类型，不调用模型。用于模型路由的第一层：
/// 产量/设备状态这类简单问题走本地确定性查询，其余问题再决定模型思考强度与工具轮次。
/// </summary>
public static class AssistantIntentRouter
{
    public static AssistantIntent Route(string? question, string? selectedDeviceName = null)
    {
        var text = (question ?? "").Trim();
        if (text.Length == 0)
            return new AssistantIntent(AssistantIntentKind.Unknown, "unknown", false, null, 0);

        if (ContainsAny(text, AssistantRoutingVocabulary.MemoryKeywords))
            return new AssistantIntent(AssistantIntentKind.MemoryCommand, "memory", false, null, 1);

        if (ContainsAny(text, AssistantRoutingVocabulary.ReportKeywords))
            return new AssistantIntent(AssistantIntentKind.ReportGeneration, "report", false, null, 1);

        if (ContainsAny(text, AssistantRoutingVocabulary.RootCauseKeywords))
            return new AssistantIntent(AssistantIntentKind.RootCause, "root_cause", false, null, 1);

        var faults = ContainsAny(text, AssistantRoutingVocabulary.FaultKeywords);
        if (faults && ContainsAny(text, AssistantRoutingVocabulary.AnalysisKeywords))
            return new AssistantIntent(AssistantIntentKind.FaultAnalysis, "fault_analysis", false, null, 2);

        if (ContainsAny(text, AssistantRoutingVocabulary.ComparisonKeywords))
            return new AssistantIntent(AssistantIntentKind.Comparison, "comparison", false, null, 1);

        if (ContainsAny(text, AssistantRoutingVocabulary.OeeKeywords))
            return new AssistantIntent(AssistantIntentKind.OeeQuery, "oee", false, "query_oee", 1);

        if (ContainsAny(text, AssistantRoutingVocabulary.ProductionKeywords))
            return new AssistantIntent(AssistantIntentKind.ProductionQuery, "production", true, "query_output", 1);

        if (ContainsAny(text, AssistantRoutingVocabulary.StatusKeywords))
            return new AssistantIntent(AssistantIntentKind.DeviceStatus, "device_status", true, "list_runtime", 1);

        if (ContainsAny(text, AssistantRoutingVocabulary.ActionKeywords))
            return new AssistantIntent(AssistantIntentKind.ActionWrite, "action", false, null, 1);

        if (ContainsAny(text, AssistantRoutingVocabulary.WebKeywords))
            return new AssistantIntent(AssistantIntentKind.WebLookup, "web", false, null, 1);

        if (faults || ContainsAny(text, AssistantRoutingVocabulary.AlarmKeywords))
            return new AssistantIntent(AssistantIntentKind.AlarmQuery, "alarm", false, null, 1);

        if (ContainsAny(text, AssistantRoutingVocabulary.WorkOrderKeywords))
            return new AssistantIntent(AssistantIntentKind.WorkOrderQuery, "work_order", false, null, 1);

        if (ContainsAny(text, AssistantRoutingVocabulary.QualityKeywords))
            return new AssistantIntent(AssistantIntentKind.QualityQuery, "quality", false, null, 1);

        return new AssistantIntent(AssistantIntentKind.Unknown, "general", false, null, 0);
    }

    public static bool IsSimpleDeterministic(AssistantIntent intent)
        => intent.Deterministic && intent.Kind is AssistantIntentKind.ProductionQuery or AssistantIntentKind.DeviceStatus;

    internal static bool ContainsAny(string text, IReadOnlyList<string> words)
        => words.Any(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));
}
