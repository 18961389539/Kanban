using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;

namespace MainAPP.Services;

/// <summary>设备维修知识助手请求。</summary>
public sealed record MaintenanceAssistRequest(
    string? Query = null,
    string? DeviceName = null,
    string? SelectedDeviceName = null,
    string? DeviceModel = null,
    string? Version = null,
    string? AlarmCode = null,
    string? CustomerId = null,
    int MaxManualHits = 5,
    int MaxCases = 3);

/// <summary>被排除的不适用手册记录（含排除原因）。</summary>
public sealed record ExcludedManualInfo(KnowledgeDocumentInfo Document, string Reason);

/// <summary>一条带有依据与适用条件的维修建议。</summary>
public sealed record MaintenanceRecommendation(
    string Summary,
    string Basis,
    string ApplicabilityCondition);

/// <summary>设备维修知识助手完整结果。</summary>
public sealed record MaintenanceAssistResult(
    string DeviceName,
    string DeviceModel,
    string TargetVersion,
    string MatchedAlarmCode,
    IReadOnlyList<KnowledgeDocumentInfo> ApplicableManuals,
    IReadOnlyList<ExcludedManualInfo> ExcludedManuals,
    IReadOnlyList<KnowledgeSearchHit> ManualHits,
    IReadOnlyList<FaultCaseRecord> HistoricalCases,
    IReadOnlyList<MaintenanceRecommendation> Recommendations)
{
    public string FormatReport()
    {
        var builder = new StringBuilder();
        builder.AppendLine($"设备维修知识助手（设备：{(string.IsNullOrWhiteSpace(DeviceName) ? "未指定" : DeviceName)}｜识别型号：{(string.IsNullOrWhiteSpace(DeviceModel) ? "未识别" : DeviceModel)}｜目标版本：{(string.IsNullOrWhiteSpace(TargetVersion) ? "自动最新" : TargetVersion)}｜匹配报警代码：{(string.IsNullOrWhiteSpace(MatchedAlarmCode) ? "无" : MatchedAlarmCode)}）");

        builder.AppendLine();
        builder.AppendLine($"适用手册：{ApplicableManuals.Count} 份");
        if (ExcludedManuals.Count > 0)
        {
            builder.AppendLine($"已排除不适用手册：{ExcludedManuals.Count} 份");
            foreach (var item in ExcludedManuals.Take(5))
            {
                var ver = string.IsNullOrWhiteSpace(item.Document.Version) ? "未标注版本" : item.Document.Version;
                var model = string.IsNullOrWhiteSpace(item.Document.DeviceModel) ? "通用" : item.Document.DeviceModel;
                builder.AppendLine($"- 已排除《{item.Document.Title}》（型号 {model}，版本 {ver}）：{item.Reason}");
            }
        }

        builder.AppendLine();
        builder.AppendLine("手册定位与原文依据：");
        if (ManualHits.Count == 0)
        {
            builder.AppendLine("- 未在适用手册中检索到匹配内容。");
        }
        else
        {
            foreach (var hit in ManualHits)
            {
                var location = FormatLocation(hit);
                var ver = string.IsNullOrWhiteSpace(hit.Document.Version) ? "未标注版本" : hit.Document.Version;
                var model = string.IsNullOrWhiteSpace(hit.Document.DeviceModel) ? "通用型号" : hit.Document.DeviceModel;
                builder.AppendLine($"- 《{hit.Document.Title}》（{model} / {ver}，{location}）：{hit.Snippet}");
            }
        }

        builder.AppendLine();
        builder.AppendLine("历史维修案例：");
        if (HistoricalCases.Count == 0)
        {
            builder.AppendLine("- 未检索到已确认的历史相似维修案例。");
        }
        else
        {
            foreach (var item in HistoricalCases)
            {
                var cause = string.IsNullOrWhiteSpace(item.ActualCause) ? "待补充" : item.ActualCause.Trim();
                var solution = item.Solution;
                builder.AppendLine($"- 案例 {item.CaseId}（{item.OccurredAt:yyyy-MM-dd}，{item.DeviceName}，首发报警 {item.FirstOutAlarmName}）：已确认根因「{cause}」；处理方案：{(string.IsNullOrWhiteSpace(solution) ? "无" : solution.Trim())}");
            }
        }

        builder.AppendLine();
        builder.AppendLine("维修建议（含依据与适用条件）：");
        if (Recommendations.Count == 0)
        {
            builder.AppendLine("- 当前缺少足够的适用手册或历史案例依据，建议先核对设备型号与报警代码。");
        }
        else
        {
            for (var i = 0; i < Recommendations.Count; i++)
            {
                var rec = Recommendations[i];
                builder.AppendLine($"{i + 1}. {rec.Summary}");
                builder.AppendLine($"   依据：{rec.Basis}");
                builder.AppendLine($"   适用条件：{rec.ApplicabilityCondition}");
            }
        }

        return builder.ToString().TrimEnd();
    }

    private static string FormatLocation(KnowledgeSearchHit hit)
    {
        var parts = new List<string>();
        if (hit.PageNumber is > 0)
            parts.Add($"第 {hit.PageNumber} 页");
        if (!string.IsNullOrWhiteSpace(hit.Section))
            parts.Add($"章节 {hit.Section}");
        return parts.Count > 0 ? string.Join("，", parts) : "全文位置";
    }
}

