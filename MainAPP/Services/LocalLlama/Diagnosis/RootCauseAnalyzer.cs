using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>
/// 报警根因分析入口：把连续报警归组为事件，识别首发报警，输出事件时间轴，
/// 并用历史共现、条件概率、相似序列、设备关联和维修反馈为每个候选原因绑定证据。
/// 已确认原因只来自维修反馈；统计推断得到的原因一律标记为推测原因；证据不足时返回无法确定。
/// </summary>
public sealed class RootCauseAnalyzer
{
    private readonly IHistoryService _history;
    private readonly DeviceRepository? _devices;
    private readonly DiagnosisFeedbackStore? _feedback;
    private readonly AppSettings? _settings;
    private readonly DiagnosisOptions _options;
    private readonly AlarmIncidentBuilder _builder;
    private readonly AlarmCorrelationEngine _correlations;
    private readonly AlarmSequenceMatcher _matcher;

    public RootCauseAnalyzer(
        IHistoryService history,
        DeviceRepository? devices = null,
        DiagnosisFeedbackStore? feedback = null,
        AppSettings? settings = null,
        DiagnosisOptions? options = null)
    {
        _history = history;
        _devices = devices;
        _feedback = feedback;
        _settings = settings;
        _options = options ?? new DiagnosisOptions();
        _builder = new AlarmIncidentBuilder(history, history, _options);
        _correlations = new AlarmCorrelationEngine(_options);
        _matcher = new AlarmSequenceMatcher();
    }

    public DiagnosisOptions Options => _options;

    /// <summary>构建指定设备在时间范围内的报警事件列表。</summary>
    public IReadOnlyList<AlarmIncident> BuildIncidents(string deviceId, string deviceName, DateTime from, DateTime to)
        => _builder.Build(deviceId, deviceName, from, to);

