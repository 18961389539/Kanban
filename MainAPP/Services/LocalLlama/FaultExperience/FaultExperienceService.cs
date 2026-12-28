using System.Globalization;
using System.Text.Json;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>
/// 历史维修经验自动积累（P1-02）：
/// 故障发生 → 自动收集报警/状态/产量证据并生成待确认案例 → 检索过去 3 个月相似故障并统计已确认原因 →
/// 输出排查建议与相关手册 → 维修人员记录措施、实际原因、解决方法并验证设备恢复 → 案例转为正式维修经验。
/// </summary>
public sealed class FaultExperienceService
{
    public const int MaxActionLength = 1000;
    public const int MaxCauseLength = 300;
    public const int MaxSolutionLength = 1000;
    public const int MaxNotesLength = 1000;
    public const int MaxCommentLength = 500;
    public const int MaxTechnicianLength = 80;

    private readonly FaultCaseStore _store;
    private readonly IHistoryService _history;
    private readonly RootCauseAnalyzer _analyzer;
    private readonly DeviceRepository? _devices;
    private readonly KnowledgeBaseService? _knowledge;
    private readonly FaultExperienceOptions _options;
    private readonly FaultSimilarityCalculator _similarity = new();
    private readonly FaultEvidenceCollector _evidence;
    private readonly string _customerId;

    public FaultExperienceService(
        FaultCaseStore store,
        IHistoryService history,
        RootCauseAnalyzer analyzer,
        DeviceRepository? devices = null,
        KnowledgeBaseService? knowledge = null,
        FaultExperienceOptions? options = null,
        string? customerId = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _analyzer = analyzer ?? throw new ArgumentNullException(nameof(analyzer));
        _devices = devices;
        _knowledge = knowledge;
        _options = options ?? new FaultExperienceOptions();
        _evidence = new FaultEvidenceCollector(history, _analyzer.Options);
        var configured = customerId ?? Environment.GetEnvironmentVariable("KANBAN_CUSTOMER_ID");
        var value = (configured ?? "").Trim();
        _customerId = value.Length == 0 ? NormalizeCustomer(_options.DefaultCustomerId) : value;
    }

    public FaultCaseStore Store => _store;

    public FaultExperienceOptions Options => _options;

    public string CustomerId => _customerId;

    public static string NormalizeCustomer(string? customerId)
    {
        var value = (customerId ?? "").Trim();
        return value.Length == 0 ? "default" : value;
    }

    /// <summary>
    /// 分析当前故障并自动积累维修经验：构建报警事件 → 复用根因分析 → 自动采集证据 →
    /// 检索历史相似案例与原因分布 → 保存待确认案例（同一报警事件不重复建档）。
    /// </summary>
    public FaultExperienceReport Analyze(DateTime now, string? deviceName, string? periodText, string? selectedDeviceName)
    {
        var diagnosis = _analyzer.Analyze(now, deviceName, periodText, selectedDeviceName);
        if (diagnosis.Incident == null)
        {
            var problem = string.IsNullOrWhiteSpace(diagnosis.ConclusionText)
                ? AssistantFaultExperienceVocabulary.NoIncident
                : diagnosis.ConclusionText;
            return new FaultExperienceReport { Problem = problem };
        }

        var incident = diagnosis.Incident;
        var existing = _store.FindByIncident(CustomerId, incident.Id);
        if (existing != null)
            return BuildReport(existing, now);
        return Capture(diagnosis, incident, now);
    }

    /// <summary>将已确认的根因诊断结论一键沉淀为正式故障经验案例，供后续同类报警检索引用。</summary>
    public FaultCaseRecord? SaveFromDiagnosis(
        DiagnosisReport? report,
        string? actualCause,
        string? solution,
        DateTime now)
    {
        if (report?.Incident is not { } incident)
            return null;

        var existing = _store.FindByIncident(CustomerId, incident.Id);
        var record = existing ?? Capture(report, incident, now).Case;
        if (record == null)
            return null;

        var cause = (actualCause ?? report.Candidates.FirstOrDefault()?.Name ?? "").Trim();
        var sol = (solution ?? "").Trim();
        if (cause.Length > MaxCauseLength)
            cause = cause[..MaxCauseLength];
        if (sol.Length > MaxSolutionLength)
            sol = sol[..MaxSolutionLength];

        var updated = record with
        {
            ActualCause = cause.Length > 0 ? cause : record.ActualCause,
            Solution = sol.Length > 0 ? sol : record.Solution,
            Status = FaultCaseStatus.Confirmed,
            ConfirmedAt = record.ConfirmedAt ?? now,
            UpdatedAt = now,
        };
        _store.UpdateCase(updated);
        return updated;
    }

