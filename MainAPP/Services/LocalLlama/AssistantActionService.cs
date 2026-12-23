using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Models;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>AI 业务写入工具的统一入口（替代通用 SQL 写入）。</summary>
public interface IAssistantActionService
{
    AssistantActionResult Execute(
        string tool,
        string argumentsJson,
        DateTime now,
        string? selectedDeviceName,
        UserRole role,
        CancellationToken cancellationToken);
}

/// <summary>
/// 明确的业务写入工具实现：
/// - L1：save_analysis_report 自动执行并记录审计；
/// - L2：create_maintenance_order / add_maintenance_note / create_quality_investigation / create_followup_task
///   先做权限与状态校验，再生成修改前后差异，经审批服务人工确认后才落库；
/// - 所有写入都带 24 小时幂等键，重复确认不会重复创建。
/// </summary>
public sealed class AssistantActionService : IAssistantActionService
{
    public const int MaxTitleLength = 120;
    public const int MaxIssueLength = 300;
    public const int MaxDescriptionLength = 2000;
    public const int MaxNoteLength = 1000;
    public const int MaxReportLength = 20000;
    public const int MaxAssigneeLength = 80;
    public const int PreviewContentLength = 200;

    private readonly AssistantActionStore _store;
    private readonly IAssistantActionApprovalService _approvals;
    private readonly AssistantActionAuditService _audit;
    private readonly DeviceRepository? _devices;
    private readonly RootCauseAnalyzer? _diagnosis;
    private readonly DiagnosisFeedbackStore? _feedback;
    private readonly KnowledgeBaseService? _knowledge;
    private readonly FaultExperienceService? _faultExperience;

    public AssistantActionService(
        AssistantActionStore store,
        IAssistantActionApprovalService approvals,
        AssistantActionAuditService? audit = null,
        DeviceRepository? devices = null,
        RootCauseAnalyzer? diagnosis = null,
        DiagnosisFeedbackStore? feedback = null,
        KnowledgeBaseService? knowledge = null,
        FaultExperienceService? faultExperience = null)
    {
        _store = store;
        _approvals = approvals;
        _audit = audit ?? new AssistantActionAuditService();
        _devices = devices;
        _diagnosis = diagnosis;
        _feedback = feedback;
        _knowledge = knowledge;
        _faultExperience = faultExperience;
    }

    public AssistantActionResult Execute(
        string tool,
        string argumentsJson,
        DateTime now,
        string? selectedDeviceName,
        UserRole role,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var name = (tool ?? "").Trim();
        var decision = AssistantActionPolicy.DecideTool(name);
        if (!decision.Allowed)
        {
            _audit.RecordForbidden(name, decision.Reason, role);
            return new AssistantActionResult(
                AssistantActionOutcome.Forbidden,
                string.Format(AssistantActionVocabulary.ToolForbidden, name, decision.Reason),
                null,
                false);
        }

        if (decision.Level == AssistantActionLevel.L2 && !role.AtLeast(UserRole.Engineer))
        {
            _audit.RecordForbidden(name, AssistantActionVocabulary.ActionNoPermission, role);
            return new AssistantActionResult(
                AssistantActionOutcome.Forbidden,
                AssistantActionVocabulary.ActionNoPermission,
                null,
                false);
        }

        var args = ReadArgs(argumentsJson);
        try
        {
            return name switch
            {
                AssistantActionPolicy.ToolCreateMaintenanceOrder => CreateMaintenanceOrder(args, now, selectedDeviceName, role),
                AssistantActionPolicy.ToolAddMaintenanceNote => AddMaintenanceNote(args, now, selectedDeviceName, role),
                AssistantActionPolicy.ToolCreateQualityInvestigation => CreateQualityInvestigation(args, now, selectedDeviceName, role),
                AssistantActionPolicy.ToolCreateFollowupTask => CreateFollowupTask(args, now, selectedDeviceName, role),
                AssistantActionPolicy.ToolSaveAnalysisReport => SaveAnalysisReport(args, now, selectedDeviceName, role),
                AssistantActionPolicy.ToolSubmitDiagnosisFeedback => SubmitDiagnosisFeedback(args, now, selectedDeviceName, role),
                AssistantActionPolicy.ToolImportKnowledge => ImportKnowledge(args, now, selectedDeviceName, role),
                AssistantActionPolicy.ToolDeleteKnowledge => DeleteKnowledge(args, now, selectedDeviceName, role),
                AssistantActionPolicy.ToolRecordRepairAction => RecordRepairAction(args, now, selectedDeviceName, role),
                AssistantActionPolicy.ToolRecordRepairResult => RecordRepairResult(args, now, selectedDeviceName, role),
                AssistantActionPolicy.ToolSubmitCaseFeedback => SubmitCaseFeedback(args, now, selectedDeviceName, role),
                _ => Invalid(name, AssistantActionVocabulary.ActionNotConfigured, role),
            };
        }
        catch (IOException)
        {
            return new AssistantActionResult(
                AssistantActionOutcome.Failed,
                AssistantActionVocabulary.ActionFailed,
                null,
                false);
        }
        catch (UnauthorizedAccessException)
        {
            return new AssistantActionResult(
                AssistantActionOutcome.Failed,
                AssistantActionVocabulary.ActionFailed,
                null,
                false);
        }
    }

