using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>根因证据类型：每个候选原因都必须绑定可核对的证据条目。</summary>
public enum DiagnosisEvidenceKind
{
    /// <summary>首发报警：最早发生的报警。</summary>
    FirstOut = 0,

    /// <summary>时间顺序：后续报警相对首发报警的时间差。</summary>
    TimeOrder = 1,

    /// <summary>历史共现：两条报警在历史事件中同时出现的次数。</summary>
    CoOccurrence = 2,

    /// <summary>条件概率：首发报警出现后另一报警随之出现的条件概率与提升度。</summary>
    ConditionalProbability = 3,

    /// <summary>相似序列：历史上出现过的相似报警顺序。</summary>
    Sequence = 4,

    /// <summary>维修反馈：维修人员确认过的真实故障原因。</summary>
    Feedback = 5,

    /// <summary>设备关联：同时间窗内其他设备更早出现的报警。</summary>
    Topology = 6,
}

/// <summary>一条可核对的根因证据。</summary>
public sealed record DiagnosisEvidence(
    DiagnosisEvidenceKind Kind,
    string Description,
    string Source,
    double? Value = null,
    DateTime? Time = null);

/// <summary>构造各类证据的工厂：文案统一来自 <see cref="AssistantDiagnosisVocabulary"/>。</summary>
public static class DiagnosisEvidenceFactory
{
    public static DiagnosisEvidence FirstOut(AlarmIncident incident, double earliestOffsetSeconds)
    {
        var tail = incident.AlarmCount > 1
            ? string.Format(AssistantDiagnosisVocabulary.EvidenceFirstOutTailSubsequent, earliestOffsetSeconds)
            : AssistantDiagnosisVocabulary.EvidenceFirstOutTailSingle;
        var text = string.Format(
            AssistantDiagnosisVocabulary.EvidenceFirstOut,
            incident.FirstOutAlarmName,
            incident.FirstOutTime,
            tail);
        return new DiagnosisEvidence(
            DiagnosisEvidenceKind.FirstOut,
            text,
            AssistantDiagnosisVocabulary.EvidenceSourceAlarm,
            incident.AlarmCount,
            incident.FirstOutTime);
    }

    public static DiagnosisEvidence TimeOrder(AlarmOccurrence alarm)
        => new(
            DiagnosisEvidenceKind.TimeOrder,
            string.Format(
                AssistantDiagnosisVocabulary.EvidenceTimeOrder,
                alarm.AlarmName,
                alarm.OffsetSeconds,
                alarm.Time),
            AssistantDiagnosisVocabulary.EvidenceSourceAlarm,
            alarm.OffsetSeconds,
            alarm.Time);

    public static DiagnosisEvidence CoOccurrence(string alarmA, string alarmB, int togetherCount, int totalA)
        => new(
            DiagnosisEvidenceKind.CoOccurrence,
            string.Format(AssistantDiagnosisVocabulary.EvidenceCoOccurrence, alarmA, alarmB, togetherCount, totalA),
            AssistantDiagnosisVocabulary.EvidenceSourceHistory,
            togetherCount);

    public static DiagnosisEvidence Conditional(
        string firstOutName,
        string followUpName,
        int totalFirstOut,
        int togetherCount,
        double probability,
        double lift)
        => new(
            DiagnosisEvidenceKind.ConditionalProbability,
            string.Format(
                AssistantDiagnosisVocabulary.EvidenceConditional,
                totalFirstOut,
                firstOutName,
                togetherCount,
                followUpName,
                probability,
                lift),
            AssistantDiagnosisVocabulary.EvidenceSourceHistory,
            probability);

    public static DiagnosisEvidence Sequence(int similarCount, double bestSimilarity, DateTime latestStart)
        => new(
            DiagnosisEvidenceKind.Sequence,
            string.Format(
                AssistantDiagnosisVocabulary.EvidenceSequence,
                similarCount,
                bestSimilarity,
                latestStart),
            AssistantDiagnosisVocabulary.EvidenceSourceHistory,
            similarCount,
            latestStart);

    public static DiagnosisEvidence Feedback(DiagnosisFeedbackRecord record)
    {
        var notes = string.IsNullOrWhiteSpace(record.Notes)
            ? ""
            : string.Format(AssistantDiagnosisVocabulary.EvidenceFeedbackNotes, record.Notes.Trim());
        var reporter = string.IsNullOrWhiteSpace(record.ReportedBy) ? "-" : record.ReportedBy.Trim();
        return new DiagnosisEvidence(
            DiagnosisEvidenceKind.Feedback,
            string.Format(
                AssistantDiagnosisVocabulary.EvidenceFeedback,
                reporter,
                record.ReportedAt,
                record.ConfirmedCause,
                notes),
            AssistantDiagnosisVocabulary.EvidenceSourceFeedback,
            1,
            record.ReportedAt);
    }

    public static DiagnosisEvidence RelatedFeedback(DiagnosisFeedbackRecord record)
        => new(
            DiagnosisEvidenceKind.Feedback,
            string.Format(
                AssistantDiagnosisVocabulary.EvidenceFeedbackRelated,
                record.FirstOutAlarmName,
                record.ReportedAt,
                string.IsNullOrWhiteSpace(record.ReportedBy) ? "-" : record.ReportedBy.Trim(),
                record.ConfirmedCause),
            AssistantDiagnosisVocabulary.EvidenceSourceFeedback,
            1,
            record.ReportedAt);

    public static DiagnosisEvidence Topology(string otherDeviceName, string alarmName, double earlierSeconds)
        => new(
            DiagnosisEvidenceKind.Topology,
            string.Format(
                AssistantDiagnosisVocabulary.EvidenceTopology,
                otherDeviceName,
                alarmName,
                earlierSeconds),
            AssistantDiagnosisVocabulary.EvidenceSourceAlarm,
            earlierSeconds);
}