    /// <summary>检索与当前诊断事件相似的历史故障经验摘要。</summary>
    public IReadOnlyList<FaultSimilarCase> FindSimilarForDiagnosis(DiagnosisReport? report)
        => report?.Incident is { } incident
            ? FindSimilarForIncident(CustomerId, incident)
            : [];

    public IReadOnlyList<FaultCaseRecord> ListCases(string? device, FaultCaseStatus? status, string? periodText, DateTime now)
    {
        DateTime? from = null;
        DateTime? to = null;
        if (!string.IsNullOrWhiteSpace(periodText))
        {
            try
            {
                var windows = AssistantQuery.ReadWindows(periodText, now);
                if (windows.Count > 0)
                {
                    from = windows.Min(window => window.From);
                    to = windows.Max(window => window.To);
                }
            }
            catch (Exception)
            {
            }
        }
        return _store.QueryCases(CustomerId, device, status, from, to, 100);
    }

    /// <summary>按案例编号定位；未给编号时按设备取最新待确认案例。</summary>
    public FaultCaseLookup ResolveTargetCase(string? caseId, string? device, string? selectedDeviceName)
    {
        var customer = CustomerId;
        var id = (caseId ?? "").Trim();
        if (id.Length > 0)
        {
            var record = _store.GetCase(customer, id);
            return record != null
                ? new FaultCaseLookup(true, record, "")
                : new FaultCaseLookup(false, null, AssistantFaultExperienceVocabulary.FormatCaseNotFound(id));
        }

        var target = AssistantKnowledgeVocabulary.ResolveDeviceFilter(device, selectedDeviceName);
        if (target.Length == 0)
            return new FaultCaseLookup(false, null, AssistantFaultExperienceVocabulary.CaseIdRequired);
        var pending = _store.QueryCases(customer, target, FaultCaseStatus.Pending, null, null, 20);
        var latest = pending.OrderByDescending(item => item.OccurredAt).ThenByDescending(item => item.CreatedAt).FirstOrDefault();
        return latest != null
            ? new FaultCaseLookup(true, latest, "")
            : new FaultCaseLookup(false, null, AssistantFaultExperienceVocabulary.FormatNoPendingCase(target));
    }

    public FaultRepairActionResult RecordRepairAction(
        string? caseId,
        string? device,
        string? selectedDeviceName,
        string? action,
        string? technician,
        int? durationMinutes,
        string? notes,
        UserRole role,
        DateTime now)
    {
        var text = (action ?? "").Trim();
        if (text.Length == 0)
            return new FaultRepairActionResult(false, null, null, AssistantFaultExperienceVocabulary.ActionRequired);
        var lookup = ResolveTargetCase(caseId, device, selectedDeviceName);
        if (!lookup.Found || lookup.Case == null)
            return new FaultRepairActionResult(false, null, null, lookup.Problem);

        var current = lookup.Case;
        var record = _store.AddRepairAction(new FaultRepairActionRecord
        {
            CaseId = current.CaseId,
            Action = text,
            Technician = (technician ?? "").Trim(),
            PerformedAt = now,
            DurationMinutes = durationMinutes,
            Notes = (notes ?? "").Trim(),
        });
        var updated = current with
        {
            RepairDurationMinutes = current.RepairDurationMinutes ?? durationMinutes,
            UpdatedAt = now,
        };
        _store.UpdateCase(updated);
        return new FaultRepairActionResult(true, record, updated,
            AssistantFaultExperienceVocabulary.FormatActionSaved(current.CaseId, text));
    }