    private AssistantActionResult CreateMaintenanceOrder(
        Dictionary<string, string> args,
        DateTime now,
        string? selectedDeviceName,
        UserRole role)
    {
        const string tool = AssistantActionPolicy.ToolCreateMaintenanceOrder;
        if (!TryResolveDevice(Arg(args, "device"), selectedDeviceName, required: true, out var deviceId, out var deviceName, out var problem))
            return Invalid(tool, problem, role);
        if (!TryRequiredText(Arg(args, "title"), AssistantActionVocabulary.TitleRequired,
                AssistantActionVocabulary.TitleTooLong, MaxTitleLength, out var title, out problem))
            return Invalid(tool, problem, role);
        var description = Arg(args, "description");
        if (description.Length > MaxDescriptionLength)
            return Invalid(tool, string.Format(CultureInfo.InvariantCulture, AssistantActionVocabulary.DescriptionTooLong, MaxDescriptionLength), role);
        if (!TryNormalize(args, "priority", AssistantActionVocabulary.PriorityAliases, "normal",
                AssistantActionVocabulary.PriorityInvalid, out var priority, out problem))
            return Invalid(tool, problem, role);

        var dedupe = DedupeKey(tool, deviceId, title, description, priority);
        var existing = _store.FindRecentMaintenanceOrder(dedupe, now);
        if (existing != null)
        {
            _audit.RecordDuplicate(tool, existing.Id, role);
            return new AssistantActionResult(
                AssistantActionOutcome.Duplicate,
                string.Format(AssistantActionVocabulary.MaintenanceOrderDuplicate, existing.Id),
                existing.Id,
                false);
        }

        var id = _store.PeekMaintenanceOrderId(now);
        var preview = new AssistantActionPreview(
            tool,
            AssistantActionLevel.L2,
            AssistantActionVocabulary.TitleCreateMaintenanceOrder,
            deviceName,
            string.Format(AssistantActionVocabulary.SummaryMaintenanceOrder, deviceName, title),
            [
                new AssistantActionFieldChange(AssistantActionVocabulary.FieldOrderId, AssistantActionVocabulary.None, id),
                new AssistantActionFieldChange(AssistantActionVocabulary.FieldDevice, AssistantActionVocabulary.None, deviceName),
                new AssistantActionFieldChange(AssistantActionVocabulary.FieldTitle, AssistantActionVocabulary.None, title),
                new AssistantActionFieldChange(AssistantActionVocabulary.FieldDescription, AssistantActionVocabulary.None,
                    description.Length == 0 ? AssistantActionVocabulary.None : description),
                new AssistantActionFieldChange(AssistantActionVocabulary.FieldPriority, AssistantActionVocabulary.None,
                    AssistantActionVocabulary.PriorityDisplay(priority)),
                new AssistantActionFieldChange(AssistantActionVocabulary.FieldStatus, AssistantActionVocabulary.None,
                    AssistantActionVocabulary.StatusOpenMaintenance),
            ],
            dedupe);

        return _approvals.Execute(preview, () =>
        {
            var record = _store.AddMaintenanceOrder(new MaintenanceOrderRecord
            {
                DeviceId = deviceId,
                DeviceName = deviceName,
                Title = title,
                Description = description,
                Priority = priority,
                Status = "Open",
                CreatedBy = role.ToString(),
                CreatedAt = now,
                DedupeKey = dedupe,
            }, now);
            return new AssistantActionResult(
                AssistantActionOutcome.Executed,
                string.Format(AssistantActionVocabulary.MaintenanceOrderCreated,
                    record.Id, record.DeviceName, record.Title, AssistantActionVocabulary.StatusOpenMaintenance),
                record.Id,
                true);
        }, now, role);
    }

    private AssistantActionResult AddMaintenanceNote(
        Dictionary<string, string> args,
        DateTime now,
        string? selectedDeviceName,
        UserRole role)
    {
        const string tool = AssistantActionPolicy.ToolAddMaintenanceNote;
        var orderId = Arg(args, "order_id");
        if (!TryRequiredText(FirstArg(args, "note", "content"), AssistantActionVocabulary.NoteRequired,
                AssistantActionVocabulary.NoteTooLong, MaxNoteLength, out var content, out var problem))
            return Invalid(tool, problem, role);

        var deviceId = "";
        var deviceName = "";
        var target = "";
        string existingText;
        if (orderId.Length > 0)
        {
            var order = _store.FindMaintenanceOrder(orderId);
            if (order == null)
                return Invalid(tool, string.Format(AssistantActionVocabulary.MaintenanceOrderNotFound, orderId), role);
            if (string.Equals(order.Status, "Closed", StringComparison.OrdinalIgnoreCase))
                return Invalid(tool, string.Format(AssistantActionVocabulary.MaintenanceOrderClosed, order.Id), role);
            deviceId = order.DeviceId;
            deviceName = order.DeviceName;
            target = order.Id;
            existingText = string.Join(AssistantActionVocabulary.Separator,
                _store.GetMaintenanceNotes(order.Id, null).Select(item => item.Content));
        }
        else
        {
            if (!TryResolveDevice(Arg(args, "device"), selectedDeviceName, required: false,
                    out deviceId, out deviceName, out problem))
                return Invalid(tool, problem, role);
            if (deviceId.Length == 0)
                return Invalid(tool, AssistantActionVocabulary.NoteTargetRequired, role);
            target = deviceName;
            existingText = string.Join(AssistantActionVocabulary.Separator,
                _store.GetMaintenanceNotes(null, deviceId).Select(item => item.Content));
        }

        var dedupe = DedupeKey(tool, orderId, deviceId, content);
        var existing = _store.FindRecentMaintenanceNote(dedupe, now);
        if (existing != null)
        {
            _audit.RecordDuplicate(tool, existing.Id, role);
            return new AssistantActionResult(
                AssistantActionOutcome.Duplicate,
                string.Format(AssistantActionVocabulary.MaintenanceNoteDuplicate, existing.Id),
                existing.Id,
                false);
        }

        var before = existingText.Length == 0 ? AssistantActionVocabulary.None : existingText;
        var after = existingText.Length == 0
            ? content
            : existingText + AssistantActionVocabulary.Separator + content;
        var summary = orderId.Length > 0
            ? string.Format(AssistantActionVocabulary.SummaryMaintenanceNoteOrder, orderId)
            : string.Format(AssistantActionVocabulary.SummaryMaintenanceNoteDevice, deviceName);
        var preview = new AssistantActionPreview(
            tool,
            AssistantActionLevel.L2,
            AssistantActionVocabulary.TitleAddMaintenanceNote,
            target,
            summary,
            [new AssistantActionFieldChange(AssistantActionVocabulary.FieldNote, before, after)],
            dedupe);

        return _approvals.Execute(preview, () =>
        {
            var record = _store.AddMaintenanceNote(new MaintenanceNoteRecord
            {
                OrderId = orderId,
                DeviceId = deviceId,
                DeviceName = deviceName,
                Content = content,
                CreatedBy = role.ToString(),
                CreatedAt = now,
                DedupeKey = dedupe,
            }, now);
            var message = orderId.Length > 0
                ? string.Format(AssistantActionVocabulary.MaintenanceNoteAddedToOrder, orderId)
                : string.Format(AssistantActionVocabulary.MaintenanceNoteAddedToDevice, deviceName);
            return new AssistantActionResult(AssistantActionOutcome.Executed, message, record.Id, true);
        }, now, role);
    }