/// <summary>
/// 设备维修知识助手（P2-21）：
/// 自动识别设备型号与对应手册、匹配报警代码、定位手册页码与章节、
/// 检索历史维修案例、排除不适用手册版本，并展示每条维修建议的依据与适用条件。
/// </summary>
public sealed class DeviceMaintenanceAssistantService
{
    private static readonly Regex AlarmCodeRegex = new(
        @"\b([A-Z]{1,4}-\d{2,5}|[A-Z]{1,3}-[A-Z0-9]{2,8}|E\d{3,5})\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex VersionRegex = new(
        @"(\d+(?:\.\d+)*)",
        RegexOptions.Compiled);

    private readonly KnowledgeBaseService _knowledge;
    private readonly DeviceRepository? _devices;
    private readonly FaultCaseStore? _faultCases;
    private readonly IAlarmHistoryService? _alarms;

    public DeviceMaintenanceAssistantService(
        KnowledgeBaseService knowledge,
        DeviceRepository? devices = null,
        FaultCaseStore? faultCases = null,
        IAlarmHistoryService? alarms = null)
    {
        _knowledge = knowledge ?? throw new ArgumentNullException(nameof(knowledge));
        _devices = devices;
        _faultCases = faultCases;
        _alarms = alarms;
    }

    public MaintenanceAssistResult Assist(MaintenanceAssistRequest request, DateTime? now = null)
    {
        var currentTime = now ?? DateTime.Now;
        var customerId = string.IsNullOrWhiteSpace(request.CustomerId)
            ? _knowledge.CustomerId
            : KnowledgeBaseService.NormalizeCustomer(request.CustomerId);

        var (device, deviceName, deviceModel) = ResolveDevice(request, customerId);
        var targetVersion = (request.Version ?? "").Trim();
        var alarmCode = ResolveAlarmCode(request, device, currentTime);

        var allDocs = _knowledge.List(customerId);
        var (applicable, excluded) = FilterManuals(allDocs, deviceName, deviceModel, targetVersion);
        var applicableIds = applicable.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);

        var hits = SearchApplicableManuals(
            customerId,
            request.Query,
            alarmCode,
            deviceName,
            deviceModel,
            targetVersion,
            applicableIds,
            Math.Clamp(request.MaxManualHits, 1, 10));

        var cases = SearchHistoricalCases(
            customerId,
            deviceName,
            alarmCode,
            request.Query,
            Math.Clamp(request.MaxCases, 1, 10));

        var recommendations = BuildRecommendations(hits, cases, deviceModel, targetVersion);

