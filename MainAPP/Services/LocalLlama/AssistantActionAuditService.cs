using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;

namespace MainAPP.Services;

/// <summary>
/// AI 操作的审计记录：请求、人工批准/取消、执行结果、重复拦截与禁止拦截都留痕。
/// 统一经 <see cref="AuditLog"/> 静态门面写入，自动携带当前操作人。
/// </summary>
public sealed class AssistantActionAuditService
{
    public const string ActionRequest = "Assistant.Action.Request";
    public const string ActionApprove = "Assistant.Action.Approve";
    public const string ActionCancel = "Assistant.Action.Cancel";
    public const string ActionExecute = "Assistant.Action.Execute";
    public const string ActionFailed = "Assistant.Action.Failed";
    public const string ActionDuplicate = "Assistant.Action.Duplicate";
    public const string ActionForbidden = "Assistant.Action.Forbidden";
    public const string ActionInvalid = "Assistant.Action.Invalid";

    public void RecordRequested(AssistantActionPreview preview, UserRole? role = null)
        => Record(ActionRequest, preview, succeeded: true, Detail(preview, role, ""));

    public void RecordApproved(AssistantActionPreview preview, UserRole? role = null)
        => Record(ActionApprove, preview, succeeded: true, Detail(preview, role, ""));

    public void RecordCancelled(AssistantActionPreview preview, UserRole? role = null)
        => Record(ActionCancel, preview, succeeded: false, Detail(preview, role, ""));

    public void RecordResult(AssistantActionPreview preview, AssistantActionResult result, UserRole? role = null)
        => Record(
            result.Outcome == AssistantActionOutcome.Executed ? ActionExecute : ActionFailed,
            preview,
            succeeded: result.Outcome == AssistantActionOutcome.Executed,
            Detail(preview, role, result.Message),
            result.RecordId);

    public void RecordDuplicate(AssistantActionPreview preview, string? existingId, UserRole? role = null)
        => Record(ActionDuplicate, preview, succeeded: false, Detail(preview, role, existingId ?? ""), existingId);

    public void RecordDuplicate(string tool, string? existingId, UserRole? role = null)
        => AuditLog.Record(ActionDuplicate, "AssistantTool", tool, succeeded: false,
            detail: $"role={role}; existing={existingId}");

    public void RecordForbidden(string tool, string? reason, UserRole? role = null)
        => AuditLog.Record(ActionForbidden, "AssistantTool", tool, succeeded: false,
            detail: $"role={role}; reason={reason}");

    public void RecordInvalid(string tool, string message, UserRole? role = null)
        => AuditLog.Record(ActionInvalid, "AssistantTool", tool, succeeded: false,
            detail: $"role={role}; message={message}");

    public void RecordSqlDenied(string database, string sql, string reason, UserRole? role = null)
        => AuditLog.Record(ActionForbidden, "Database", database, succeeded: false,
            detail: $"role={role}; reason={reason}; sql={sql}");

    private static void Record(string action, AssistantActionPreview preview, bool succeeded, string detail, string? recordId = null)
        => AuditLog.Record(action, "AssistantAction", recordId ?? preview.Tool, succeeded, detail,
            before: preview.BeforeMap(), after: preview.AfterMap());

    private static string Detail(AssistantActionPreview preview, UserRole? role, string message)
        => $"tool={preview.Tool}; level={preview.Level}; role={role?.ToString() ?? ""}; target={preview.Target}; summary={preview.Summary}; message={message}";
}