    private AssistantActionResult CreateQualityInvestigation(
        Dictionary<string, string> args,
        DateTime now,
        string? selectedDeviceName,
        UserRole role)
    {
        const string tool = AssistantActionPolicy.ToolCreateQualityInvestigation;
        if (!TryResolveDevice(Arg(args, "device"), selectedDeviceName, required: true, out var deviceId, out var deviceName, out var problem))
            return Invalid(tool, problem, role);
        if (!TryRequiredText(FirstArg(args, "issue", "title"), AssistantActionVocabulary.IssueRequired,
                AssistantActionVocabulary.IssueTooLong, MaxIssueLength, out var issue, out problem))
            return Invalid(tool, problem, role);
        var description = Arg(args, "description");
        if (description.Length > MaxDescriptionLength)
            return Invalid(tool, string.Format(CultureInfo.InvariantCulture, AssistantActionVocabulary.DescriptionTooLong, MaxDescriptionLength), role);
        if (!TryNormalize(args, "severity", AssistantActionVocabulary.SeverityAliases, "medium",
                AssistantActionVocabulary.SeverityInvalid, out var severity, out problem))
            return Invalid(tool, problem, role);

        var open = _store.FindOpenQualityInvestigation(deviceId, issue);
        if (open != null)
        {
            _audit.RecordDuplicate(tool, open.Id, role);
            return new AssistantActionResult(
                AssistantActionOutcome.Duplicate,
                string.Format(AssistantActionVocabulary.QualityInvestigationExists, open.Id),
                open.Id,
                false);
        }

        var dedupe = DedupeKey(tool, deviceId, issue);
        var existing = _store.FindRecentQualityInvestigation(dedupe, now);
        if (existing != null)
        {
            _audit.RecordDuplicate(tool, existing.Id, role);
            return new AssistantActionResult(
                AssistantActionOutcome.Duplicate,
                string.Format(AssistantActionVocabulary.QualityInvestigationDuplicate, existing.Id),
                existing.Id,
                false);
        }

        var id = _store.PeekQualityInvestigationId(now);
        var preview = new AssistantActionPreview(
            tool,
            AssistantActionLevel.L2,
            AssistantActionVocabulary.TitleCreateQualityInvestigation,
            deviceName,
            string.Format(AssistantActionVocabulary.SummaryQualityInvestigation, deviceName, issue),
            [
                new AssistantActionFieldChange(AssistantActionVocabulary.FieldInvestigationId, AssistantActionVocabulary.None, id),
                new AssistantActionFieldChange(AssistantActionVocabulary.FieldDevice, AssistantActionVocabulary.None, deviceName),
                new AssistantActionFieldChange(AssistantActionVocabulary.FieldIssue, AssistantActionVocabulary.None, issue),
                new AssistantActionFieldChange(AssistantActionVocabulary.FieldDescription, AssistantActionVocabulary.None,
                    description.Length == 0 ? AssistantActionVocabulary.None : description),
                new AssistantActionFieldChange(AssistantActionVocabulary.FieldSeverity, AssistantActionVocabulary.None,
                    AssistantActionVocabulary.SeverityDisplay(severity)),
                new AssistantActionFieldChange(AssistantActionVocabulary.FieldStatus, AssistantActionVocabulary.None,
                    AssistantActionVocabulary.StatusOpenQuality),
            ],
            dedupe);

        return _approvals.Execute(preview, () =>
        {
            var record = _store.AddQualityInvestigation(new QualityInvestigationRecord
            {
                DeviceId = deviceId,
                DeviceName = deviceName,
                Issue = issue,
                Description = description,
                Severity = severity,
                Status = "Open",
                CreatedBy = role.ToString(),
                CreatedAt = now,
                DedupeKey = dedupe,
            }, now);
            return new AssistantActionResult(
                AssistantActionOutcome.Executed,
                string.Format(AssistantActionVocabulary.QualityInvestigationCreated,
                    record.Id, record.DeviceName, record.Issue, AssistantActionVocabulary.StatusOpenQuality),
                record.Id,
                true);
        }, now, role);
    }

    private AssistantActionResult CreateFollowupTask(
        Dictionary<string, string> args,
        DateTime now,
        string? selectedDeviceName,
        UserRole role)
    {
        const string tool = AssistantActionPolicy.ToolCreateFollowupTask;
        if (!TryRequiredText(FirstArg(args, "title", "name"), AssistantActionVocabulary.TaskTitleRequired,
                AssistantActionVocabulary.TitleTooLong, MaxTitleLength, out var title, out var problem))
            return Invalid(tool, problem, role);
        var description = Arg(args, "description");
        if (description.Length > MaxDescriptionLength)
            return Invalid(tool, string.Format(CultureInfo.InvariantCulture, AssistantActionVocabulary.DescriptionTooLong, MaxDescriptionLength), role);
        if (!TryResolveDevice(Arg(args, "device"), selectedDeviceName, required: false,
                out var deviceId, out var deviceName, out problem))
            return Invalid(tool, problem, role);
        if (!TryParseDueDate(Arg(args, "due_date"), now, out var dueDate, out problem))
            return Invalid(tool, problem, role);
        var assignee = Arg(args, "assignee");
        if (assignee.Length > MaxAssigneeLength)
            return Invalid(tool, string.Format(CultureInfo.InvariantCulture, AssistantActionVocabulary.AssigneeTooLong, MaxAssigneeLength), role);

        var dedupe = DedupeKey(tool, title, description, deviceId, dueDate, assignee);
        var existing = _store.FindRecentFollowupTask(dedupe, now);
        if (existing != null)
        {
            _audit.RecordDuplicate(tool, existing.Id, role);
            return new AssistantActionResult(
                AssistantActionOutcome.Duplicate,
                string.Format(AssistantActionVocabulary.FollowupTaskDuplicate, existing.Id),
                existing.Id,
                false);
        }

        var id = _store.PeekFollowupTaskId(now);
        var changes = new List<AssistantActionFieldChange>
        {
            new(AssistantActionVocabulary.FieldTaskId, AssistantActionVocabulary.None, id),
            new(AssistantActionVocabulary.FieldTitle, AssistantActionVocabulary.None, title),
            new(AssistantActionVocabulary.FieldDescription, AssistantActionVocabulary.None,
                description.Length == 0 ? AssistantActionVocabulary.None : description),
        };
        if (deviceId.Length > 0)
            changes.Add(new AssistantActionFieldChange(AssistantActionVocabulary.FieldDevice, AssistantActionVocabulary.None, deviceName));
        if (dueDate.Length > 0)
            changes.Add(new AssistantActionFieldChange(AssistantActionVocabulary.FieldDueDate, AssistantActionVocabulary.None, dueDate));
        if (assignee.Length > 0)
            changes.Add(new AssistantActionFieldChange(AssistantActionVocabulary.FieldAssignee, AssistantActionVocabulary.None, assignee));
        changes.Add(new AssistantActionFieldChange(AssistantActionVocabulary.FieldStatus, AssistantActionVocabulary.None,
            AssistantActionVocabulary.StatusOpenTask));

        var preview = new AssistantActionPreview(
            tool,
            AssistantActionLevel.L2,
            AssistantActionVocabulary.TitleCreateFollowupTask,
            deviceId.Length > 0 ? deviceName : title,
            string.Format(AssistantActionVocabulary.SummaryFollowupTask, title),
            changes,
            dedupe);

        return _approvals.Execute(preview, () =>
        {
            var record = _store.AddFollowupTask(new FollowupTaskRecord
            {
                Title = title,
                Description = description,
                DeviceId = deviceId,
                DeviceName = deviceName,
                DueDate = dueDate,
                Assignee = assignee,
                Status = "Open",
                CreatedBy = role.ToString(),
                CreatedAt = now,
                DedupeKey = dedupe,
            }, now);
            return new AssistantActionResult(
                AssistantActionOutcome.Executed,
                string.Format(AssistantActionVocabulary.FollowupTaskCreated, record.Id, record.Title),
                record.Id,
                true);
        }, now, role);
    }

