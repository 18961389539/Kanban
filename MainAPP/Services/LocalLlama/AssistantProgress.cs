using CommunityToolkit.Mvvm.ComponentModel;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>
/// 一条分析执行进度。IsDone 表示已完成（✅），IsActive 表示正在进行（⏳）。
/// 界面按 Steps 顺序显示实际工具执行进度。
/// </summary>
public sealed partial class AssistantProgressStep : ObservableObject
{
    public AssistantProgressStep(string text, bool isDone = false, bool isActive = false, string key = "")
    {
        _text = text;
        _isDone = isDone;
        _isActive = isActive;
        Key = key;
    }

    public string Key { get; }

    [ObservableProperty]
    private string _text;

    [ObservableProperty]
    private bool _isDone;

    [ObservableProperty]
    private bool _isActive;

    public bool HasActiveAndDone => IsDone && !IsActive;

    public AssistantProgressStep Copy() => new(Text, IsDone, IsActive, Key);

    partial void OnIsDoneChanged(bool value) => OnPropertyChanged(nameof(HasActiveAndDone));

    partial void OnIsActiveChanged(bool value) => OnPropertyChanged(nameof(HasActiveAndDone));
}

/// <summary>
/// 把工具执行过程整理成面向用户的进度清单：
/// 同一类查询合并为一步，工具完成后标记完成；模型开始整理回答/报告时追加“正在生成”步骤。
/// </summary>
public sealed class AssistantProgressTracker
{
    public const string GeneratingKey = "generating";

    private readonly List<AssistantProgressStep> _steps = [];

    public IReadOnlyList<AssistantProgressStep> Steps => _steps;

    /// <summary>工具执行完成，记录或合并对应的进度步骤。</summary>
    public AssistantProgressStep CompleteTool(string toolName)
    {
        var key = StepKeyFor(toolName);
        var label = LabelFor(toolName);
        var existing = _steps.FirstOrDefault(step => string.Equals(step.Key, key, StringComparison.Ordinal));
        if (existing != null)
        {
            existing.Text = label;
            existing.IsDone = true;
            existing.IsActive = false;
            return existing;
        }

        // 新的工具查询开始，之前的“正在生成”步骤已失效。
        RemoveGenerating();
        var step = new AssistantProgressStep(label, isDone: true, isActive: false, key: key);
        _steps.Add(step);
        return step;
    }

    public AssistantProgressStep BeginGenerating(string activeText)
    {
        var existing = _steps.FirstOrDefault(step => string.Equals(step.Key, GeneratingKey, StringComparison.Ordinal));
        if (existing != null)
        {
            existing.Text = activeText;
            existing.IsDone = false;
            existing.IsActive = true;
            return existing;
        }

        var step = new AssistantProgressStep(activeText, isDone: false, isActive: true, key: GeneratingKey);
        _steps.Add(step);
        return step;
    }

    public void CompleteGenerating(string doneText)
    {
        var existing = _steps.FirstOrDefault(step => string.Equals(step.Key, GeneratingKey, StringComparison.Ordinal));
        if (existing == null)
            return;
        existing.Text = doneText;
        existing.IsDone = true;
        existing.IsActive = false;
    }

    public void RemoveGenerating()
    {
        var existing = _steps.FirstOrDefault(step => string.Equals(step.Key, GeneratingKey, StringComparison.Ordinal));
        if (existing != null)
            _steps.Remove(existing);
    }

    public void Clear() => _steps.Clear();

    /// <summary>工具名映射到进度分组键（同类工具合并成一步）。</summary>
    public static string StepKeyFor(string? toolName)
    {
        var name = (toolName ?? "").Trim();
        return name switch
        {
            "list_runtime" or "list_status" or "list_device_config" or "list_config" or "list_devices" or "list_addresses" => "device_state",
            "list_snapshots" or "query_output" or "query_oee" => "production",
            "list_alarms" or "query_alarm_duration" => "alarms",
            "query_downtime" => "downtime",
            "list_defects" => "quality",
            _ when Array.IndexOf(AssistantQualityVocabulary.ToolNames, name) >= 0 => "quality",
            "list_work_orders" => "orders",
            "search_knowledge" or "list_knowledge" => "knowledge",
            "web_search" or "web_fetch" => "web",
            "query_sql" or "execute_sql" or "read_log" or "read_export" or "list_exports" or "list_audit" => "sql",
            AssistantChartFactory.ToolName => "chart",
            "save_memory" or "follow_topic" or "list_memories" or "forget_memory" => "memory",
            "diagnose_alarms" or "submit_diagnosis_feedback" => "diagnosis",
            _ => "tool:" + name,
        };
    }

    /// <summary>工具名映射到进度显示文案。</summary>
    public static string LabelFor(string? toolName)
    {
        var name = (toolName ?? "").Trim();
        return StepKeyFor(name) switch
        {
            "device_state" => AssistantUiVocabulary.ProgressReadDevice,
            "production" => AssistantUiVocabulary.ProgressQueryProduction,
            "alarms" => AssistantUiVocabulary.ProgressQueryAlarms,
            "downtime" => AssistantUiVocabulary.ProgressDowntime,
            "quality" => AssistantUiVocabulary.ProgressQuality,
            "orders" => AssistantUiVocabulary.ProgressOrders,
            "knowledge" => AssistantUiVocabulary.ProgressKnowledge,
            "web" => AssistantUiVocabulary.ProgressWeb,
            "sql" => AssistantUiVocabulary.ProgressSql,
            "chart" => AssistantUiVocabulary.ProgressChart,
            "memory" => AssistantUiVocabulary.ProgressMemory,
            "diagnosis" => AssistantUiVocabulary.ProgressDiagnosis,
            _ => AssistantUiVocabulary.ProgressExecuted(ToolTitle(name)),
        };
    }

    private static string ToolTitle(string toolName)
    {
        var title = AssistantToolCatalog.All.FirstOrDefault(tool =>
            string.Equals(tool.Name, toolName, StringComparison.OrdinalIgnoreCase))?.Title;
        return string.IsNullOrWhiteSpace(title) ? toolName : title;
    }
}
