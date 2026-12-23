using System.Windows;
using Kanban.Collector.Core.Models;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>人工确认入口：展示操作预览（修改前后差异），返回用户是否确认。</summary>
public interface IAssistantActionApprover
{
    bool Approve(AssistantActionPreview preview);
}

/// <summary>AI 操作审批门：L3 禁止、L1 自动执行并记录、L2 必须人工确认，且同一操作重复确认不重复执行。</summary>
public interface IAssistantActionApprovalService
{
    AssistantActionResult Execute(
        AssistantActionPreview preview,
        Func<AssistantActionResult> execute,
        DateTime now,
        UserRole? role = null);
}

/// <summary>基于对话框的人工确认实现：在 UI 线程弹出包含修改前后差异的确认框。</summary>
public sealed class DialogAssistantActionApprover : IAssistantActionApprover
{
    private readonly IDialogService _dialogs;

    public DialogAssistantActionApprover(IDialogService dialogs)
    {
        _dialogs = dialogs;
    }

    public bool Approve(AssistantActionPreview preview)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.CheckAccess())
            return dispatcher.Invoke(() => Show(preview));
        return Show(preview);
    }

    private bool Show(AssistantActionPreview preview)
        => _dialogs.Show(
            preview.ToText(),
            AssistantActionVocabulary.ApprovalDialogTitle,
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning) == MessageBoxResult.OK;
}

/// <summary>
/// 审批与幂等门：串行处理每次操作。
/// - L3：直接拒绝并记审计；
/// - 相同 DedupeKey 在时间窗内已成功执行：返回重复提示，不再询问、不再执行；
/// - L2：调用 <see cref="IAssistantActionApprover"/> 展示差异，取消则数据库不变；
/// - L1：跳过人工确认，直接执行并记录审计。
/// </summary>
public sealed class AssistantActionApprovalService : IAssistantActionApprovalService
{
    public static readonly TimeSpan DuplicateWindow = TimeSpan.FromHours(24);

    private readonly IAssistantActionApprover? _approver;
    private readonly AssistantActionAuditService? _audit;
    private readonly Dictionary<string, (AssistantActionResult Result, DateTime At)> _completed = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public AssistantActionApprovalService(
        IAssistantActionApprover? approver = null,
        AssistantActionAuditService? audit = null)
    {
        _approver = approver;
        _audit = audit;
    }

    public AssistantActionResult Execute(
        AssistantActionPreview preview,
        Func<AssistantActionResult> execute,
        DateTime now,
        UserRole? role = null)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(execute);
        lock (_gate)
        {
            if (preview.Level == AssistantActionLevel.L3)
            {
                _audit?.RecordForbidden(preview.Tool, AssistantActionVocabulary.ReasonToolForbidden, role);
                return new AssistantActionResult(
                    AssistantActionOutcome.Forbidden,
                    string.Format(AssistantActionVocabulary.ActionForbidden, preview.Title),
                    null,
                    false);
            }

            if (!string.IsNullOrEmpty(preview.DedupeKey)
                && _completed.TryGetValue(preview.DedupeKey, out var prior)
                && IsWithinWindow(prior.At, now))
            {
                _audit?.RecordDuplicate(preview, prior.Result.RecordId, role);
                return new AssistantActionResult(
                    AssistantActionOutcome.Duplicate,
                    string.Format(AssistantActionVocabulary.DuplicateNotExecuted, prior.Result.Message),
                    prior.Result.RecordId,
                    false);
            }

            _audit?.RecordRequested(preview, role);
            if (preview.Level == AssistantActionLevel.L2)
            {
                if (_approver == null || !_approver.Approve(preview))
                {
                    _audit?.RecordCancelled(preview, role);
                    return new AssistantActionResult(
                        AssistantActionOutcome.Cancelled,
                        string.Format(AssistantActionVocabulary.ActionCancelled, preview.Title),
                        null,
                        false);
                }

                _audit?.RecordApproved(preview, role);
            }

            var result = execute();
            if (result.Outcome == AssistantActionOutcome.Executed && !string.IsNullOrEmpty(preview.DedupeKey))
                _completed[preview.DedupeKey] = (result, now);
            _audit?.RecordResult(preview, result, role);
            return result;
        }
    }

    private static bool IsWithinWindow(DateTime first, DateTime second)
    {
        var delta = second - first;
        return delta >= -DuplicateWindow && delta <= DuplicateWindow;
    }
}