    private AssistantActionResult SaveAnalysisReport(
        Dictionary<string, string> args,
        DateTime now,
        string? selectedDeviceName,
        UserRole role)
    {
        const string tool = AssistantActionPolicy.ToolSaveAnalysisReport;
        if (!TryRequiredText(Arg(args, "title"), AssistantActionVocabulary.ReportTitleRequired,
                AssistantActionVocabulary.TitleTooLong, MaxTitleLength, out var title, out var problem))
            return Invalid(tool, problem, role);
        if (!TryRequiredText(FirstArg(args, "content", "summary", "report"), AssistantActionVocabulary.ReportContentRequired,
                AssistantActionVocabulary.ReportTooLong, MaxReportLength, out var content, out problem))
            return Invalid(tool, problem, role);
        if (!TryResolveDevice(Arg(args, "device"), selectedDeviceName, required: false,
                out var deviceId, out var deviceName, out problem))
            return Invalid(tool, problem, role);
        var period = Arg(args, "period");

        var dedupe = DedupeKey(tool, title, deviceId, period, content);
        var existing = _store.FindRecentAnalysisReport(dedupe, now);
        if (existing != null)
        {
            _audit.RecordDuplicate(tool, existing.Id, role);
            return new AssistantActionResult(
                AssistantActionOutcome.Duplicate,
                string.Format(AssistantActionVocabulary.AnalysisReportDuplicate, existing.Id),
                existing.Id,
                false);
        }

        var id = _store.PeekAnalysisReportId(now);
        var changes = new List<AssistantActionFieldChange>
        {
            new(AssistantActionVocabulary.FieldReportId, AssistantActionVocabulary.None, id),
            new(AssistantActionVocabulary.FieldReportTitle, AssistantActionVocabulary.None, title),
        };
        if (deviceId.Length > 0)
            changes.Add(new AssistantActionFieldChange(AssistantActionVocabulary.FieldDevice, AssistantActionVocabulary.None, deviceName));
        if (period.Length > 0)
            changes.Add(new AssistantActionFieldChange(AssistantActionVocabulary.FieldPeriod, AssistantActionVocabulary.None, period));
        changes.Add(new AssistantActionFieldChange(AssistantActionVocabulary.FieldContent, AssistantActionVocabulary.None,
            Truncate(content, PreviewContentLength)));

        var preview = new AssistantActionPreview(
            tool,
            AssistantActionLevel.L1,
            AssistantActionVocabulary.TitleSaveAnalysisReport,
            deviceId.Length > 0 ? deviceName : title,
            string.Format(AssistantActionVocabulary.SummaryAnalysisReport, title),
            changes,
            dedupe);

        return _approvals.Execute(preview, () =>
        {
            var record = _store.AddAnalysisReport(new AnalysisReportRecord
            {
                Title = title,
                Content = content,
                DeviceId = deviceId,
                DeviceName = deviceName,
                Period = period,
                CreatedBy = role.ToString(),
                CreatedAt = now,
                DedupeKey = dedupe,
            }, now);
            return new AssistantActionResult(
                AssistantActionOutcome.Executed,
                string.Format(AssistantActionVocabulary.AnalysisReportSaved, record.Id, record.Title),
                record.Id,
                true);
        }, now, role);
    }

