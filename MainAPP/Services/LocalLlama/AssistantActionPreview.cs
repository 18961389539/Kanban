using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>AI 操作的执行结果分类。</summary>
public enum AssistantActionOutcome
{
    Executed,
    Cancelled,
    Duplicate,
    Forbidden,
    Invalid,
    Failed,
}

/// <summary>单个字段的修改前后差异。</summary>
public sealed record AssistantActionFieldChange(string Field, string? Before, string? After);

/// <summary>
/// 需要审批（或仅记录）的操作预览：展示修改前后的差异，供人工确认与审计留痕。
/// </summary>
public sealed record AssistantActionPreview(
    string Tool,
    AssistantActionLevel Level,
    string Title,
    string Target,
    string Summary,
    IReadOnlyList<AssistantActionFieldChange> Changes,
    string? DedupeKey = null)
{
    public string ToText() => AssistantActionVocabulary.FormatPreview(this);

    public IReadOnlyDictionary<string, string?> BeforeMap()
        => Changes.ToDictionary(change => change.Field, change => change.Before);

    public IReadOnlyDictionary<string, string?> AfterMap()
        => Changes.ToDictionary(change => change.Field, change => change.After);

    /// <summary>通用 SQL 写入的预览（仅显式白名单 + 审批时使用）。</summary>
    public static AssistantActionPreview SqlWrite(string database, string sql, AssistantActionLevel level)
        => new(
            AssistantActionPolicy.ToolExecuteSql,
            level,
            AssistantActionVocabulary.TitleSqlWrite,
            database,
            sql,
            [new AssistantActionFieldChange(AssistantActionVocabulary.FieldSql, AssistantActionVocabulary.SqlBefore, sql)],
            "sql|" + database + "|" + sql);
}

/// <summary>操作执行结果：是否改动数据、生成的记录编号与给模型的提示。</summary>
public sealed record AssistantActionResult(
    AssistantActionOutcome Outcome,
    string Message,
    string? RecordId = null,
    bool DatabaseChanged = false);