    /// <summary>供 AI 工具调用：按时间范围文本和设备名分析最近一次报警事件。</summary>
    public DiagnosisReport Analyze(DateTime now, string? deviceName, string? periodText, string? selectedDeviceName = null)
    {
        var (from, to) = ResolveRange(now, periodText);
        var target = (deviceName ?? "").Trim();
        if (target.Length == 0 || AssistantEvidenceVocabulary.CurrentDeviceWords.Contains(target))
            target = (selectedDeviceName ?? "").Trim();
        if (AssistantEvidenceVocabulary.PlantWords.Contains(target))
            target = "";

        List<Device> devices;
        if (target.Length == 0)
        {
            devices = _devices?.GetDevicesSnapshot().ToList() ?? [];
        }
        else
        {
            var all = _devices?.GetDevicesSnapshot().ToList() ?? [];
            var matched = all
                .Where(device => string.Equals(device.Name?.Trim(), target, StringComparison.OrdinalIgnoreCase)
                                 || string.Equals(device.Id, target, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (matched.Count == 0)
            {
                if (_devices != null)
                {
                    var problem = string.Format(AssistantDiagnosisVocabulary.DeviceNotFound, target);
                    return DiagnosisReport.NoIncident(from, to, now, target) with
                    {
                        ConclusionText = problem,
                        Summary = problem,
                    };
                }

                matched = [new Device { Id = target, Name = target }];
            }

            devices = matched;
        }

        return AnalyzeDevices(devices, from, to, now);
    }

    /// <summary>按最近时间窗分析指定设备（或全部设备）的最新报警事件。</summary>
    public DiagnosisReport AnalyzeLatest(DateTime now, string? deviceId = null, string? deviceName = null, TimeSpan? lookback = null)
    {
        var window = lookback ?? TimeSpan.FromHours(24);
        return AnalyzeDevices(ResolveDevices(deviceId, deviceName), now - window, now, now);
    }

    /// <summary>分析时间范围内指定设备（或全部设备）的最新报警事件。</summary>
    public DiagnosisReport AnalyzeRange(DateTime from, DateTime to, DateTime now, string? deviceId = null, string? deviceName = null)
        => AnalyzeDevices(ResolveDevices(deviceId, deviceName), from, to, now);

    /// <summary>分析一个已构建的报警事件。</summary>
    public DiagnosisReport AnalyzeIncident(AlarmIncident incident, DateTime now, DateTime from, DateTime to)
    {
        var firstOut = FirstOutAlarmAnalyzer.Analyze(incident);
        if (firstOut == null)
            return DiagnosisReport.NoIncident(from, to, now, incident.DeviceName);

        var history = LoadHistoryIncidents(incident);
        var correlations = _correlations.Analyze(history);
        var similar = _matcher.FindSimilar(incident, history, _options.MinSequenceSimilarity);
        var feedback = _feedback?.FindForIncident(incident) ?? [];
        var topology = BuildTopologyEvidence(incident);
        var candidates = BuildCandidates(incident, firstOut, correlations, similar, feedback, topology);

        DiagnosisReport report;
        if (candidates.Count == 0)
        {
            var insufficient = string.Format(
                AssistantDiagnosisVocabulary.ConclusionInsufficientDetail,
                incident.AlarmCount,
                similar.Count,
                feedback.Count);
            report = new DiagnosisReport
            {
                IncidentId = incident.Id,
                DeviceId = incident.DeviceId,
                DeviceName = incident.DeviceName,
                GeneratedAt = now,
                From = from,
                To = to,
                Incident = incident,
                Candidates = [],
                Conclusion = DiagnosisConclusion.Insufficient,
                ConclusionText = insufficient,
            };
        }
        else
        {
            var primary = candidates[0];
            var conclusion = primary.Status == CauseStatus.Confirmed
                ? string.Format(AssistantDiagnosisVocabulary.ConclusionConfirmed, primary.Name)
                : string.Format(AssistantDiagnosisVocabulary.ConclusionSuspected, primary.Name);
            report = new DiagnosisReport
            {
                IncidentId = incident.Id,
                DeviceId = incident.DeviceId,
                DeviceName = incident.DeviceName,
                GeneratedAt = now,
                From = from,
                To = to,
                Incident = incident,
                Candidates = candidates,
                Conclusion = DiagnosisConclusion.Determined,
                ConclusionText = conclusion,
            };
        }

        return report with { Summary = report.ConclusionText };
    }

    /// <summary>提交维修反馈时解析目标事件（事件编号、报警序列签名与首发报警）。</summary>
    public DiagnosisFeedbackTarget ResolveFeedbackTarget(string deviceId, string? incidentId, DateTime now)
    {
        var name = _devices?.GetDevicesSnapshot()
            .FirstOrDefault(device => string.Equals(device.Id, deviceId, StringComparison.OrdinalIgnoreCase))?.Name
            ?? deviceId;

        if (!string.IsNullOrWhiteSpace(incidentId))
        {
            var wanted = incidentId.Trim();
            var incidents = _builder.Build(deviceId, name, now.AddDays(-7), now);
            var match = incidents.FirstOrDefault(item => string.Equals(item.Id, wanted, StringComparison.OrdinalIgnoreCase));
            if (match != null)
                return new DiagnosisFeedbackTarget(match.Id, match.Signature, match.FirstOutAlarmId, match.FirstOutAlarmName, match.StartTime);
            return new DiagnosisFeedbackTarget(wanted, "", "", "", null);
        }

        var latest = _builder.Build(deviceId, name, now.AddDays(-1), now).LastOrDefault();
        return latest == null
            ? new DiagnosisFeedbackTarget("", "", "", "", null)
            : new DiagnosisFeedbackTarget(latest.Id, latest.Signature, latest.FirstOutAlarmId, latest.FirstOutAlarmName, latest.StartTime);
    }

    private DiagnosisReport AnalyzeDevices(IReadOnlyList<Device> devices, DateTime from, DateTime to, DateTime now)
    {
        var incidents = new List<AlarmIncident>();
        foreach (var device in devices)
            incidents.AddRange(_builder.Build(device.Id, device.Name, from, to));

        if (incidents.Count == 0)
            return DiagnosisReport.NoIncident(from, to, now, devices.Count == 1 ? devices[0].Name : "");

        var latest = incidents
            .OrderByDescending(incident => incident.StartTime)
            .ThenByDescending(incident => incident.EndTime)
            .First();
        return AnalyzeIncident(latest, now, from, to);
    }

    private IReadOnlyList<AlarmIncident> LoadHistoryIncidents(AlarmIncident incident)
    {
        var lookback = Math.Max(1, _options.LookbackDays);
        var from = incident.StartTime.AddDays(-lookback);
        var to = incident.StartTime.AddSeconds(-1);
        return _builder.Build(incident.DeviceId, incident.DeviceName, from, to)
            .Where(item => item.StartTime < incident.StartTime)
            .OrderByDescending(item => item.StartTime)
            .Take(Math.Max(0, _options.MaxHistoricalIncidents))
            .ToList();
    }

    private IReadOnlyList<DiagnosisEvidence> BuildTopologyEvidence(AlarmIncident incident)
    {
        var result = new List<DiagnosisEvidence>();
        if (_devices == null)
            return result;
        var windowStart = incident.StartTime.Subtract(_options.GroupingWindow);
        var windowEnd = incident.EndTime.Add(_options.GroupingWindow);
        foreach (var other in _devices.GetDevicesSnapshot())
        {
            if (result.Count >= 2)
                break;
            if (string.Equals(other.Id, incident.DeviceId, StringComparison.OrdinalIgnoreCase))
                continue;
            List<AlarmEventRecord> alarms;
            try
            {
                alarms = _history.QueryAlarmEvents(windowStart, windowEnd, other.Id) ?? [];
            }
            catch (Exception)
            {
                continue;
            }

            var earliest = alarms
                .Where(item => item.EventType == AlarmEventType.Triggered)
                .OrderBy(item => item.EventTime)
                .FirstOrDefault();
            if (earliest == null)
                continue;
            var earlier = (incident.FirstOutTime - earliest.EventTime).TotalSeconds;
            if (earlier <= 0)
                continue;
            var alarmName = string.IsNullOrWhiteSpace(earliest.AlarmName) ? earliest.AlarmId : earliest.AlarmName.Trim();
            result.Add(DiagnosisEvidenceFactory.Topology(
                string.IsNullOrWhiteSpace(other.Name) ? other.Id : other.Name.Trim(),
                alarmName,
                earlier));
        }

        return result;
    }

    private List<CandidateCause> BuildCandidates(
        AlarmIncident incident,
        FirstOutResult firstOut,
        IReadOnlyList<AlarmPairCorrelation> correlations,
        IReadOnlyList<AlarmSequenceMatch> similar,
        IReadOnlyList<DiagnosisFeedbackRecord> feedback,
        IReadOnlyList<DiagnosisEvidence> topology)
    {
        var candidates = new List<CandidateCause>();
        var exactFeedback = feedback.Where(record => DiagnosisFeedbackStore.IsExactMatch(record, incident)).ToList();
        var signatureFeedback = feedback.Where(record => DiagnosisFeedbackStore.IsSignatureMatch(record, incident)).ToList();
        var relatedFeedback = feedback
            .Where(record => !DiagnosisFeedbackStore.IsExactMatch(record, incident)
                             && !DiagnosisFeedbackStore.IsSignatureMatch(record, incident))
            .ToList();

        var sequenceEvidence = similar.Count > 0
            ? DiagnosisEvidenceFactory.Sequence(similar.Count, similar[0].Similarity, similar[0].Historical.StartTime)
            : null;
        var firstEvidence = DiagnosisEvidenceFactory.FirstOut(incident, firstOut.LastOffsetSeconds);
        var subsequent = firstOut.Subsequent;

        // ── 主候选：首发报警指向的根因 ──
        var primaryPattern = ResolvePattern(firstOut.AlarmName, isFirstOut: true);
        var primaryName = exactFeedback.Count > 0
            ? exactFeedback[0].ConfirmedCause
            : primaryPattern?.Cause ?? AssistantDiagnosisVocabulary.FallbackCauseName(firstOut.AlarmName);
        var primaryChecks = primaryPattern?.Checks ?? AssistantDiagnosisVocabulary.DefaultChecks;

        var primaryEvidence = new List<DiagnosisEvidence> { firstEvidence };
        foreach (var alarm in subsequent.Where(item => item.OffsetSeconds > 0).Take(5))
            primaryEvidence.Add(DiagnosisEvidenceFactory.TimeOrder(alarm));

        var seenFollowUps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var significantPairs = 0;
        var conditionalCount = 0;
        var coOccurrenceAdded = false;
        foreach (var alarm in subsequent)
        {
            var key = AlarmCorrelationEngine.KeyOf(alarm.AlarmId, alarm.AlarmName);
            if (!seenFollowUps.Add(key))
                continue;
            var pair = AlarmCorrelationEngine.Find(
                correlations,
                incident.FirstOutAlarmId,
                incident.FirstOutAlarmName,
                alarm.AlarmId,
                alarm.AlarmName);
            if (pair == null || pair.TogetherCount <= 0)
                continue;

            if (conditionalCount < 3)
            {
                primaryEvidence.Add(DiagnosisEvidenceFactory.Conditional(
                    incident.FirstOutAlarmName,
                    pair.AlarmBName,
                    pair.TotalA,
                    pair.TogetherCount,
                    pair.ConditionalProbability,
                    pair.Lift));
                conditionalCount++;
            }

            if (pair.IsSignificant(_options.MinCoOccurrenceSamples, _options.MinConditionalProbability))
            {
                significantPairs++;
                if (!coOccurrenceAdded)
                {
                    primaryEvidence.Add(DiagnosisEvidenceFactory.CoOccurrence(
                        incident.FirstOutAlarmName,
                        pair.AlarmBName,
                        pair.TogetherCount,
                        pair.TotalA));
                    coOccurrenceAdded = true;
                }
            }
        }

        if (sequenceEvidence != null)
            primaryEvidence.Add(sequenceEvidence);
        foreach (var record in exactFeedback.Take(2))
            primaryEvidence.Add(DiagnosisEvidenceFactory.Feedback(record));
        foreach (var record in signatureFeedback.Concat(relatedFeedback).Take(2))
            primaryEvidence.Add(DiagnosisEvidenceFactory.RelatedFeedback(record));
        primaryEvidence.AddRange(topology);

        if (exactFeedback.Count > 0)
        {
            candidates.Add(new CandidateCause
            {
                Id = "cause-1",
                Name = primaryName,
                Status = CauseStatus.Confirmed,
                Confidence = 1.0,
                Score = 1.0,
                Evidence = primaryEvidence,
                RecommendedChecks = primaryChecks,
                Source = "feedback",
            });
        }
        else
        {
            var score = ComputePrimaryScore(
                incident,
                primaryPattern != null,
                significantPairs,
                similar.Count,
                topology.Count,
                signatureFeedback.Count,
                relatedFeedback.Count);
            if (primaryEvidence.Count >= 2 && score >= 0.30)
            {
                var independentDimensions = 0;
                if (significantPairs >= 1) independentDimensions++;
                if (similar.Count >= 1) independentDimensions++;
                if (topology.Count > 0) independentDimensions++;
                if (signatureFeedback.Count > 0 || relatedFeedback.Count > 0) independentDimensions++;

                var status = independentDimensions >= 2 && score >= 0.65
                    ? CauseStatus.HighlyCorrelated
                    : CauseStatus.Suspected;
                candidates.Add(new CandidateCause
                {
                    Id = "cause-1",
                    Name = primaryName,
                    Status = status,
                    Confidence = score,
                    Score = score,
                    Evidence = primaryEvidence,
                    RecommendedChecks = primaryChecks,
                    Source = "statistics",
                });
            }

            // 历史同序列维修经验：仅作候选原因并提高排序权重，不直接自动确认
            foreach (var hist in signatureFeedback.Take(2))
            {
                if (string.IsNullOrWhiteSpace(hist.ConfirmedCause)
                    || candidates.Any(c => string.Equals(c.Name, hist.ConfirmedCause, StringComparison.OrdinalIgnoreCase)))
                    continue;
                var histEvidence = new List<DiagnosisEvidence>
                {
                    firstEvidence,
                    DiagnosisEvidenceFactory.RelatedFeedback(hist),
                };
                if (sequenceEvidence != null)
                    histEvidence.Add(sequenceEvidence);
                var histScore = Math.Clamp(0.45 + (similar.Count > 0 ? 0.10 : 0) + (significantPairs > 0 ? 0.10 : 0), 0, 0.85);
                candidates.Add(new CandidateCause
                {
                    Id = $"cause-{candidates.Count + 1}",
                    Name = hist.ConfirmedCause,
                    Status = CauseStatus.Suspected,
                    Confidence = histScore,
                    Score = histScore,
                    Evidence = histEvidence,
                    RecommendedChecks = primaryChecks,
                    Source = "historical_feedback",
                });
            }
        }

        // ── 次要候选：后续报警中具备历史支持的其他根因 ──
        var existingNames = new HashSet<string>(candidates.Select(item => item.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var alarm in subsequent)
        {
            if (candidates.Count >= 4)
                break;
            var pattern = ResolvePattern(alarm.AlarmName, isFirstOut: false);
            if (pattern == null || existingNames.Contains(pattern.Cause))
                continue;

            var evidence = new List<DiagnosisEvidence>();
            if (alarm.OffsetSeconds > 0)
                evidence.Add(DiagnosisEvidenceFactory.TimeOrder(alarm));

            var pair = AlarmCorrelationEngine.Find(
                correlations,
                incident.FirstOutAlarmId,
                incident.FirstOutAlarmName,
                alarm.AlarmId,
                alarm.AlarmName);
            var hasConditional = false;
            if (pair != null && pair.TogetherCount > 0)
            {
                evidence.Add(DiagnosisEvidenceFactory.Conditional(
                    incident.FirstOutAlarmName,
                    pair.AlarmBName,
                    pair.TotalA,
                    pair.TogetherCount,
                    pair.ConditionalProbability,
                    pair.Lift));
                hasConditional = true;
            }

            if (sequenceEvidence != null)
                evidence.Add(sequenceEvidence);
            if (evidence.Count < 2)
                continue;

            var score = 0.10;
            if (hasConditional)
            {
                score += 0.15;
                if (pair!.IsSignificant(_options.MinCoOccurrenceSamples, _options.MinConditionalProbability))
                    score += 0.10;
            }

            if (sequenceEvidence != null)
                score += 0.10;
            if (score < 0.30)
                continue;

            existingNames.Add(pattern.Cause);
            candidates.Add(new CandidateCause
            {
                Id = $"cause-{candidates.Count + 1}",
                Name = pattern.Cause,
                Status = CauseStatus.Suspected,
                Confidence = Math.Min(0.75, score),
                Score = score,
                Evidence = evidence,
                RecommendedChecks = pattern.Checks,
                Source = "statistics",
            });
        }

        return candidates
            .OrderByDescending(item => item.Status == CauseStatus.Confirmed)
            .ThenByDescending(item => item.Score)
            .ToList();
    }

    private static double ComputePrimaryScore(
        AlarmIncident incident,
        bool matchedPattern,
        int significantPairs,
        int similarCount,
        int topologyCount,
        int signatureFeedbackCount,
        int relatedFeedbackCount)
    {
        var score = 0.25; // 首发报警
        if (incident.AlarmCount > 1)
            score += 0.15; // 后续报警的时间顺序支持
        if (matchedPattern)
            score += 0.10; // 报警语义指向明确的排查方向
        if (similarCount >= 1)
            score += 0.15;
        if (similarCount >= 2)
            score += 0.10;
        if (significantPairs >= 1)
            score += 0.15;
        if (significantPairs >= 2)
            score += 0.05;
        if (topologyCount > 0)
            score += 0.10;
        if (signatureFeedbackCount > 0)
            score += 0.12; // 历史同序列经验仅提升排序权重
        if (relatedFeedbackCount > 0)
            score += 0.08;
        return Math.Clamp(score, 0, 0.95);
    }

    private sealed record CausePattern(string Cause, string[] Checks);

    private static CausePattern? ResolvePattern(string alarmName, bool isFirstOut)
    {
        var name = (alarmName ?? "").Trim();
        if (name.Length == 0)
            return null;
        if (!isFirstOut && AssistantDiagnosisVocabulary.ConsequenceKeywords
                .Any(keyword => name.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
            return null;
        foreach (var pattern in AssistantDiagnosisVocabulary.CausePatterns)
        {
            if (pattern.Keywords.Any(keyword => name.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
                return new CausePattern(pattern.Cause, pattern.Checks);
        }

        return null;
    }

    private List<Device> ResolveDevices(string? deviceId, string? deviceName)
    {
        var all = _devices?.GetDevicesSnapshot().ToList() ?? [];
        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            var id = deviceId.Trim();
            var matched = all.FirstOrDefault(device => string.Equals(device.Id, id, StringComparison.OrdinalIgnoreCase));
            if (matched != null)
                return [matched];
            return [new Device { Id = id, Name = string.IsNullOrWhiteSpace(deviceName) ? id : deviceName.Trim() }];
        }

        if (!string.IsNullOrWhiteSpace(deviceName))
        {
            var name = deviceName.Trim();
            var matched = all
                .Where(device => string.Equals(device.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase)
                                 || string.Equals(device.Id, name, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (matched.Count > 0)
                return matched;
            return _devices == null ? [new Device { Id = name, Name = name }] : [];
        }

        return all;
    }

    private (DateTime From, DateTime To) ResolveRange(DateTime now, string? periodText)
    {
        if (!string.IsNullOrWhiteSpace(periodText))
        {
            try
            {
                var windows = AssistantQuery.ReadWindows(periodText, now);
                if (windows.Count > 0)
                {
                    var shifts = _settings?.GetShiftsSnapshot() ?? [];
                    var resolved = AssistantQuery.ResolveWindows(
                        new AssistantAsk(true, false, false, true, [], false, windows),
                        now,
                        shifts,
                        AssistantQuery.RetentionDays());
                    var open = resolved.Where(window => window.Problem == null).ToList();
                    if (open.Count > 0)
                        return (open.Min(window => window.From), open.Max(window => window.To));
                }
            }
            catch (Exception)
            {
                // 时间文本无法解析时退回默认最近 24 小时。
            }
        }

        return (now.AddHours(-24), now);
    }
}