    private AssistantActionResult SubmitDiagnosisFeedback(
        Dictionary<string, string> args,
        DateTime now,
        string? selectedDeviceName,
        UserRole role)
    {
        const string tool = AssistantActionPolicy.ToolSubmitDiagnosisFeedback;
        if (_feedback == null)
            return Invalid(tool, AssistantDiagnosisVocabulary.FeedbackNotConfigured, role);
        if (!TryRequiredText(Arg(args, "cause"), AssistantDiagnosisVocabulary.FeedbackCauseRequired,
                AssistantDiagnosisVocabulary.FeedbackCauseTooLong, MaxNoteLength, out var cause, out var problem))
            return Invalid(tool, problem, role);
        var notes = Arg(args, "notes");
        if (notes.Length > MaxNoteLength)
            return Invalid(tool, string.Format(CultureInfo.InvariantCulture, AssistantDiagnosisVocabulary.FeedbackNotesTooLong, MaxNoteLength), role);
        if (!TryResolveDevice(Arg(args, "device"), selectedDeviceName, required: false,
                out var deviceId, out var deviceName, out problem))
            return Invalid(tool, problem, role);

        var incidentId = Arg(args, "incident_id");
        DiagnosisFeedbackTarget target;
        if (_diagnosis != null && deviceId.Length > 0)
        {
            target = _diagnosis.ResolveFeedbackTarget(deviceId, incidentId, now);
            if (incidentId.Length > 0 && target.StartTime == null)
                return Invalid(tool, AssistantDiagnosisVocabulary.FeedbackTargetMissing, role);
        }
        else
        {
            target = new DiagnosisFeedbackTarget(incidentId, "", "", "", null);
        }

        var dedupe = DedupeKey(tool, deviceId, target.IncidentId, cause, notes);
        var existing = _feedback.FindRecent(dedupe, now);
        if (existing != null)
        {
            _audit.RecordDuplicate(tool, existing.Id, role);
            return new AssistantActionResult(
                AssistantActionOutcome.Duplicate,
                string.Format(AssistantDiagnosisVocabulary.FeedbackDuplicate, existing.Id),
                existing.Id,
                false);
        }

        var id = AssistantActionStore.NextId("DF", now, _feedback.Snapshot().Select(record => record.Id));
        var displayDevice = deviceName.Length > 0 ? deviceName : deviceId;
        var changes = new List<AssistantActionFieldChange>
        {
            new(AssistantDiagnosisVocabulary.FieldFeedbackId, AssistantDiagnosisVocabulary.FieldNone, id),
            new(AssistantDiagnosisVocabulary.FieldDevice, AssistantDiagnosisVocabulary.FieldNone,
                displayDevice.Length > 0 ? displayDevice : AssistantDiagnosisVocabulary.FieldNone),
            new(AssistantDiagnosisVocabulary.FieldConfirmedCause, AssistantDiagnosisVocabulary.FieldNone, cause),
        };
        if (target.IncidentId.Length > 0)
            changes.Add(new AssistantActionFieldChange(AssistantDiagnosisVocabulary.FieldIncident, AssistantDiagnosisVocabulary.FieldNone, target.IncidentId));
        if (target.Signature.Length > 0)
            changes.Add(new AssistantActionFieldChange(AssistantDiagnosisVocabulary.FieldSignature, AssistantDiagnosisVocabulary.FieldNone, target.Signature));
        if (notes.Length > 0)
            changes.Add(new AssistantActionFieldChange(AssistantDiagnosisVocabulary.FieldNotes, AssistantDiagnosisVocabulary.FieldNone, notes));

        var preview = new AssistantActionPreview(
            tool,
            AssistantActionLevel.L1,
            AssistantDiagnosisVocabulary.FeedbackTitle,
            displayDevice.Length > 0 ? displayDevice : cause,
            string.Format(AssistantDiagnosisVocabulary.FeedbackSummary, displayDevice.Length > 0 ? displayDevice : "-", cause),
            changes,
            dedupe);

        return _approvals.Execute(preview, () =>
        {
            var record = _feedback.Add(new DiagnosisFeedbackRecord
            {
                DeviceId = deviceId,
                DeviceName = deviceName,
                IncidentId = target.IncidentId,
                Signature = target.Signature,
                FirstOutAlarmId = target.FirstOutAlarmId,
                FirstOutAlarmName = target.FirstOutAlarmName,
                ConfirmedCause = cause,
                Notes = notes,
                ReportedBy = role.ToString(),
                ReportedAt = now,
                DedupeKey = dedupe,
            }, now);
            return new AssistantActionResult(
                AssistantActionOutcome.Executed,
                string.Format(AssistantDiagnosisVocabulary.FeedbackSaved,
                    record.Id,
                    displayDevice.Length > 0 ? displayDevice : "-",
                    cause),
                record.Id,
                true);
        }, now, role);
    }

    private AssistantActionResult ImportKnowledge(
        Dictionary<string, string> args,
        DateTime now,
        string? selectedDeviceName,
        UserRole role)
    {
        const string tool = AssistantActionPolicy.ToolImportKnowledge;
        if (_knowledge == null)
            return Invalid(tool, AssistantKnowledgeVocabulary.NotConfigured, role);
        var path = Arg(args, "path").Trim().Trim('"');
        if (!_knowledge.ValidateFile(path, out _, out var problem))
            return Invalid(tool, problem, role);
        if (!AssistantKnowledgeVocabulary.TryParseDocType(Arg(args, "doc_type"), out var docType))
            return Invalid(tool, AssistantKnowledgeVocabulary.FormatDocTypeInvalid(Arg(args, "doc_type")), role);
        var title = Arg(args, "title").Trim();
        if (title.Length == 0)
            title = Path.GetFileNameWithoutExtension(path);
        if (title.Length > KnowledgeBaseService.MaxTitleLength)
            return Invalid(tool, string.Format(CultureInfo.InvariantCulture,
                AssistantKnowledgeVocabulary.ImportTitleTooLong, KnowledgeBaseService.MaxTitleLength), role);
        var device = AssistantKnowledgeVocabulary.ResolveDeviceFilter(Arg(args, "device"), selectedDeviceName);
        var model = Arg(args, "model").Trim();
        var version = Arg(args, "version").Trim();
        var fileName = Path.GetFileName(path);
        var changes = new List<AssistantActionFieldChange>
        {
            new(AssistantKnowledgeVocabulary.FieldTitle, AssistantKnowledgeVocabulary.FieldNone, title),
            new(AssistantKnowledgeVocabulary.FieldFileName, AssistantKnowledgeVocabulary.FieldNone, fileName),
            new(AssistantKnowledgeVocabulary.FieldDocType, AssistantKnowledgeVocabulary.FieldNone, AssistantKnowledgeVocabulary.DocTypeName(docType)),
            new(AssistantKnowledgeVocabulary.FieldDevice, AssistantKnowledgeVocabulary.FieldNone, device.Length > 0 ? device : AssistantKnowledgeVocabulary.FieldNone),
            new(AssistantKnowledgeVocabulary.FieldModel, AssistantKnowledgeVocabulary.FieldNone, model.Length > 0 ? model : AssistantKnowledgeVocabulary.FieldNone),
            new(AssistantKnowledgeVocabulary.FieldVersion, AssistantKnowledgeVocabulary.FieldNone, version.Length > 0 ? version : AssistantKnowledgeVocabulary.FieldNone),
        };
        var preview = new AssistantActionPreview(
            tool,
            AssistantActionLevel.L1,
            AssistantKnowledgeVocabulary.ImportTitle,
            title,
            AssistantKnowledgeVocabulary.FormatImportSummary(title, docType, device, model, version),
            changes,
            "");
        return _approvals.Execute(preview, () =>
        {
            var result = _knowledge.Import(
                new KnowledgeImportRequest(path, "", title, docType, device, model, version, role.ToString()),
                now);
            if (!result.Success || result.Document == null)
                return new AssistantActionResult(AssistantActionOutcome.Failed, result.Message, null, false);
            return new AssistantActionResult(AssistantActionOutcome.Executed, result.Message, result.Document.Id, true);
        }, now, role);
    }

