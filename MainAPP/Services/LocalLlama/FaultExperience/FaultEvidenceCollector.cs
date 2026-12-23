using System.Globalization;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>
/// 故障证据自动采集：设备发生故障时，把报警事件、状态切换、故障前后产量变化以及相关知识库资料
/// 整理为结构化证据，供维修经验库保存并在后续分析中复用。
/// </summary>
internal sealed class FaultEvidenceCollector
{
    private const int MaxAlarmEvidence = 10;
    private const int MaxStatusEvidence = 5;
    private const int MinProductionWindowMinutes = 5;

    private readonly IHistoryService _history;
    private readonly DiagnosisOptions _options;

    public FaultEvidenceCollector(IHistoryService history, DiagnosisOptions? options = null)
    {
        _history = history;
        _options = options ?? new DiagnosisOptions();
    }

    public IReadOnlyList<FaultEvidenceRecord> Collect(
        AlarmIncident incident,
        string caseId,
        IReadOnlyList<KnowledgeSearchHit>? manuals = null)
    {
        var items = new List<FaultEvidenceRecord>();
        var durationMinutes = Math.Max(0, (incident.EndTime - incident.StartTime).TotalMinutes);
        items.Add(new FaultEvidenceRecord
        {
            CaseId = caseId,
            Type = FaultEvidenceType.Diagnosis,
            Description = string.Format(CultureInfo.InvariantCulture,
                AssistantFaultExperienceVocabulary.EvidenceIncidentSummary,
                incident.Id,
                incident.AlarmCount,
                incident.FirstOutAlarmName,
                Math.Round(durationMinutes, 1)),
            Source = AssistantFaultExperienceVocabulary.EvidenceSourceDiagnosis,
            ObservedAt = incident.StartTime,
            Value = incident.Signature,
        });

        foreach (var alarm in incident.Alarms.Take(MaxAlarmEvidence))
        {
            items.Add(new FaultEvidenceRecord
            {
                CaseId = caseId,
                Type = FaultEvidenceType.Alarm,
                Description = string.Format(CultureInfo.InvariantCulture,
                    AssistantFaultExperienceVocabulary.EvidenceAlarm, alarm.Time, alarm.AlarmName),
                Source = AssistantFaultExperienceVocabulary.EvidenceSourceAlarm,
                ObservedAt = alarm.Time,
                Value = alarm.AlarmId,
            });
        }

        foreach (var change in incident.Timeline.Where(item => item.Kind == DiagnosisTimelineKind.StatusChange).Take(MaxStatusEvidence))
        {
            items.Add(new FaultEvidenceRecord
            {
                CaseId = caseId,
                Type = FaultEvidenceType.StatusTransition,
                Description = string.Format(CultureInfo.InvariantCulture,
                    AssistantFaultExperienceVocabulary.EvidenceStatus, change.Time, change.Label),
                Source = AssistantFaultExperienceVocabulary.EvidenceSourceStatus,
                ObservedAt = change.Time,
                Value = change.Label,
            });
        }

        items.AddRange(CollectProduction(incident, caseId));

        if (manuals != null)
        {
            foreach (var hit in manuals.Take(2))
            {
                var locator = AssistantKnowledgeVocabulary.CitationLocator(hit.Document, hit.PageNumber, hit.Section, hit.ChunkIndex);
                items.Add(new FaultEvidenceRecord
                {
                    CaseId = caseId,
                    Type = FaultEvidenceType.Manual,
                    Description = string.Format(CultureInfo.InvariantCulture,
                        AssistantFaultExperienceVocabulary.EvidenceManual,
                        string.Format(CultureInfo.InvariantCulture, AssistantFaultExperienceVocabulary.EvidenceManualLine, hit.Document.Title, locator, hit.Document.FileName)),
                    Source = AssistantFaultExperienceVocabulary.EvidenceSourceKnowledge,
                    ObservedAt = incident.StartTime,
                    Value = hit.Document.Id,
                });
            }
        }
        return items;
    }

    private IEnumerable<FaultEvidenceRecord> CollectProduction(AlarmIncident incident, string caseId)
    {
        var results = new List<FaultEvidenceRecord>();
        var start = incident.StartTime;
        var length = incident.EndTime - incident.StartTime;
        if (length < TimeSpan.FromMinutes(MinProductionWindowMinutes))
            length = TimeSpan.FromMinutes(MinProductionWindowMinutes);
        var end = start + length;
        var previousStart = start - length;

        List<ProductionLog> current;
        List<ProductionLog> previous;
        try
        {
            current = _history.QueryProductionLogs(start, end, incident.DeviceId) ?? [];
            previous = _history.QueryProductionLogs(previousStart, start, incident.DeviceId) ?? [];
        }
        catch (Exception)
        {
            return results;
        }

        if (current.Count == 0 && previous.Count == 0)
        {
            results.Add(new FaultEvidenceRecord
            {
                CaseId = caseId,
                Type = FaultEvidenceType.Production,
                Description = AssistantFaultExperienceVocabulary.EvidenceNoProduction,
                Source = AssistantFaultExperienceVocabulary.EvidenceSourceProduction,
                ObservedAt = start,
            });
            return results;
        }

        var currentOutput = OutputOf(current);
        var previousOutput = OutputOf(previous);
        results.Add(new FaultEvidenceRecord
        {
            CaseId = caseId,
            Type = FaultEvidenceType.Production,
            Description = string.Format(CultureInfo.InvariantCulture,
                AssistantFaultExperienceVocabulary.EvidenceProductionSummary,
                start, end, currentOutput, previousOutput),
            Source = AssistantFaultExperienceVocabulary.EvidenceSourceProduction,
            ObservedAt = start,
            Value = currentOutput.ToString(CultureInfo.InvariantCulture),
        });
        if (previous.Count >= 2 && previousOutput > 0 && currentOutput < previousOutput)
        {
            var drop = (previousOutput - currentOutput) / (double)previousOutput;
            results.Add(new FaultEvidenceRecord
            {
                CaseId = caseId,
                Type = FaultEvidenceType.Production,
                Description = string.Format(CultureInfo.InvariantCulture,
                    AssistantFaultExperienceVocabulary.EvidenceProductionDrop,
                    drop * 100, currentOutput, previousOutput),
                Source = AssistantFaultExperienceVocabulary.EvidenceSourceProduction,
                ObservedAt = end,
                Value = drop.ToString("0.###", CultureInfo.InvariantCulture),
            });
        }
        return results;
    }

    private static int OutputOf(IReadOnlyList<ProductionLog> logs)
    {
        if (logs.Count < 2)
            return 0;
        var ordered = logs.OrderBy(log => log.Timestamp).ToList();
        var delta = ordered[^1].OkProduction - ordered[0].OkProduction;
        return delta > 0 ? delta : 0;
    }
}