    /// <summary>记录实际原因、解决方法与恢复验证；设备已验证恢复的案例转为已确认的正式维修经验。</summary>
    public FaultRepairResultOutcome RecordRepairResult(
        string? caseId,
        string? device,
        string? selectedDeviceName,
        string? cause,
        string? solution,
        bool recoveryVerified,
        int? downtimeMinutes,
        string? notes,
        UserRole role,
        DateTime now)
    {
        var causeText = (cause ?? "").Trim();
        if (causeText.Length == 0)
            return new FaultRepairResultOutcome(false, null, null, AssistantFaultExperienceVocabulary.CauseRequired);
        var solutionText = (solution ?? "").Trim();
        if (solutionText.Length == 0)
            return new FaultRepairResultOutcome(false, null, null, AssistantFaultExperienceVocabulary.SolutionRequired);
        var lookup = ResolveTargetCase(caseId, device, selectedDeviceName);
        if (!lookup.Found || lookup.Case == null)
            return new FaultRepairResultOutcome(false, null, null, lookup.Problem);

        var current = lookup.Case;
        var notesText = (notes ?? "").Trim();
        var resultRecord = _store.AddRepairResult(new FaultRepairResultRecord
        {
            CaseId = current.CaseId,
            ActualCause = causeText,
            Solution = solutionText,
            RecoveryVerified = recoveryVerified,
            DowntimeMinutes = downtimeMinutes,
            Notes = notesText,
            RepairedBy = role.ToString(),
            RepairedAt = now,
        });

        var newVersion = current.KnowledgeVersion;
        if (recoveryVerified)
        {
            var confirmedCount = _store.CountCases(current.CustomerId, FaultCaseStatus.Confirmed)
                + (current.Status == FaultCaseStatus.Confirmed ? 0 : 1);
            newVersion = _store.BumpKnowledgeVersion(
                AssistantFaultExperienceVocabulary.VersionConfirmKind,
                AssistantFaultExperienceVocabulary.FormatVersionConfirmSummary(current.CaseId, causeText, current.DeviceName),
                confirmedCount,
                now);
        }

        var updated = current with
        {
            ActualCause = causeText,
            Solution = solutionText,
            RepairDurationMinutes = downtimeMinutes ?? current.RepairDurationMinutes,
            Status = recoveryVerified
                ? FaultCaseStatus.Confirmed
                : current.Status == FaultCaseStatus.Rejected ? FaultCaseStatus.Pending : current.Status,
            ConfirmedAt = recoveryVerified ? now : current.ConfirmedAt,
            ConfirmedBy = recoveryVerified ? role.ToString() : current.ConfirmedBy,
            KnowledgeVersion = recoveryVerified ? newVersion : current.KnowledgeVersion,
            UpdatedAt = now,
            Notes = notesText.Length > 0 ? notesText : current.Notes,
        };
        _store.UpdateCase(updated);

        var message = recoveryVerified
            ? AssistantFaultExperienceVocabulary.FormatResultSavedConfirmed(current.CaseId, causeText, newVersion)
            : AssistantFaultExperienceVocabulary.FormatResultSavedPending(current.CaseId, causeText);
        return new FaultRepairResultOutcome(true, resultRecord, updated, message);
    }

    public FaultFeedbackOutcome SubmitFeedback(
        string? caseId,
        string? device,
        string? selectedDeviceName,
        CaseFeedbackVerdict verdict,
        string? comment,
        UserRole role,
        DateTime now)
    {
        var lookup = ResolveTargetCase(caseId, device, selectedDeviceName);
        if (!lookup.Found || lookup.Case == null)
            return new FaultFeedbackOutcome(false, null, lookup.Problem);
        var text = (comment ?? "").Trim();
        var record = _store.AddFeedback(new FaultCaseFeedbackRecord
        {
            CaseId = lookup.Case.CaseId,
            Verdict = verdict,
            Comment = text,
            SubmittedBy = role.ToString(),
            SubmittedAt = now,
        });
        return new FaultFeedbackOutcome(true, record,
            AssistantFaultExperienceVocabulary.FormatFeedbackSaved(lookup.Case.CaseId, verdict));
    }