    private AssistantActionResult DeleteKnowledge(
        Dictionary<string, string> args,
        DateTime now,
        string? selectedDeviceName,
        UserRole role)
    {
        const string tool = AssistantActionPolicy.ToolDeleteKnowledge;
        if (_knowledge == null)
            return Invalid(tool, AssistantKnowledgeVocabulary.NotConfigured, role);
        var query = Arg(args, "id").Trim();
        if (query.Length == 0)
            return Invalid(tool, AssistantKnowledgeVocabulary.DeleteIdRequired, role);
        var lookup = _knowledge.Lookup(null, query);
        if (lookup.Ambiguous)
            return Invalid(tool, AssistantKnowledgeVocabulary.FormatDeleteAmbiguous(query, lookup.Matches), role);
        if (!lookup.Found || lookup.Document == null)
            return Invalid(tool, string.Format(CultureInfo.InvariantCulture, AssistantKnowledgeVocabulary.DeleteNotFound, query), role);
        var document = lookup.Document;
        var dedupe = DedupeKey(tool, document.Id);
        var changes = new List<AssistantActionFieldChange>
        {
            new(AssistantKnowledgeVocabulary.FieldDocumentId, document.Id, AssistantKnowledgeVocabulary.FieldNone),
            new(AssistantKnowledgeVocabulary.FieldTitle, document.Title, AssistantKnowledgeVocabulary.FieldNone),
            new(AssistantKnowledgeVocabulary.FieldFileName, document.FileName, AssistantKnowledgeVocabulary.FieldNone),
            new(AssistantKnowledgeVocabulary.FieldChunks, document.ChunkCount.ToString(CultureInfo.InvariantCulture), "0"),
        };
        var preview = new AssistantActionPreview(
            tool,
            AssistantActionLevel.L2,
            AssistantKnowledgeVocabulary.DeleteTitle,
            document.Title,
            AssistantKnowledgeVocabulary.FormatDeleteSummary(document),
            changes,
            dedupe);
        return _approvals.Execute(preview, () =>
        {
            var result = _knowledge.Delete(null, document.Id, now);
            if (!result.Success)
                return new AssistantActionResult(AssistantActionOutcome.Failed, result.Message, null, false);
            return new AssistantActionResult(AssistantActionOutcome.Executed, result.Message, document.Id, true);
        }, now, role);
    }

    private AssistantActionResult RecordRepairAction(
        Dictionary<string, string> args,
        DateTime now,
        string? selectedDeviceName,
        UserRole role)
    {
        const string tool = AssistantActionPolicy.ToolRecordRepairAction;
        if (_faultExperience == null)
            return Invalid(tool, AssistantFaultExperienceVocabulary.NotConfigured, role);
        var actionText = FirstArg(args, "action", "measure", "content");
        if (!TryRequiredText(actionText, AssistantFaultExperienceVocabulary.ActionRequired,
                string.Format(CultureInfo.InvariantCulture, AssistantFaultExperienceVocabulary.ActionTooLong, FaultExperienceService.MaxActionLength),
                FaultExperienceService.MaxActionLength, out var text, out var problem))
            return Invalid(tool, problem, role);
        var technician = Arg(args, "technician");
        if (technician.Length > FaultExperienceService.MaxTechnicianLength)
            return Invalid(tool, string.Format(CultureInfo.InvariantCulture,
                AssistantFaultExperienceVocabulary.TechnicianTooLong, FaultExperienceService.MaxTechnicianLength), role);
        if (!TryParseMinutes(FirstArg(args, "duration_minutes", "duration", "minutes"), out var minutes))
            return Invalid(tool, AssistantFaultExperienceVocabulary.DurationInvalid, role);
        var notes = Arg(args, "notes");
        if (notes.Length > FaultExperienceService.MaxNotesLength)
            return Invalid(tool, string.Format(CultureInfo.InvariantCulture,
                AssistantFaultExperienceVocabulary.NotesTooLong, FaultExperienceService.MaxNotesLength), role);

        var lookup = _faultExperience.ResolveTargetCase(Arg(args, "case_id"), Arg(args, "device"), selectedDeviceName);
        if (!lookup.Found || lookup.Case == null)
            return Invalid(tool, lookup.Problem, role);
        var current = lookup.Case;
        var changes = new List<AssistantActionFieldChange>
        {
            new(AssistantFaultExperienceVocabulary.FieldCaseId, AssistantFaultExperienceVocabulary.FieldNone, current.CaseId),
            new(AssistantFaultExperienceVocabulary.FieldDevice, AssistantFaultExperienceVocabulary.FieldNone,
                current.DeviceName.Length > 0 ? current.DeviceName : AssistantFaultExperienceVocabulary.FieldNone),
            new(AssistantFaultExperienceVocabulary.FieldAction, AssistantFaultExperienceVocabulary.FieldNone, text),
        };
        if (technician.Length > 0)
            changes.Add(new AssistantActionFieldChange(AssistantFaultExperienceVocabulary.FieldTechnician, AssistantFaultExperienceVocabulary.FieldNone, technician));
        if (minutes.HasValue)
            changes.Add(new AssistantActionFieldChange(AssistantFaultExperienceVocabulary.FieldDuration, AssistantFaultExperienceVocabulary.FieldNone,
                AssistantFaultExperienceVocabulary.FormatDuration(minutes)));

        var preview = new AssistantActionPreview(
            tool,
            AssistantActionLevel.L1,
            AssistantFaultExperienceVocabulary.ActionPreviewTitle,
            current.CaseId,
            AssistantFaultExperienceVocabulary.FormatActionSummary(current.CaseId, current.DeviceName, text),
            changes,
            "");
        return _approvals.Execute(preview, () =>
        {
            var result = _faultExperience.RecordRepairAction(current.CaseId, null, null, text, technician, minutes, notes, role, now);
            if (!result.Success)
                return new AssistantActionResult(AssistantActionOutcome.Failed, result.Message, null, false);
            return new AssistantActionResult(AssistantActionOutcome.Executed, result.Message, current.CaseId, true);
        }, now, role);
    }