        return new MaintenanceAssistResult(
            deviceName,
            deviceModel,
            targetVersion,
            alarmCode,
            applicable,
            excluded,
            hits,
            cases,
            recommendations);
    }

    private (Device? Device, string DeviceName, string DeviceModel) ResolveDevice(
        MaintenanceAssistRequest request,
        string customerId)
    {
        var rawName = !string.IsNullOrWhiteSpace(request.DeviceName)
            ? request.DeviceName.Trim()
            : (request.SelectedDeviceName ?? "").Trim();
        var explicitModel = (request.DeviceModel ?? "").Trim();

        Device? matched = null;
        if (_devices != null && rawName.Length > 0)
        {
            var snapshot = _devices.GetDevicesSnapshot();
            matched = snapshot.FirstOrDefault(d =>
                string.Equals(d.Name?.Trim(), rawName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(d.Id, rawName, StringComparison.OrdinalIgnoreCase));
        }

        var deviceName = matched?.Name?.Trim() ?? rawName;
        var model = explicitModel;
        if (model.Length == 0 && matched != null && !string.IsNullOrWhiteSpace(matched.MachineType))
            model = matched.MachineType.Trim();

        if (model.Length == 0 && deviceName.Length > 0)
        {
            var docWithModel = _knowledge.List(customerId, device: deviceName)
                .FirstOrDefault(d => !string.IsNullOrWhiteSpace(d.DeviceModel));
            if (docWithModel != null)
                model = docWithModel.DeviceModel.Trim();
        }

        return (matched, deviceName, model);
    }

    private string ResolveAlarmCode(MaintenanceAssistRequest request, Device? device, DateTime now)
    {
        if (!string.IsNullOrWhiteSpace(request.AlarmCode))
            return request.AlarmCode.Trim().ToUpperInvariant();

        if (!string.IsNullOrWhiteSpace(request.Query))
        {
            var m = AlarmCodeRegex.Match(request.Query);
            if (m.Success)
                return m.Value.Trim().ToUpperInvariant();
        }

        if (_alarms != null && device != null)
        {
            var recent = _alarms.QueryAlarmEvents(now.AddHours(-24), now, device.Id)
                .Where(e => e.EventType == AlarmEventType.Triggered)
                .OrderByDescending(e => e.EventTime)
                .FirstOrDefault();
            if (recent != null && !string.IsNullOrWhiteSpace(recent.AlarmId))
                return recent.AlarmId.Trim().ToUpperInvariant();
        }

        return "";
    }

    private static (List<KnowledgeDocumentInfo> Applicable, List<ExcludedManualInfo> Excluded) FilterManuals(
        IReadOnlyList<KnowledgeDocumentInfo> allDocs,
        string deviceName,
        string deviceModel,
        string targetVersion)
    {
        var candidates = new List<KnowledgeDocumentInfo>();
        var excluded = new List<ExcludedManualInfo>();

        foreach (var doc in allDocs)
        {
            // 1. 设备型号过滤：若已知设备型号且手册标注了不同型号，则排除
            if (!string.IsNullOrWhiteSpace(deviceModel)
                && !string.IsNullOrWhiteSpace(doc.DeviceModel)
                && !string.Equals(doc.DeviceModel.Trim(), deviceModel, StringComparison.OrdinalIgnoreCase))
            {
                excluded.Add(new ExcludedManualInfo(doc, $"设备型号不匹配（适用 {doc.DeviceModel}，当前 {deviceModel}）"));
                continue;
            }

            // 2. 设备名称过滤：若未匹配型号但手册绑定了其他明确设备名，则排除
            if (!string.IsNullOrWhiteSpace(deviceName)
                && string.IsNullOrWhiteSpace(deviceModel)
                && !string.IsNullOrWhiteSpace(doc.DeviceName)
                && !string.Equals(doc.DeviceName.Trim(), deviceName, StringComparison.OrdinalIgnoreCase))
            {
                excluded.Add(new ExcludedManualInfo(doc, $"所属设备不匹配（适用 {doc.DeviceName}，当前 {deviceName}）"));
                continue;
            }

            // 3. 目标版本精确过滤：若指定了目标版本，排除不匹配的版本
            if (!string.IsNullOrWhiteSpace(targetVersion)
                && !string.IsNullOrWhiteSpace(doc.Version)
                && !string.Equals(doc.Version.Trim(), targetVersion, StringComparison.OrdinalIgnoreCase))
            {
                excluded.Add(new ExcludedManualInfo(doc, $"手册版本不适用（文档版本 {doc.Version}，目标版本 {targetVersion}）"));
                continue;
            }

            candidates.Add(doc);
        }

        // 4. 未指定目标版本时，同标题/同类型多版本手册自动保留最新版本，排除旧版本
        if (string.IsNullOrWhiteSpace(targetVersion))
        {
            var applicable = new List<KnowledgeDocumentInfo>();
            var groups = candidates.GroupBy(
                d => $"{d.DocType}|{d.Title.Trim()}",
                StringComparer.OrdinalIgnoreCase);
            foreach (var group in groups)
            {
                var ordered = group
                    .OrderByDescending(d => ParseVersionTuple(d.Version))
                    .ThenByDescending(d => d.ImportedAt)
                    .ToList();
                applicable.Add(ordered[0]);
                for (var i = 1; i < ordered.Count; i++)
                {
                    var older = ordered[i];
                    if (!string.IsNullOrWhiteSpace(older.Version) && !string.IsNullOrWhiteSpace(ordered[0].Version))
                    {
                        excluded.Add(new ExcludedManualInfo(
                            older,
                            $"旧版本已被 {ordered[0].Version} 替代"));
                    }
                    else
                    {
                        applicable.Add(older);
                    }
                }
            }
            return (applicable, excluded);
        }

        return (candidates, excluded);
    }

    private List<KnowledgeSearchHit> SearchApplicableManuals(
        string customerId,
        string? query,
        string alarmCode,
        string deviceName,
        string deviceModel,
        string targetVersion,
        HashSet<string> applicableIds,
        int limit)
    {
        if (applicableIds.Count == 0)
            return [];

        var searchQuery = BuildSearchQuery(query, alarmCode);
        if (string.IsNullOrWhiteSpace(searchQuery))
            return [];

        var filtered = new List<KnowledgeSearchHit>();
        var seenChunks = new HashSet<long>();

        void CollectHits(string q)
        {
            if (string.IsNullOrWhiteSpace(q))
                return;
            var res = _knowledge.Search(new KnowledgeSearchRequest(
                Query: q,
                CustomerId: customerId,
                Device: "",
                Model: deviceModel,
                Version: targetVersion,
                DocType: null,
                Limit: 20));
            foreach (var hit in res.Hits)
            {
                if (applicableIds.Contains(hit.Document.Id) && seenChunks.Add(hit.ChunkId))
                    filtered.Add(hit);
            }
        }

        CollectHits(searchQuery);
        if (!string.IsNullOrWhiteSpace(alarmCode)
            && !string.Equals(searchQuery, alarmCode, StringComparison.OrdinalIgnoreCase))
        {
            CollectHits(alarmCode);
        }

        // 若带报警代码搜索时命中了包含该报警代码的片段，优先排在前面
        if (!string.IsNullOrWhiteSpace(alarmCode))
        {
            filtered = filtered
                .OrderByDescending(h => h.Content.Contains(alarmCode, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenByDescending(h => h.Score)
                .ToList();
        }

        return filtered.Take(limit).ToList();
    }

    private IReadOnlyList<FaultCaseRecord> SearchHistoricalCases(
        string customerId,
        string deviceName,
        string alarmCode,
        string? query,
        int limit)
    {
        if (_faultCases == null)
            return [];

        var confirmed = _faultCases.QueryCases(customerId, device: null, status: FaultCaseStatus.Confirmed, limit: 100);
        if (confirmed.Count == 0)
            return [];

        var terms = CjkTokenizer.Terms(string.IsNullOrWhiteSpace(query) ? alarmCode : query);
        var scored = new List<(FaultCaseRecord Record, int Score)>();
        foreach (var item in confirmed)
        {
            var score = 0;
            if (!string.IsNullOrWhiteSpace(deviceName)
                && string.Equals(item.DeviceName?.Trim(), deviceName, StringComparison.OrdinalIgnoreCase))
                score += 3;
            if (!string.IsNullOrWhiteSpace(alarmCode)
                && (string.Equals(item.FirstOutAlarmId?.Trim(), alarmCode, StringComparison.OrdinalIgnoreCase)
                    || item.IncidentSignature.Contains(alarmCode, StringComparison.OrdinalIgnoreCase)
                    || item.ActualCause.Contains(alarmCode, StringComparison.OrdinalIgnoreCase)))
                score += 5;

            var haystack = $"{item.FirstOutAlarmName} {item.ActualCause} {item.Solution}";
            foreach (var term in terms)
            {
                if (haystack.Contains(term, StringComparison.OrdinalIgnoreCase))
                    score += 2;
            }

            if (score > 0)
                scored.Add((item, score));
        }

        return scored
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Record.OccurredAt)
            .Take(limit)
            .Select(x => x.Record)
            .ToList();
    }

    private static List<MaintenanceRecommendation> BuildRecommendations(
        IReadOnlyList<KnowledgeSearchHit> hits,
        IReadOnlyList<FaultCaseRecord> cases,
        string deviceModel,
        string targetVersion)
    {
        var list = new List<MaintenanceRecommendation>();
        foreach (var hit in hits.Take(3))
        {
            var locationParts = new List<string>();
            if (hit.PageNumber is > 0)
                locationParts.Add($"第 {hit.PageNumber} 页");
            if (!string.IsNullOrWhiteSpace(hit.Section))
                locationParts.Add($"章节 {hit.Section}");
            var location = locationParts.Count > 0 ? string.Join("、", locationParts) : "正文";
            var docModel = string.IsNullOrWhiteSpace(hit.Document.DeviceModel) ? (string.IsNullOrWhiteSpace(deviceModel) ? "通用型号" : deviceModel) : hit.Document.DeviceModel;
            var docVer = string.IsNullOrWhiteSpace(hit.Document.Version) ? (string.IsNullOrWhiteSpace(targetVersion) ? "当前版本" : targetVersion) : hit.Document.Version;

            list.Add(new MaintenanceRecommendation(
                Summary: hit.Snippet,
                Basis: $"手册《{hit.Document.Title}》（{location}）",
                ApplicabilityCondition: $"设备型号 {docModel}，手册版本 {docVer}"));
        }

        foreach (var item in cases.Take(2))
        {
            var action = item.Solution;
            var summary = string.IsNullOrWhiteSpace(action)
                ? $"排查历史已确认根因：{item.ActualCause}"
                : $"{item.ActualCause} → {action}";
            list.Add(new MaintenanceRecommendation(
                Summary: summary.Trim(),
                Basis: $"历史已确认维修案例 {item.CaseId}（{item.OccurredAt:yyyy-MM-dd}，报警 {item.FirstOutAlarmName}）",
                ApplicabilityCondition: $"同设备「{item.DeviceName}」或同类型报警现象，需现场复核后执行"));
        }

        return list;
    }

    private static string BuildSearchQuery(string? query, string alarmCode)
    {
        var q = (query ?? "").Trim();
        if (q.Length == 0)
            return alarmCode;
        if (alarmCode.Length > 0 && !q.Contains(alarmCode, StringComparison.OrdinalIgnoreCase))
            return $"{alarmCode} {q}";
        return q;
    }

    private static (int Major, int Minor, int Patch) ParseVersionTuple(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return (0, 0, 0);
        var m = VersionRegex.Match(version.Trim());
        if (!m.Success)
            return (0, 0, 0);
        var parts = m.Groups[1].Value.Split('.');
        var major = parts.Length > 0 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var v0) ? v0 : 0;
        var minor = parts.Length > 1 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var v1) ? v1 : 0;
        var patch = parts.Length > 2 && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var v2) ? v2 : 0;
        return (major, minor, patch);
    }
}