    private FaultExperienceReport Capture(DiagnosisReport diagnosis, AlarmIncident incident, DateTime now)
    {
        var customer = CustomerId;
        var similar = FindSimilarForIncident(customer, incident);
        var statistics = ComputeStatistics(similar);
        var manuals = SearchRelatedManuals(incident.DeviceName, incident.FirstOutAlarmName, customer);
        var suggestions = BuildSuggestions(diagnosis, statistics);
        var caseId = BuildCaseId(incident);

        var evidence = _evidence.Collect(incident, caseId, manuals).ToList();
        if (similar.Count > 0)
        {
            evidence.Add(new FaultEvidenceRecord
            {
                CaseId = caseId,
                Type = FaultEvidenceType.SimilarCase,
                Description = string.Format(CultureInfo.InvariantCulture,
                    AssistantFaultExperienceVocabulary.EvidenceSimilarSummary, similar.Count, _options.WindowDays),
                Source = AssistantFaultExperienceVocabulary.EvidenceSourceDiagnosis,
                ObservedAt = incident.StartTime,
                Value = similar.Count.ToString(CultureInfo.InvariantCulture),
            });
        }

        var record = new FaultCaseRecord
        {
            CaseId = caseId,
            CustomerId = customer,
            DeviceId = incident.DeviceId,
            DeviceName = incident.DeviceName,
            DeviceModel = ResolveDeviceModel(incident.DeviceId),
            IncidentId = incident.Id,
            IncidentSignature = incident.Signature,
            FirstOutAlarmId = incident.FirstOutAlarmId,
            FirstOutAlarmName = incident.FirstOutAlarmName,
            AlarmNames = string.Join("、", incident.Alarms.Select(alarm => alarm.AlarmName).Where(name => name.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)),
            Status = FaultCaseStatus.Pending,
            Source = "Auto",
            IsAiGenerated = true,
            AiSuggestedCause = diagnosis.PrimaryCandidate?.Name ?? "",
            AiConfidence = diagnosis.PrimaryCandidate?.Confidence ?? 0,
            AiConclusion = diagnosis.ConclusionText,
            Suggestions = JsonSerializer.Serialize(suggestions),
            OccurredAt = incident.StartTime,
            EndedAt = incident.EndTime,
            CreatedAt = now,
            UpdatedAt = now,
            KnowledgeVersion = _store.CurrentKnowledgeVersion(),
        };

        var links = similar.Select(item => new FaultSimilarityLink
        {
            CaseId = caseId,
            RelatedCaseId = item.Case.CaseId,
            Similarity = item.Similarity,
            DeviceMatch = item.DeviceMatch,
            AlarmSimilarity = item.AlarmSimilarity,
            Reason = item.Reason,
            CreatedAt = now,
        }).ToList();
        _store.AddCase(record, evidence, links);

        return new FaultExperienceReport
        {
            Case = record,
            SimilarCases = similar,
            Statistics = statistics,
            Suggestions = suggestions,
            Evidence = evidence,
            RelatedManuals = manuals,
        };
    }

    private FaultExperienceReport BuildReport(FaultCaseRecord current, DateTime now)
    {
        var similar = FindSimilarForCase(current);
        var statistics = ComputeStatistics(similar);
        var suggestions = ReadSuggestions(current.Suggestions);
        if (suggestions.Count == 0)
            suggestions = BuildSuggestions(null, statistics);
        var evidence = _store.GetEvidence(current.CaseId);
        var manuals = SearchRelatedManuals(current.DeviceName, current.FirstOutAlarmName, current.CustomerId);
        return new FaultExperienceReport
        {
            Case = current,
            SimilarCases = similar,
            Statistics = statistics,
            Suggestions = suggestions,
            Evidence = evidence,
            RelatedManuals = manuals,
        };
    }

    private IReadOnlyList<FaultSimilarCase> FindSimilarForIncident(string customer, AlarmIncident incident)
    {
        var probe = new FaultCaseRecord
        {
            CustomerId = customer,
            DeviceId = incident.DeviceId,
            DeviceName = incident.DeviceName,
            FirstOutAlarmId = incident.FirstOutAlarmId,
            FirstOutAlarmName = incident.FirstOutAlarmName,
            IncidentSignature = incident.Signature,
            OccurredAt = incident.StartTime,
        };
        var start = incident.StartTime;
        var from = start.AddDays(-Math.Max(1, _options.WindowDays));
        var candidates = _store.QueryCases(customer, null, null, from, start.AddSeconds(-1), 500);
        return RankSimilar(probe, candidates);
    }