    private AssistantActionResult RecordRepairResult(
        Dictionary<string, string> args,
        DateTime now,
        string? selectedDeviceName,
        UserRole role)
    {
        const string tool = AssistantActionPolicy.ToolRecordRepairResult;
        if (_faultExperience == null)
            return Invalid(tool, AssistantFaultExperienceVocabulary.NotConfigured, role);
        if (!TryRequiredText(Arg(args, "cause"), AssistantFaultExperienceVocabulary.CauseRequired,
                string.Format(CultureInfo.InvariantCulture, AssistantFaultExperienceVocabulary.CauseTooLong, FaultExperienceService.MaxCauseLength),
                FaultExperienceService.MaxCauseLength, out var causeText, out var problem))
            return Invalid(tool, problem, role);
        if (!TryRequiredText(FirstArg(args, "solution", "fix", "method"), AssistantFaultExperienceVocabulary.SolutionRequired,
                string.Format(CultureInfo.InvariantCulture, AssistantFaultExperienceVocabulary.SolutionTooLong, FaultExperienceService.MaxSolutionLength),
                FaultExperienceService.MaxSolutionLength, out var solutionText, out problem))
            return Invalid(tool, problem, role);
        var notes = Arg(args, "notes");
        if (notes.Length > FaultExperienceService.MaxNotesLength)
            return Invalid(tool, string.Format(CultureInfo.InvariantCulture,
                AssistantFaultExperienceVocabulary.NotesTooLong, FaultExperienceService.MaxNotesLength), role);
        if (!TryParseMinutes(FirstArg(args, "downtime_minutes", "duration_minutes", "duration"), out var minutes))
            return Invalid(tool, AssistantFaultExperienceVocabulary.DurationInvalid, role);
        if (!AssistantFaultExperienceVocabulary.TryParseRecovered(FirstArg(args, "recovered", "recovery_verified", "verified"), out var recovered))
            return Invalid(tool, AssistantFaultExperienceVocabulary.RecoveredInvalid, role);

        var lookup = _faultExperience.ResolveTargetCase(Arg(args, "case_id"), Arg(args, "device"), selectedDeviceName);
        if (!lookup.Found || lookup.Case == null)
            return Invalid(tool, lookup.Problem, role);
        var current = lookup.Case;
        var changes = new List<AssistantActionFieldChange>
        {
            new(AssistantFaultExperienceVocabulary.FieldCaseId, AssistantFaultExperienceVocabulary.FieldNone, current.CaseId),
            new(AssistantFaultExperienceVocabulary.FieldDevice, AssistantFaultExperienceVocabulary.FieldNone,
                current.DeviceName.Length > 0 ? current.DeviceName : AssistantFaultExperienceVocabulary.FieldNone),
            new(AssistantFaultExperienceVocabulary.FieldCause, AssistantFaultExperienceVocabulary.FieldNone, causeText),
            new(AssistantFaultExperienceVocabulary.FieldSolution, AssistantFaultExperienceVocabulary.FieldNone, solutionText),
            new(AssistantFaultExperienceVocabulary.FieldRecovered, AssistantFaultExperienceVocabulary.FieldNone,
                recovered ? AssistantFaultExperienceVocabulary.RecoveredYes : AssistantFaultExperienceVocabulary.RecoveredNo),
        };
        if (minutes.HasValue)
            changes.Add(new AssistantActionFieldChange(AssistantFaultExperienceVocabulary.FieldDuration, AssistantFaultExperienceVocabulary.FieldNone,
                AssistantFaultExperienceVocabulary.FormatDuration(minutes)));
        if (recovered)
            changes.Add(new AssistantActionFieldChange(AssistantFaultExperienceVocabulary.FieldStatus,
                AssistantFaultExperienceVocabulary.StatusName(current.Status),
                AssistantFaultExperienceVocabulary.StatusName(FaultCaseStatus.Confirmed)));

        var preview = new AssistantActionPreview(
            tool,
            AssistantActionLevel.L1,
            AssistantFaultExperienceVocabulary.ResultPreviewTitle,
            current.CaseId,
            AssistantFaultExperienceVocabulary.FormatResultSummary(current.CaseId, current.DeviceName, causeText, recovered),
            changes,
            DedupeKey(tool, current.CaseId, causeText, solutionText, recovered ? "1" : "0"));
        return _approvals.Execute(preview, () =>
        {
            var result = _faultExperience.RecordRepairResult(current.CaseId, null, null, causeText, solutionText, recovered, minutes, notes, role, now);
            if (!result.Success)
                return new AssistantActionResult(AssistantActionOutcome.Failed, result.Message, null, false);
            return new AssistantActionResult(AssistantActionOutcome.Executed, result.Message, current.CaseId, true);
        }, now, role);
    }

    private AssistantActionResult SubmitCaseFeedback(
        Dictionary<string, string> args,
        DateTime now,
        string? selectedDeviceName,
        UserRole role)
    {
        const string tool = AssistantActionPolicy.ToolSubmitCaseFeedback;
        if (_faultExperience == null)
            return Invalid(tool, AssistantFaultExperienceVocabulary.NotConfigured, role);
        var verdictText = FirstArg(args, "verdict", "feedback", "result");
        if (!AssistantFaultExperienceVocabulary.TryParseVerdict(verdictText, out var verdict))
            return Invalid(tool, string.Format(CultureInfo.InvariantCulture,
                AssistantFaultExperienceVocabulary.FeedbackVerdictInvalid, verdictText), role);
        var comment = Arg(args, "comment");
        if (comment.Length > FaultExperienceService.MaxCommentLength)
            return Invalid(tool, string.Format(CultureInfo.InvariantCulture,
                AssistantFaultExperienceVocabulary.FeedbackCommentTooLong, FaultExperienceService.MaxCommentLength), role);

        var lookup = _faultExperience.ResolveTargetCase(Arg(args, "case_id"), Arg(args, "device"), selectedDeviceName);
        if (!lookup.Found || lookup.Case == null)
            return Invalid(tool, lookup.Problem, role);
        var current = lookup.Case;
        var changes = new List<AssistantActionFieldChange>
        {
            new(AssistantFaultExperienceVocabulary.FieldCaseId, AssistantFaultExperienceVocabulary.FieldNone, current.CaseId),
            new(AssistantFaultExperienceVocabulary.FieldDevice, AssistantFaultExperienceVocabulary.FieldNone,
                current.DeviceName.Length > 0 ? current.DeviceName : AssistantFaultExperienceVocabulary.FieldNone),
            new(AssistantFaultExperienceVocabulary.FieldVerdict, AssistantFaultExperienceVocabulary.FieldNone,
                AssistantFaultExperienceVocabulary.VerdictName(verdict)),
        };
        if (comment.Length > 0)
            changes.Add(new AssistantActionFieldChange(AssistantFaultExperienceVocabulary.FieldComment, AssistantFaultExperienceVocabulary.FieldNone, comment));

        var preview = new AssistantActionPreview(
            tool,
            AssistantActionLevel.L1,
            AssistantFaultExperienceVocabulary.FeedbackPreviewTitle,
            current.CaseId,
            AssistantFaultExperienceVocabulary.FormatFeedbackSummary(current.CaseId, verdict),
            changes,
            DedupeKey(tool, current.CaseId, verdict.ToString(), comment));
        return _approvals.Execute(preview, () =>
        {
            var result = _faultExperience.SubmitFeedback(current.CaseId, null, null, verdict, comment, role, now);
            if (!result.Success)
                return new AssistantActionResult(AssistantActionOutcome.Failed, result.Message, null, false);
            return new AssistantActionResult(AssistantActionOutcome.Executed, result.Message, current.CaseId, true);
        }, now, role);
    }

    private static bool TryParseMinutes(string? text, out int? minutes)
    {
        minutes = null;
        var value = (text ?? "").Trim();
        if (value.Length == 0)
            return true;
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed >= 0 && parsed <= 100000)
        {
            minutes = parsed;
            return true;
        }
        return false;
    }

    private AssistantActionResult Invalid(string tool, string message, UserRole role)
    {
        _audit.RecordInvalid(tool, message, role);
        return new AssistantActionResult(AssistantActionOutcome.Invalid, message, null, false);
    }

    private bool TryResolveDevice(
        string? raw,
        string? selectedDeviceName,
        bool required,
        out string id,
        out string name,
        out string problem)
    {
        problem = "";
        id = "";
        name = "";
        var wanted = (raw ?? "").Trim();
        if (wanted.Length == 0 || AssistantEvidenceVocabulary.CurrentDeviceWords.Contains(wanted))
            wanted = (selectedDeviceName ?? "").Trim();
        if (wanted.Length == 0)
        {
            if (required)
            {
                problem = AssistantActionVocabulary.DeviceRequired;
                return false;
            }

            return true;
        }

        if (_devices != null)
        {
            var match = _devices.GetDevicesSnapshot().FirstOrDefault(device =>
                string.Equals(device.Id, wanted, StringComparison.OrdinalIgnoreCase)
                || string.Equals(device.Name, wanted, StringComparison.OrdinalIgnoreCase));
            if (match == null)
            {
                problem = string.Format(AssistantActionVocabulary.DeviceNotFound, wanted);
                return false;
            }

            id = match.Id;
            name = match.Name;
            return true;
        }

        id = wanted;
        name = wanted;
        return true;
    }

    private static bool TryRequiredText(
        string? raw,
        string requiredMessage,
        string tooLongTemplate,
        int maxLength,
        out string value,
        out string problem)
    {
        value = (raw ?? "").Trim();
        problem = "";
        if (value.Length == 0)
        {
            problem = requiredMessage;
            return false;
        }

        if (value.Length > maxLength)
        {
            problem = string.Format(CultureInfo.InvariantCulture, tooLongTemplate, maxLength);
            return false;
        }

        return true;
    }

    private static bool TryNormalize(
        Dictionary<string, string> args,
        string key,
        IReadOnlyDictionary<string, string> aliases,
        string fallback,
        string invalidMessage,
        out string canonical,
        out string problem)
    {
        problem = "";
        var raw = Arg(args, key);
        if (raw.Length == 0)
        {
            canonical = fallback;
            return true;
        }

        if (aliases.TryGetValue(raw, out var mapped))
        {
            canonical = mapped;
            return true;
        }

        canonical = "";
        problem = invalidMessage;
        return false;
    }

    private static bool TryParseDueDate(string? raw, DateTime now, out string due, out string problem)
    {
        due = "";
        problem = "";
        var text = (raw ?? "").Trim();
        if (text.Length == 0)
            return true;
        if (DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            || DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            due = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return true;
        }

        foreach (var (alias, offset, wholeDay) in AssistantEvidenceVocabulary.TimeAliases)
        {
            if (wholeDay && string.Equals(text, alias, StringComparison.Ordinal))
            {
                due = now.Date.AddDays(offset).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                return true;
            }
        }

        problem = string.Format(AssistantActionVocabulary.DueDateInvalid, text);
        return false;
    }

    private static string Truncate(string text, int max)
        => text.Length <= max ? text : text[..max] + "…";

    private static string DedupeKey(params string?[] parts)
    {
        var normalized = string.Join("|", parts.Select(part => Normalize(part ?? "")));
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(hash);
    }

    private static string Normalize(string text)
        => string.Join(" ", text.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    private static string Arg(Dictionary<string, string> args, string key)
        => args.TryGetValue(key, out var value) ? (value ?? "").Trim() : "";

    private static string FirstArg(Dictionary<string, string> args, params string[] keys)
    {
        foreach (var key in keys)
        {
            var value = Arg(args, key);
            if (value.Length > 0)
                return value;
        }

        return "";
    }

    private static Dictionary<string, string> ReadArgs(string? json)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json))
            return result;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return result;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                result[property.Name] = property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString() ?? "",
                    JsonValueKind.Number => property.Value.GetRawText(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    _ => "",
                };
            }
        }
        catch (JsonException)
        {
            // 参数不是合法 JSON 时按空参数处理，由各工具的必填校验给出明确提示。
        }

        return result;
    }
}