    private IReadOnlyList<FaultSimilarCase> FindSimilarForCase(FaultCaseRecord current)
    {
        var start = current.OccurredAt;
        var from = start.AddDays(-Math.Max(1, _options.WindowDays));
        var candidates = _store.QueryCases(current.CustomerId, null, null, from, start.AddSeconds(-1), 500)
            .Where(item => !string.Equals(item.CaseId, current.CaseId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return RankSimilar(current, candidates);
    }

    private IReadOnlyList<FaultSimilarCase> RankSimilar(FaultCaseRecord probe, IReadOnlyList<FaultCaseRecord> candidates)
    {
        var similar = new List<FaultSimilarCase>();
        foreach (var candidate in candidates)
        {
            if (string.Equals(candidate.CaseId, probe.CaseId, StringComparison.OrdinalIgnoreCase))
                continue;
            var result = _similarity.Compare(probe, candidate);
            if (result.Similarity + 1e-9 < _options.MinSimilarity)
                continue;
            similar.Add(new FaultSimilarCase(candidate, result.Similarity, result.Reason, result.DeviceMatch, result.AlarmSimilarity));
        }
        return similar
            .OrderByDescending(item => item.Similarity)
            .ThenByDescending(item => item.Case.OccurredAt)
            .Take(Math.Max(1, _options.MaxSimilarCases))
            .ToList();
    }

    private FaultCaseStatistics ComputeStatistics(IReadOnlyList<FaultSimilarCase> similar)
    {
        var confirmed = similar.Where(item => item.Case.Status == FaultCaseStatus.Confirmed).ToList();
        var causes = confirmed
            .Where(item => item.Case.ActualCause.Trim().Length > 0)
            .GroupBy(item => item.Case.ActualCause.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group => new FaultCauseCount(group.Key, group.Count()))
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.Cause, StringComparer.Ordinal)
            .ToList();
        var last = confirmed
            .OrderByDescending(item => item.Case.OccurredAt)
            .FirstOrDefault()
            ?? similar.OrderByDescending(item => item.Case.OccurredAt).FirstOrDefault();
        var durations = confirmed
            .Where(item => item.Case.RepairDurationMinutes.HasValue)
            .Select(item => item.Case.RepairDurationMinutes!.Value)
            .ToList();
        return new FaultCaseStatistics
        {
            WindowDays = _options.WindowDays,
            SimilarCount = similar.Count,
            ConfirmedCount = confirmed.Count,
            Causes = causes,
            LastOccurrenceAt = last?.Case.OccurredAt,
            LastRepairDurationMinutes = last?.Case.RepairDurationMinutes,
            AverageRepairDurationMinutes = durations.Count > 0 ? durations.Average() : null,
        };
    }

    private static IReadOnlyList<string> BuildSuggestions(DiagnosisReport? diagnosis, FaultCaseStatistics statistics)
    {
        var suggestions = new List<string>();
        if (statistics.Causes.Count > 0)
        {
            suggestions.Add(string.Format(CultureInfo.InvariantCulture,
                AssistantFaultExperienceVocabulary.SuggestionHistoricalTop,
                statistics.Causes[0].Cause,
                statistics.Causes[0].Count));
        }
        var checks = diagnosis?.PrimaryCandidate?.RecommendedChecks ?? [];
        foreach (var check in checks.Take(3))
        {
            if (!string.IsNullOrWhiteSpace(check) && !suggestions.Contains(check))
                suggestions.Add(check);
        }
        if (suggestions.Count == 0)
            suggestions.Add(AssistantFaultExperienceVocabulary.SuggestionNoHistory);
        return suggestions;
    }

    private IReadOnlyList<KnowledgeSearchHit> SearchRelatedManuals(string deviceName, string alarmName, string customer)
    {
        if (_knowledge == null)
            return [];
        var query = (alarmName ?? "").Trim();
        if (query.Length == 0)
            return [];
        try
        {
            var result = _knowledge.Search(new KnowledgeSearchRequest(query, customer, Limit: 2));
            if (!result.IsEmpty)
                return result.Hits;
            var device = (deviceName ?? "").Trim();
            if (device.Length > 0)
            {
                result = _knowledge.Search(new KnowledgeSearchRequest(device, customer, Limit: 2));
                if (!result.IsEmpty)
                    return result.Hits;
            }
        }
        catch (Exception)
        {
        }
        return [];
    }

    private string ResolveDeviceModel(string deviceId)
    {
        if (_devices == null || string.IsNullOrWhiteSpace(deviceId))
            return "";
        var device = _devices.GetDevicesSnapshot()
            .FirstOrDefault(item => string.Equals(item.Id, deviceId, StringComparison.OrdinalIgnoreCase));
        return device?.MachineType?.Trim() ?? "";
    }

    private static string BuildCaseId(AlarmIncident incident)
    {
        var raw = incident.DeviceId ?? "";
        var suffix = new string(raw.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_').ToArray());
        if (suffix.Length == 0)
            suffix = "device";
        if (suffix.Length > 24)
            suffix = suffix[..24];
        return "FC-" + incident.StartTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + suffix;
    }

    private static IReadOnlyList<string> ReadSuggestions(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];
        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
