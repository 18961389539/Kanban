using System.Globalization;
using System.Text.Json;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using Kanban.Contracts.Metrics;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>
/// P1-05 AI 质量分析服务：10 个专用质量工具 + 1 个不良率升高综合排查工具。
/// 所有统计口径复用 <see cref="SpcCalculator"/>、<see cref="DefectWindowMetrics"/>、
/// <see cref="HistoryQueryHelper"/> 与 <see cref="QualityStats"/>；只读取，不做任何写入。
/// 每个结论都附样本量、置信区间与混杂因素提示，不把统计相关直接解释为故障原因。
/// </summary>
public sealed class QualityAnalysisService
{
    private const int DefaultDays = 7;
    private const int AlarmWindowMinutes = 30;
    private const int MaxAlarmContrastRows = 3;

    private readonly IQualityAnalysisData _data;
    private readonly AppSettings _settings;

    public QualityAnalysisService(IQualityAnalysisData data, AppSettings settings)
    {
        _data = data;
        _settings = settings;
    }

    /// <summary>
    /// 执行质量分析工具。参数非法（如时间条件无法识别）时返回明确说明，而不是抛出异常让上层显示「查询失败」。
    /// </summary>
    public string Execute(string tool, string argumentsJson, DateTime now, string? selectedDeviceName)
    {
        try
        {
            return tool switch
            {
                AssistantQualityVocabulary.ToolQualityOverview => QueryQualityOverview(argumentsJson, now, selectedDeviceName),
                AssistantQualityVocabulary.ToolQueryInspections => QueryInspections(argumentsJson, now, selectedDeviceName),
                AssistantQualityVocabulary.ToolQueryNcr => QueryNcr(argumentsJson, now, selectedDeviceName),
                AssistantQualityVocabulary.ToolDefectPareto => AnalyzeDefectPareto(argumentsJson, now, selectedDeviceName),
                AssistantQualityVocabulary.ToolQualityTrend => AnalyzeQualityTrend(argumentsJson, now, selectedDeviceName),
                AssistantQualityVocabulary.ToolAnalyzeSpc => AnalyzeSpc(argumentsJson, now, selectedDeviceName),
                AssistantQualityVocabulary.ToolAnalyzeCpk => AnalyzeCpk(argumentsJson, now, selectedDeviceName),
                AssistantQualityVocabulary.ToolCompareRecipe => CompareRecipeQuality(argumentsJson, now, selectedDeviceName),
                AssistantQualityVocabulary.ToolCompareShift => CompareShiftQuality(argumentsJson, now, selectedDeviceName),
                AssistantQualityVocabulary.ToolTraceBatch => TraceDefectBatch(argumentsJson, now, selectedDeviceName),
                AssistantQualityVocabulary.ToolDiagnoseRise => DiagnoseDefectRateRise(argumentsJson, now, selectedDeviceName),
                _ => AssistantQualityVocabulary.UnknownTool,
            };
        }
        catch (ArgumentException ex)
        {
            // 时间条件无法识别、窗口超出保留期等：直接回显原因，避免上层退化成「查询失败」。
            return ex.Message;
        }
    }

    /// <summary>
    /// 载入数据并做「不可用范围」判定：数据源自身报告的问题优先，其次是设备名不存在。
    /// 返回 Problem 时调用方必须直接返回该说明，不得输出空结果。
    /// </summary>
    private (QualityRecordSet Record, string? Problem) LoadRecord(
        QualityAnalysisOptions options, DateTime now)
    {
        var record = _data.Load(options, now);
        if (record.Problem != null)
            return (null!, record.Problem);
        if (options.DeviceName is not null
            && !record.Devices.Any(device =>
                string.Equals(device.Name?.Trim(), options.DeviceName, StringComparison.Ordinal)))
            return (null!, Fmt(AssistantQualityVocabulary.UnknownDevice, options.DeviceName));
        return (record, null);
    }

    // ──────────────────────────── 1. 质量概览 ────────────────────────────

    private string QueryQualityOverview(string args, DateTime now, string? selectedDevice)
    {
        var options = ParseOptions(args, now, selectedDevice);
        var (record, problem) = LoadRecord(options, now);
        if (problem != null)
            return problem;
        var overview = record.Overview;
        var lines = new List<string> { Header(options, record) };
        if (overview == null)
            return lines[0] + "\n" + Fmt(AssistantQualityVocabulary.NoData, AssistantQualityVocabulary.NoQualityOverviewData);

        lines.Add(Fmt(AssistantQualityVocabulary.OverviewLine,
            overview.InspectionCount, overview.PassCount, overview.FailCount, overview.PendingCount,
            overview.PassRate, overview.NonconformanceCount, overview.OpenNonconformanceCount,
            overview.NonconformanceQty));

        if (overview.DispositionStats.Count > 0)
            lines.Add(Fmt(AssistantQualityVocabulary.OverviewDisposition,
                string.Join(AssistantQualityVocabulary.ListSeparator, overview.DispositionStats.Take(6)
                    .Select(x => $"{AssistantQualityVocabulary.FormatDisposition(ParseDisposition(x.Name))} {x.Count}{AssistantQualityVocabulary.UnitOrder}"))));
        if (overview.TopDefects.Count > 0)
            lines.Add(Fmt(AssistantQualityVocabulary.OverviewTopDefects,
                string.Join(AssistantQualityVocabulary.ListSeparator, overview.TopDefects.Select(x => $"{x.Name} {x.Count}{AssistantQualityVocabulary.UnitPiece}"))));
        if (overview.Capabilities.Count > 0)
            lines.Add(Fmt(AssistantQualityVocabulary.OverviewCapability, overview.CapabilityTotal,
                string.Join(AssistantQualityVocabulary.ListSeparator, overview.Capabilities.Take(3).Select(x =>
                    $"{x.DeviceName}/{x.ItemName} Cpk={(x.Cpk.HasValue ? x.Cpk.Value.ToString("0.00", CultureInfo.InvariantCulture) : "—")}"))));
        if (overview.Trend.Count > 0)
            lines.Add(Fmt(AssistantQualityVocabulary.OverviewTrend,
                string.Join(AssistantQualityVocabulary.ListSeparator, overview.Trend.Where(x => x.Inspections > 0).Take(10)
                    .Select(x => $"{x.Date:MM-dd}:{x.Passed}/{x.Failed}"))));

        lines.Add(Fmt(AssistantQualityVocabulary.OverviewSampleHint, overview.PassCount + overview.FailCount));
        lines.Add(AssistantQualityVocabulary.CaveatCorrelation);
        return string.Join("\n", lines);
    }

    // ──────────────────────────── 2. 检验记录 ────────────────────────────

    private string QueryInspections(string args, DateTime now, string? selectedDevice)
    {
        var options = ParseOptions(args, now, selectedDevice);
        var (record, problem) = LoadRecord(options, now);
        if (problem != null)
            return problem;
        var items = record.Inspections
            .Where(x => Match(x.ProductCode, options.ProductCode)
                && ExactMatch(x.BatchNo, options.BatchNo)
                && MatchAny(options.Keyword, x.InspectionNo, x.ProductCode, x.BatchNo, x.Sn, x.Inspector, x.Remark)
                && MatchStatus(AssistantQualityVocabulary.FormatInspectionStatus(x.Status), options.Status))
            .OrderByDescending(x => x.CreatedAt)
            .ToList();
        var lines = new List<string>
        {
            Header(options, record),
            Fmt(AssistantQualityVocabulary.InspectionTotal, items.Count, Math.Min(items.Count, options.MaxRows)),
            FormatCoverage(
                record.Coverage?.InspectionsTotalInDb ?? record.Inspections.Count,
                record.Coverage?.InspectionsLoaded ?? record.Inspections.Count,
                items.Count,
                Math.Min(items.Count, options.MaxRows)),
        };
        foreach (var item in items.Take(options.MaxRows))
        {
            var failed = item.Items.Where(i => i.Result == QualityInspectionResult.Fail)
                .Select(i => i.ItemName).ToList();
            var failedText = failed.Count > 0
                ? Fmt(AssistantQualityVocabulary.InspectionFailedItems, string.Join("/", failed))
                : "";
            lines.Add(Fmt(AssistantQualityVocabulary.InspectionLine,
                item.InspectionNo, item.CreatedAt, DeviceName(record, item.DeviceId, item.DeviceName),
                Blank(item.ProductCode), Blank(item.BatchNo), item.SampleSize,
                AssistantQualityVocabulary.FormatInspectionResult(item.Result), failedText));
        }
        if (items.Count < QualityStats.MinInspectionSamples)
            lines.Add(Fmt(AssistantQualityVocabulary.SampleTooSmall, items.Count, QualityStats.MinInspectionSamples));
        return string.Join("\n", lines);
    }

    // ──────────────────────────── 3. 不合格品报告 ────────────────────────────

    private string QueryNcr(string args, DateTime now, string? selectedDevice)
    {
        var options = ParseOptions(args, now, selectedDevice);
        var (record, problem) = LoadRecord(options, now);
        if (problem != null)
            return problem;
        var items = record.Nonconformances
            .Where(x => Match(x.ProductCode, options.ProductCode)
                && ExactMatch(x.BatchNo, options.BatchNo)
                && Match(x.DefectName, options.DefectName)
                && MatchAny(options.Keyword, x.NcrNo, x.DefectName, x.BatchNo, x.Sn, x.ItemName, x.RootCause, x.Action)
                && MatchStatus(x.Status.ToString(), options.Status))
            .OrderByDescending(x => x.CreatedAt)
            .ToList();
        var lines = new List<string>
        {
            Header(options, record),
            Fmt(AssistantQualityVocabulary.NcrTotal, items.Count, Math.Min(items.Count, options.MaxRows)),
            FormatCoverage(
                record.Coverage?.NcrsTotalInDb ?? record.Nonconformances.Count,
                record.Coverage?.NcrsLoaded ?? record.Nonconformances.Count,
                items.Count,
                Math.Min(items.Count, options.MaxRows)),
        };
        foreach (var item in items.Take(options.MaxRows))
        {
            var cause = string.IsNullOrWhiteSpace(item.RootCause)
                ? "" : Fmt(AssistantQualityVocabulary.NcrRootCause, Short(item.RootCause, 40));
            var action = string.IsNullOrWhiteSpace(item.Action)
                ? "" : Fmt(AssistantQualityVocabulary.NcrAction, Short(item.Action, 40));
            lines.Add(Fmt(AssistantQualityVocabulary.NcrLine,
                item.NcrNo, item.CreatedAt, item.DefectName, item.Qty,
                AssistantQualityVocabulary.FormatSeverity(item.Severity),
                AssistantQualityVocabulary.FormatDisposition(item.Disposition),
                Blank(item.ProductCode), Blank(item.BatchNo),
                AssistantQualityVocabulary.FormatInspectionStatus(
                    item.Status == NonconformanceStatus.Closed ? QualityInspectionStatus.Closed : QualityInspectionStatus.Open),
                cause + action));
        }
        return string.Join("\n", lines);
    }

    // ──────────────────────────── 4. 缺陷帕累托 ────────────────────────────

    private string AnalyzeDefectPareto(string args, DateTime now, string? selectedDevice)
    {
        var options = ParseOptions(args, now, selectedDevice);
        var (record, problem) = LoadRecord(options, now);
        if (problem != null)
            return problem;
        var lines = new List<string> { Header(options, record), AssistantQualityVocabulary.ParetoTitle };
        var bounds = FilterDefectBounds(record.DefectBounds, options);
        var increments = DefectWindowMetrics.ComputeIncrements(bounds, options.From, options.To);
        var names = bounds.GroupBy(x => x.DefectId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Timestamp).First().DefectName,
                StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var pair in increments)
        {
            var name = string.IsNullOrWhiteSpace(names.GetValueOrDefault(pair.Key)) ? pair.Key : names[pair.Key];
            counts.TryGetValue(name, out var existing);
            counts[name] = existing + pair.Value;
        }
        var pareto = QualityStats.BuildPareto(counts, options.MaxRows);
        if (pareto.Count == 0)
        {
            lines.Add(Fmt(AssistantQualityVocabulary.NoData, AssistantQualityVocabulary.NoDefectData));
        }
        else
        {
            for (var i = 0; i < pareto.Count; i++)
            {
                var row = pareto[i];
                lines.Add(Fmt(AssistantQualityVocabulary.ParetoRow,
                    i + 1, row.DefectName, row.Count, row.Share, row.CumulativeShare, row.AbcClass));
            }
        }

        var ncrCounts = record.Nonconformances
            .Where(x => Match(x.DefectName, options.DefectName))
            .GroupBy(x => x.DefectName)
            .Select(g => (Name: g.Key, Count: g.Sum(x => x.Qty)))
            .OrderByDescending(x => x.Count).Take(5).ToList();
        if (ncrCounts.Count > 0)
            lines.Add(Fmt(AssistantQualityVocabulary.ParetoNcr,
                string.Join(AssistantQualityVocabulary.ListSeparator, ncrCounts.Select(x => $"{x.Name} {x.Count}{AssistantQualityVocabulary.UnitPiece}"))));
        lines.Add(AssistantQualityVocabulary.ParetoWindowNote);
        lines.Add(AssistantQualityVocabulary.CaveatCorrelation);
        return string.Join("\n", lines);
    }

    // ──────────────────────────── 5. 良率趋势 ────────────────────────────

    private string AnalyzeQualityTrend(string args, DateTime now, string? selectedDevice)
    {
        var options = ParseOptions(args, now, selectedDevice);
        var (record, problem) = LoadRecord(options, now);
        if (problem != null)
            return problem;
        var lines = new List<string> { Header(options, record), AssistantQualityVocabulary.TrendTitle };
        var increments = BuildIncrements(record, options);
        var daily = QualityStats.BuildDailySlices(options.From, options.To, increments);
        if (daily.Count == 0)
        {
            lines.Add(AssistantQualityVocabulary.TrendNoProduction);
        }
        else
        {
            lines.AddRange(daily.Select(FormatTrendDay));
            var overall = QualityRateSlice.Create(AssistantQualityVocabulary.LabelOverall, increments.Sum(x => x.OkDelta), increments.Sum(x => x.NgDelta));
            var mid = options.From.Date.AddDays(Math.Max(1, (int)Math.Ceiling((options.To.Date - options.From.Date).TotalDays / 2.0)));
            var earlyIncs = increments.Where(x => x.Log.Timestamp < mid).ToList();
            var lateIncs = increments.Where(x => x.Log.Timestamp >= mid).ToList();
            var early = QualityRateSlice.Create(AssistantQualityVocabulary.LabelEarly, earlyIncs.Sum(x => x.OkDelta), earlyIncs.Sum(x => x.NgDelta));
            var late = QualityRateSlice.Create(AssistantQualityVocabulary.LabelLate, lateIncs.Sum(x => x.OkDelta), lateIncs.Sum(x => x.NgDelta));
            var comparison = QualityStats.Compare(early, late,
                MixBy(earlyIncs), MixBy(lateIncs));
            lines.Add(Fmt(AssistantQualityVocabulary.TrendCompare,
                early.DefectRate, early.Total, late.DefectRate, late.Total,
                AssistantQualityVocabulary.FormatDelta(comparison.DeltaPercentagePoints),
                comparison.Significant ? AssistantQualityVocabulary.SignificantYes : AssistantQualityVocabulary.SignificantNo,
                overall.SmallSample
                    ? Fmt(AssistantQualityVocabulary.SampleTooSmall, overall.Total, QualityStats.MinRateSamplePieces)
                    : ""));
            if (comparison.MixShiftDistance >= 0.15)
                lines.Add(Fmt(AssistantQualityVocabulary.MixShiftWarning, comparison.MixShiftDistance));
        }
        AppendInspectionAndNcrTrend(lines, record);
        lines.Add(AssistantQualityVocabulary.CaveatCorrelation);
        return string.Join("\n", lines);
    }

    // ──────────────────────────── 6. SPC 异常解释 ────────────────────────────

    private string AnalyzeSpc(string args, DateTime now, string? selectedDevice)
    {
        var options = ParseOptions(args, now, selectedDevice);
        var (record, problem) = LoadRecord(options, now);
        if (problem != null)
            return problem;
        var measurements = CollectMeasurements(record, options);
        var lines = new List<string> { Header(options, record) };
        if (measurements.Count == 0)
        {
            lines.Add(AssistantQualityVocabulary.SpcNoMeasurements);
            return string.Join("\n", lines);
        }

        var groups = measurements
            .GroupBy(m => (m.DeviceId, m.DeviceName, m.ItemName, m.Unit, m.Lower, m.Upper),
                ComparerForTuple())
            .Select(g => (Key: g.Key, Values: g.Select(m => m.Value).ToList()))
            .OrderByDescending(g => g.Values.Count)
            .ToList();

        if (string.IsNullOrWhiteSpace(options.DeviceName) && string.IsNullOrWhiteSpace(options.ItemName))
        {
            var summary = groups.Take(options.MaxRows).Select(g =>
            {
                var chart = SpcCalculator.BuildControlChart(g.Values);
                return Fmt(AssistantQualityVocabulary.SpcAvailableRow,
                    g.Key.DeviceName, g.Key.ItemName, g.Values.Count, chart.Violations.Count);
            });
            lines.Add(Fmt(AssistantQualityVocabulary.SpcAvailable, string.Join(AssistantQualityVocabulary.ListSeparator, summary)));
            lines.Add(AssistantQualityVocabulary.SpcSpecify);
            return string.Join("\n", lines);
        }

        foreach (var group in groups.Take(Math.Min(options.MaxRows, 5)))
        {
            var chart = SpcCalculator.BuildControlChart(group.Values);
            lines.Add(Fmt(AssistantQualityVocabulary.SpcHeader,
                group.Key.DeviceName, group.Key.ItemName, chart.SampleCount,
                chart.CenterLine, group.Key.Unit,
                chart.UpperControlLimit, chart.LowerControlLimit, chart.MovingRangeAverage));
            var specCount = CountOutOfSpec(group.Values, group.Key.Lower, group.Key.Upper);
            if (specCount > 0)
                lines.Add(Fmt(AssistantQualityVocabulary.SpcOutOfSpec, specCount,
                    specCount / (double)group.Values.Count));
            lines.Add(chart.Violations.Count == 0
                ? AssistantQualityVocabulary.SpcNoViolation
                : Fmt(AssistantQualityVocabulary.SpcViolationCount, chart.Violations.Count,
                    FormatSpcViolations(chart.Violations)));
            var hint = chart.MovingRangeAverage <= 1e-9
                ? AssistantQualityVocabulary.SpcDegenerate
                : chart.SampleCount < 20
                    ? Fmt(AssistantQualityVocabulary.SpcSampleHint, "")
                    : "";
            if (hint.Length > 0)
                lines.Add(hint);
        }
        lines.Add(AssistantQualityVocabulary.CaveatCorrelation);
        return string.Join("\n", lines);
    }

    // ──────────────────────────── 7. Cpk 过程能力 ────────────────────────────

    private string AnalyzeCpk(string args, DateTime now, string? selectedDevice)
    {
        var options = ParseOptions(args, now, selectedDevice);
        var (record, problem) = LoadRecord(options, now);
        if (problem != null)
            return problem;
        var measurements = CollectMeasurements(record, options, requireSpec: true);
        var lines = new List<string> { Header(options, record) };
        if (measurements.Count == 0)
        {
            lines.Add(AssistantQualityVocabulary.CpkNoData);
            return string.Join("\n", lines);
        }

        var rows = measurements
            .GroupBy(m => (m.DeviceId, m.DeviceName, m.ItemName, m.Unit, m.Lower, m.Upper),
                ComparerForTuple())
            .Select(g => (Key: g.Key, Result: SpcCalculator.ComputeCapability(
                g.Select(m => m.Value).ToList(), g.Key.Lower, g.Key.Upper)))
            .Where(x => x.Result.SampleCount > 0)
            .OrderBy(x => x.Result.Cpk ?? double.MaxValue)
            .ThenByDescending(x => x.Result.SampleCount)
            .Take(options.MaxRows)
            .ToList();

        foreach (var row in rows)
        {
            var cap = row.Result;
            lines.Add(Fmt(AssistantQualityVocabulary.CpkHeader,
                row.Key.DeviceName, row.Key.ItemName, cap.SampleCount,
                cap.Mean, row.Key.Unit, cap.StdDev,
                LimitText(cap.LowerLimit), LimitText(cap.UpperLimit),
                cap.Cp.HasValue ? cap.Cp.Value.ToString("0.00", CultureInfo.InvariantCulture) : "—",
                cap.Cpk.HasValue ? cap.Cpk.Value.ToString("0.00", CultureInfo.InvariantCulture) : "—",
                cap.OutOfSpecCount, cap.EstimatedPpm));
            if (!cap.Cpk.HasValue)
                lines.Add(AssistantQualityVocabulary.CpkNoLimits);
            else if (cap.Cpk < QualityThresholds.CpkWarning)
                lines.Add(AssistantQualityVocabulary.CpkLevelLow);
            else if (cap.Cpk < QualityThresholds.CpkGood)
                lines.Add(AssistantQualityVocabulary.CpkLevelWarning);
            else
                lines.Add(AssistantQualityVocabulary.CpkLevelGood);
            if (cap.SampleCount < QualityStats.MinCpkSamples)
                lines.Add(Fmt(AssistantQualityVocabulary.SampleTooSmall, cap.SampleCount, QualityStats.MinCpkSamples));
        }
        lines.Add(AssistantQualityVocabulary.CaveatCorrelation);
        return string.Join("\n", lines);
    }

    // ──────────────────────────── 8. 配方质量对比 ────────────────────────────

    private string CompareRecipeQuality(string args, DateTime now, string? selectedDevice)
    {
        var options = ParseOptions(args, now, selectedDevice);
        var (record, problem) = LoadRecord(options, now);
        if (problem != null)
            return problem;
        var increments = BuildIncrements(record, options);
        var lines = new List<string> { Header(options, record) };
        if (increments.Count == 0)
        {
            lines.Add(Fmt(AssistantQualityVocabulary.NoData, AssistantQualityVocabulary.NoQualityCompareData));
            return string.Join("\n", lines);
        }
        var overall = QualityRateSlice.Create(AssistantQualityVocabulary.LabelOverall,
            increments.Sum(x => x.OkDelta), increments.Sum(x => x.NgDelta));
        lines.Add(AssistantQualityVocabulary.RecipeSection);
        var byRecipe = QualityStats.GroupSlices(increments,
            inc => RecipeOf(record, inc),
            recipeSelector: inc => RecipeOf(record, inc));
        AppendComparisonLines(lines, byRecipe, overall, options.MaxRows);
        lines.Add(AssistantQualityVocabulary.CaveatRecipeHistory);

        var byProduct = QualityStats.GroupSlices(increments,
            inc => ProductOf(record, inc) ?? AssistantQualityVocabulary.NoWorkOrder,
            productSelector: inc => ProductOf(record, inc));
        if (byProduct.Count > 0)
        {
            lines.Add(AssistantQualityVocabulary.ProductSection);
            AppendComparisonLines(lines, byProduct, overall, options.MaxRows);
            lines.Add(AssistantQualityVocabulary.RecipeOrigin);
        }
        lines.Add(AssistantQualityVocabulary.CaveatCorrelation);
        return string.Join("\n", lines);
    }

    // ──────────────────────────── 9. 班次质量对比 ────────────────────────────

    private string CompareShiftQuality(string args, DateTime now, string? selectedDevice)
    {
        var options = ParseOptions(args, now, selectedDevice);
        var (record, problem) = LoadRecord(options, now);
        if (problem != null)
            return problem;
        var lines = new List<string> { Header(options, record), AssistantQualityVocabulary.ShiftSection };
        var increments = BuildIncrements(record, options);
        if (increments.Count == 0)
        {
            lines.Add(Fmt(AssistantQualityVocabulary.NoData, AssistantQualityVocabulary.NoShiftQualityData));
            return string.Join("\n", lines);
        }
        var overall = QualityRateSlice.Create(AssistantQualityVocabulary.LabelOverall,
            increments.Sum(x => x.OkDelta), increments.Sum(x => x.NgDelta));
        var byShift = QualityStats.GroupSlices(increments, inc => Blank(inc.ShiftName));
        AppendComparisonLines(lines, byShift, overall, options.MaxRows);

        var defectByShift = DefectIncrementsByShift(FilterDefectBounds(record.DefectBounds, options), options);
        if (defectByShift.Count > 0)
            lines.Add(Fmt(AssistantQualityVocabulary.ShiftDefectSection,
                string.Join(AssistantQualityVocabulary.ListSeparator, defectByShift.OrderByDescending(x => x.Value)
                    .Take(6).Select(x => $"{x.Key} {x.Value}{AssistantQualityVocabulary.UnitPiece}"))));
        lines.Add(AssistantQualityVocabulary.CaveatCorrelation);
        return string.Join("\n", lines);
    }

    // ──────────────────────────── 10. 不良批次追溯 ────────────────────────────

    private string TraceDefectBatch(string args, DateTime now, string? selectedDevice)
    {
        var options = ParseOptions(args, now, selectedDevice);
        var (record, problem) = LoadRecord(options, now);
        if (problem != null)
            return problem;
        if (string.IsNullOrWhiteSpace(options.BatchNo)
            && string.IsNullOrWhiteSpace(options.ProductCode)
            && string.IsNullOrWhiteSpace(options.DefectName)
            && string.IsNullOrWhiteSpace(options.Keyword))
            return AssistantQualityVocabulary.TraceNeedKey;

        var lines = new List<string> { Header(options, record),
            Fmt(AssistantQualityVocabulary.TraceHeader, TraceKey(options)) };
        var timeline = new List<(DateTime Time, string Text)>();
        var missingKeyKinds = new HashSet<string>(StringComparer.Ordinal);

        var matchedInspections = record.Inspections.Where(x =>
            ExactMatch(x.BatchNo, options.BatchNo)
            && ExactMatch(x.DeviceId, options.DeviceId)
            && Match(x.ProductCode, options.ProductCode)
            && (string.IsNullOrWhiteSpace(options.DefectName)
                || x.Items.Any(i => Match(i.ItemName, options.DefectName)))
            && MatchTraceKeyword(options.Keyword, x.InspectionNo, x.BatchNo, x.Sn, x.ProductCode))
            .OrderBy(x => x.CreatedAt)
            .ToList();

        var matchedNcrs = record.Nonconformances.Where(x =>
            ExactMatch(x.BatchNo, options.BatchNo)
            && ExactMatch(x.DeviceId, options.DeviceId)
            && Match(x.ProductCode, options.ProductCode)
            && Match(x.DefectName, options.DefectName)
            && MatchTraceKeyword(options.Keyword, x.NcrNo, x.BatchNo, x.Sn, x.DefectName, x.RootCause))
            .OrderBy(x => x.CreatedAt)
            .ToList();

        var linkedInspectionIds = matchedNcrs
            .Where(n => n.InspectionId.HasValue)
            .Select(n => n.InspectionId!.Value)
            .ToHashSet();
        if (linkedInspectionIds.Count > 0)
        {
            var existingIds = matchedInspections.Select(x => x.Id).ToHashSet();
            foreach (var insp in record.Inspections.Where(x =>
                linkedInspectionIds.Contains(x.Id)
                && !existingIds.Contains(x.Id)
                && ExactMatch(x.BatchNo, options.BatchNo)
                && ExactMatch(x.DeviceId, options.DeviceId)))
            {
                matchedInspections.Add(insp);
            }
            matchedInspections.Sort((a, b) => a.CreatedAt.CompareTo(b.CreatedAt));
        }

        var linkedSns = matchedInspections.Select(x => x.Sn)
            .Concat(matchedNcrs.Select(x => x.Sn))
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var linkedWorkOrderIds = matchedInspections
            .Where(x => x.WorkOrderId.HasValue)
            .Select(x => x.WorkOrderId!.Value)
            .ToHashSet();

        var hasOrderCriteria = !string.IsNullOrWhiteSpace(options.ProductCode)
            || !string.IsNullOrWhiteSpace(options.Keyword);
        var relevantOrders = record.WorkOrders
            .Where(x => ExactMatch(x.DeviceId, options.DeviceId)
                && (linkedWorkOrderIds.Contains(x.Id)
                    || (!string.IsNullOrWhiteSpace(options.ProductCode) && Match(x.ProductCode, options.ProductCode))
                    || ExactMatchValue(x.OrderNo, options.Keyword)))
            .OrderByDescending(x => x.StartedAt ?? x.CreatedAt)
            .ToList();

        foreach (var order in relevantOrders)
            linkedWorkOrderIds.Add(order.Id);

        var matchedSnEvents = new List<SnEventRecord>();
        foreach (var sn in record.SnEvents.OrderBy(x => x.Timestamp))
        {
            if (!ExactMatch(sn.DeviceId, options.DeviceId))
                continue;

            var snText = sn.Sn?.Trim() ?? "";
            var linkedBySn = snText.Length > 0 && linkedSns.Contains(snText);
            var linkedByWo = sn.WorkOrderId.HasValue && linkedWorkOrderIds.Contains(sn.WorkOrderId.Value);

            if (!string.IsNullOrWhiteSpace(options.BatchNo))
            {
                if (!string.IsNullOrWhiteSpace(sn.BatchNo))
                {
                    if (!ExactMatchValue(sn.BatchNo, options.BatchNo))
                        continue;
                }
                else
                {
                    missingKeyKinds.Add("条码记录缺少 BatchNo");
                    if (!linkedBySn && !linkedByWo)
                        continue;
                }
            }
            else if (!string.IsNullOrWhiteSpace(options.Keyword))
            {
                if (!ExactMatchValue(sn.Sn, options.Keyword)
                    && !ExactMatchValue(sn.BatchNo, options.Keyword)
                    && !linkedBySn
                    && !linkedByWo)
                    continue;
            }
            else if (!linkedBySn && !linkedByWo)
            {
                if (string.IsNullOrWhiteSpace(sn.BatchNo) && !sn.WorkOrderId.HasValue)
                    missingKeyKinds.Add("条码记录缺少 BatchNo/WorkOrderId");
                continue;
            }

            matchedSnEvents.Add(sn);
        }

        foreach (var insp in matchedInspections)
        {
            if (string.IsNullOrWhiteSpace(insp.Sn) && !insp.WorkOrderId.HasValue)
                missingKeyKinds.Add("检验单缺少 SN/WorkOrderId");
            var failed = string.Join("/", insp.Items.Where(i => i.Result == QualityInspectionResult.Fail)
                .Select(i => i.ItemName));
            timeline.Add((insp.CreatedAt, Fmt(AssistantQualityVocabulary.TraceInspection,
                insp.InspectionNo, insp.CreatedAt, DeviceName(record, insp.DeviceId, insp.DeviceName),
                Blank(insp.ProductCode), Blank(insp.BatchNo), insp.SampleSize,
                AssistantQualityVocabulary.FormatInspectionResult(insp.Result) + (failed.Length > 0 ? "：" + failed : ""))));
        }

        foreach (var ncr in matchedNcrs)
        {
            if (string.IsNullOrWhiteSpace(ncr.Sn) && !ncr.InspectionId.HasValue)
                missingKeyKinds.Add("NCR 缺少 SN/InspectionId");
            timeline.Add((ncr.CreatedAt, Fmt(AssistantQualityVocabulary.TraceNcr,
                ncr.NcrNo, ncr.CreatedAt, ncr.DefectName, ncr.Qty,
                Blank(ncr.RootCause), Blank(ncr.Action))));
        }

        foreach (var sn in matchedSnEvents)
        {
            timeline.Add((sn.Timestamp, Fmt(AssistantQualityVocabulary.TraceSn,
                sn.Sn, sn.Timestamp, DeviceName(record, sn.DeviceId, sn.DeviceName),
                Blank(sn.ShiftName), sn.Result == 0
                    ? AssistantQualityVocabulary.ResultOk : AssistantQualityVocabulary.ResultNg)));
        }

        foreach (var order in relevantOrders.Take(5))
        {
            timeline.Add((order.StartedAt ?? order.CreatedAt, Fmt(AssistantQualityVocabulary.TraceWorkOrder,
                order.OrderNo, DeviceName(record, order.DeviceId, order.DeviceName),
                Blank(order.ProductCode), AssistantQualityVocabulary.FormatWorkOrderStatus(order.Status),
                order.CompletedOkCount ?? 0, order.CompletedNgCount ?? 0)));
        }

        var alarmDevices = matchedInspections.Select(x => x.DeviceId)
            .Concat(matchedNcrs.Select(x => x.DeviceId))
            .Concat(matchedSnEvents.Select(x => x.DeviceId))
            .Concat(relevantOrders.Select(x => x.DeviceId))
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToHashSet(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(options.DeviceId))
            alarmDevices.Add(options.DeviceId.Trim());

        var directAnchors = matchedInspections.Select(x => (x.DeviceId, Time: x.CreatedAt))
            .Concat(matchedNcrs.Select(x => (x.DeviceId, Time: x.CreatedAt)))
            .Concat(matchedSnEvents.Select(x => (x.DeviceId, Time: x.Timestamp)))
            .ToList();

        var filteredAlarms = record.AlarmEvents
            .Where(x => x.EventType == Kanban.Collector.Core.Entities.AlarmEventType.Triggered
                && alarmDevices.Contains(x.DeviceId)
                && ExactMatch(x.DeviceId, options.DeviceId))
            .OrderBy(x => x.EventTime)
            .Take(5)
            .ToList();

        foreach (var alarm in filteredAlarms)
        {
            var isDirect = directAnchors.Any(anchor =>
                    string.Equals(anchor.DeviceId, alarm.DeviceId, StringComparison.Ordinal)
                    && Math.Abs((alarm.EventTime - anchor.Time).TotalMinutes) <= 30)
                || relevantOrders.Any(order =>
                    string.Equals(order.DeviceId, alarm.DeviceId, StringComparison.Ordinal)
                    && alarm.EventTime >= (order.StartedAt ?? order.CreatedAt)
                    && alarm.EventTime <= (order.CompletedAt ?? order.PlannedEnd));
            var template = isDirect
                ? AssistantQualityVocabulary.TraceAlarmDirect
                : AssistantQualityVocabulary.TraceAlarmTimeRelated;
            timeline.Add((alarm.EventTime, Fmt(template,
                DeviceName(record, alarm.DeviceId, alarm.DeviceName), alarm.EventTime,
                alarm.AlarmName, Blank(alarm.ShiftName))));
        }

        if (timeline.Count == 0)
        {
            lines.Add(AssistantQualityVocabulary.TraceEmpty);
            if (missingKeyKinds.Count > 0)
                lines.Add(Fmt(AssistantQualityVocabulary.TraceMissingKeysHint, string.Join("、", missingKeyKinds)));
            return string.Join("\n", lines);
        }

        var displayedTimeline = timeline.OrderBy(x => x.Time).Take(options.MaxRows).ToList();
        lines.AddRange(displayedTimeline.Select(x => x.Text));
        var traceTotalInDb = record.Coverage?.TotalInDb ?? (record.Inspections.Count + record.Nonconformances.Count + record.SnEvents.Count);
        var traceLoaded = record.Coverage?.LoadedCount ?? (record.Inspections.Count + record.Nonconformances.Count + record.SnEvents.Count);
        var traceMatched = matchedInspections.Count + matchedNcrs.Count + matchedSnEvents.Count;
        lines.Add(FormatCoverage(traceTotalInDb, traceLoaded, traceMatched, displayedTimeline.Count));
        if (missingKeyKinds.Count > 0)
            lines.Add(Fmt(AssistantQualityVocabulary.TraceMissingKeysHint, string.Join("、", missingKeyKinds)));
        lines.Add(AssistantQualityVocabulary.CaveatSnBatch);
        lines.Add(AssistantQualityVocabulary.TraceTimelineNote);
        return string.Join("\n", lines);
    }

    // ──────────────────────────── 11. 不良率升高综合排查（8 步） ────────────────────────────

    public string DiagnoseDefectRateRise(string args, DateTime now, string? selectedDevice)
    {
        var options = ParseOptions(args, now, selectedDevice);
        var (record, problem) = LoadRecord(options, now);
        if (problem != null)
            return problem;

        var increments = BuildIncrements(record, options);
        var overall = QualityRateSlice.Create(AssistantQualityVocabulary.LabelWindowOverall,
            increments.Sum(x => x.OkDelta), increments.Sum(x => x.NgDelta));
        var daily = QualityStats.BuildDailySlices(options.From, options.To, increments);
        var mid = options.From.Date.AddDays(Math.Max(1, (int)Math.Ceiling((options.To.Date - options.From.Date).TotalDays / 2.0)));
        var earlyIncs = increments.Where(x => x.Log.Timestamp < mid).ToList();
        var lateIncs = increments.Where(x => x.Log.Timestamp >= mid).ToList();
        var comparison = QualityStats.Compare(
            QualityRateSlice.Create(AssistantQualityVocabulary.LabelEarly, earlyIncs.Sum(x => x.OkDelta), earlyIncs.Sum(x => x.NgDelta)),
            QualityRateSlice.Create(AssistantQualityVocabulary.LabelLate, lateIncs.Sum(x => x.OkDelta), lateIncs.Sum(x => x.NgDelta)),
            MixBy(earlyIncs), MixBy(lateIncs));

        var defects = BuildDefectParetoRows(record, options, 5);
        var devices = QualityStats.GroupSlices(increments, inc => DeviceName(record, inc.DeviceId, inc.DeviceName));
        var recipes = QualityStats.GroupSlices(increments, inc => RecipeOf(record, inc),
            recipeSelector: inc => RecipeOf(record, inc));
        var products = QualityStats.GroupSlices(increments, inc => ProductOf(record, inc) ?? AssistantQualityVocabulary.NoWorkOrder,
            productSelector: inc => ProductOf(record, inc));
        var shifts = QualityStats.GroupSlices(increments, inc => Blank(inc.ShiftName));
        var alarms = BuildAlarmContrasts(record, increments);
        var history = BuildHistoricalNcrs(record, defects);
        var hypotheses = BuildHypotheses(overall, comparison, defects, devices, recipes, products, shifts, alarms);

        var lines = new List<string>
        {
            Fmt(AssistantQualityVocabulary.DiagnosisTitle, options.From, options.To),
            Header(options, record),
            overall.Total > 0
                ? Fmt(AssistantQualityVocabulary.DiagnosisSampleSummary, overall.Total,
                    overall.DefectRate, overall.Low95, overall.High95)
                : AssistantQualityVocabulary.DiagnosisNoProduction,
            Fmt(AssistantQualityVocabulary.DiagnosisStep1, WindowDayCount(options)),
        };

        // 1. 最近 7 天不良率趋势
        if (daily.Count == 0)
            lines.Add(AssistantQualityVocabulary.TrendNoProduction);
        else
        {
            lines.AddRange(daily.Take(10).Select(FormatTrendDay));
            lines.Add(Fmt(AssistantQualityVocabulary.TrendCompare,
                comparison.Early.DefectRate, comparison.Early.Total,
                comparison.Late.DefectRate, comparison.Late.Total,
                AssistantQualityVocabulary.FormatDelta(comparison.DeltaPercentagePoints),
                comparison.Significant ? AssistantQualityVocabulary.SignificantYes : AssistantQualityVocabulary.SignificantNo,
                overall.SmallSample
                    ? Fmt(AssistantQualityVocabulary.SampleTooSmall, overall.Total, QualityStats.MinRateSamplePieces)
                    : ""));
            if (comparison.MixShiftDistance >= 0.15)
                lines.Add(Fmt(AssistantQualityVocabulary.MixShiftWarning, comparison.MixShiftDistance));
        }

        // 2. 不良类型排名
        lines.Add(AssistantQualityVocabulary.DiagnosisStep2);
        if (defects.Count == 0)
            lines.Add(Fmt(AssistantQualityVocabulary.NoData, AssistantQualityVocabulary.NoDefectData));
        else
            for (var i = 0; i < defects.Count; i++)
                lines.Add(Fmt(AssistantQualityVocabulary.ParetoRow,
                    i + 1, defects[i].DefectName, defects[i].Count,
                    defects[i].Share, defects[i].CumulativeShare, defects[i].AbcClass));

        // 3. 设备对比
        lines.Add(AssistantQualityVocabulary.DiagnosisStep3);
        lines.AddRange(FormatComparisonLines(devices, overall, 5));

        // 4. 配方 / 产品对比
        lines.Add(AssistantQualityVocabulary.DiagnosisStep4);
        lines.Add(AssistantQualityVocabulary.RecipeSection);
        lines.AddRange(FormatComparisonLines(recipes, overall, 4));
        if (products.Count > 0)
        {
            lines.Add(AssistantQualityVocabulary.ProductSection);
            lines.AddRange(FormatComparisonLines(products, overall, 4));
        }
        lines.Add(AssistantQualityVocabulary.CaveatRecipeHistory);

        // 5. 班次对比
        lines.Add(AssistantQualityVocabulary.DiagnosisStep5);
        lines.AddRange(FormatComparisonLines(shifts, overall, 4));

        // 6. 报警发生前后质量对比
        lines.Add(AssistantQualityVocabulary.DiagnosisStep6);
        if (alarms.Count == 0)
            lines.Add(AssistantQualityVocabulary.AlarmContrastNone);
        else
        {
            lines.Add(Fmt(AssistantQualityVocabulary.AlarmContrastTitle, AlarmWindowMinutes));
            foreach (var item in alarms)
                lines.Add(Fmt(AssistantQualityVocabulary.AlarmContrastRow,
                    item.DeviceName, item.AlarmTime, item.AlarmName,
                    item.BeforeRate, item.BeforeOk + item.BeforeNg,
                    item.AfterRate, item.AfterOk + item.AfterNg,
                    AssistantQualityVocabulary.FormatDelta(item.DeltaPercentagePoints),
                    item.SmallSample
                        ? Fmt(AssistantQualityVocabulary.SampleTooSmall,
                            Math.Min(item.BeforeOk + item.BeforeNg, item.AfterOk + item.AfterNg),
                            QualityStats.MinAlarmWindowPieces)
                        : item.Significant ? AssistantQualityVocabulary.SignificantYes : AssistantQualityVocabulary.SignificantNo));
            lines.Add(AssistantQualityVocabulary.AlarmContrastNote);
        }

        // 7. 检索相关历史质量问题
        lines.Add(AssistantQualityVocabulary.DiagnosisStep7);
        if (history.Count == 0 && record.KnowledgeHints.Count == 0)
            lines.Add(AssistantQualityVocabulary.HistoryNone);
        else
        {
            foreach (var ncr in history.Take(4))
                lines.Add(Fmt(AssistantQualityVocabulary.HistoryRow,
                    ncr.NcrNo, ncr.CreatedAt, ncr.DefectName,
                    DeviceName(record, ncr.DeviceId, ncr.DeviceName),
                    Short(ncr.RootCause ?? "", 50), Short(ncr.Action ?? "", 50)));
            if (record.KnowledgeHints.Count > 0)
                lines.Add(Fmt(AssistantQualityVocabulary.HistoryKnowledge,
                    string.Join(AssistantQualityVocabulary.ListSeparator, record.KnowledgeHints.Take(2))));
        }

        // 8. 需要进一步验证的原因（假设，非结论）
        lines.Add(AssistantQualityVocabulary.DiagnosisStep8);
        foreach (var hypothesis in hypotheses)
            lines.Add($"{hypothesis.Title}：{hypothesis.Evidence} {hypothesis.Verification}");
        lines.Add(AssistantQualityVocabulary.HypothesisVerifyAction);
        lines.Add(AssistantQualityVocabulary.CaveatCausal);
        return string.Join("\n", lines);
    }

    // ──────────────────────────── 内部计算与格式化 ────────────────────────────

    private IReadOnlyList<ProductionIncrement> BuildIncrements(QualityRecordSet record, QualityAnalysisOptions options)
    {
        var all = QualityStats.BuildIncrements(record.ProductionLogs, options.From);
        if (options.Shift is null && options.ProductCode is null && options.Recipe is null
            && options.BatchNo is null && options.DefectName is null)
            return all;
        // 缺陷名称对生产件数无筛选意义，忽略；批次号在产线日志中不存在，不可用产线件数冒充。
        if (options.BatchNo is not null)
            return [];
        return all.Where(inc =>
            (options.Shift is null || string.Equals(inc.Log.ShiftName, options.Shift, StringComparison.Ordinal))
            && (options.Recipe is null || string.Equals(RecipeOf(record, inc.Log), options.Recipe, StringComparison.Ordinal))
            && (options.ProductCode is null || string.Equals(ProductOf(record, inc.Log), options.ProductCode, StringComparison.Ordinal)))
            .ToList();
    }

    /// <summary>时间窗覆盖的自然天数（用于标题跟随实际窗口，而不是写死「近 7 天」）。</summary>
    private static int WindowDayCount(QualityAnalysisOptions options)
        => Math.Max(1, (options.To.Date - options.From.Date).Days + 1);

    private static IReadOnlyDictionary<string, int> MixBy(IReadOnlyList<ProductionIncrement> increments)    {
        var mix = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var inc in increments)
        {
            var key = string.IsNullOrWhiteSpace(inc.Log.ShiftName)
                ? AssistantQualityVocabulary.NoShift : inc.Log.ShiftName.Trim();
            mix.TryGetValue(key, out var count);
            mix[key] = count + inc.OkDelta + inc.NgDelta;
        }
        return mix;
    }

    private static string FormatTrendDay(QualityRateSlice day)
        => day.Total >= QualityStats.MinRateSamplePieces
            ? Fmt(AssistantQualityVocabulary.TrendDay, day.Day ?? default, day.DefectRate, day.Ng, day.Total)
            : Fmt(AssistantQualityVocabulary.TrendDaySmall, day.Day ?? default, day.Total);

    private static void AppendInspectionAndNcrTrend(List<string> lines, QualityRecordSet record)
    {
        var trend = record.Overview?.Trend;
        if (trend == null || trend.Count == 0)
            return;
        lines.Add(Fmt(AssistantQualityVocabulary.TrendInspection,
            string.Join(AssistantQualityVocabulary.ListSeparator, trend.Where(x => x.Inspections > 0).Take(8)
                .Select(x => $"{x.Date:MM-dd}:{x.Passed}/{x.Failed}"))));
        var ncrDays = trend.Where(x => x.Nonconformances > 0).Take(8)
            .Select(x => $"{x.Date:MM-dd}:{x.Nonconformances}");
        if (ncrDays.Any())
            lines.Add(Fmt(AssistantQualityVocabulary.TrendNcr, string.Join(AssistantQualityVocabulary.ListSeparator, ncrDays)));
    }

    private IReadOnlyList<QualityDefectRankRow> BuildDefectParetoRows(
        QualityRecordSet record, QualityAnalysisOptions options, int maxRows)
    {
        var bounds = FilterDefectBounds(record.DefectBounds, options);
        var increments = DefectWindowMetrics.ComputeIncrements(bounds, options.From, options.To);
        var names = bounds.GroupBy(x => x.DefectId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Timestamp).First().DefectName,
                StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var pair in increments)
        {
            var name = string.IsNullOrWhiteSpace(names.GetValueOrDefault(pair.Key)) ? pair.Key : names[pair.Key];
            counts.TryGetValue(name, out var existing);
            counts[name] = existing + pair.Value;
        }
        return QualityStats.BuildPareto(counts, maxRows);
    }

    private static IReadOnlyDictionary<string, int> DefectIncrementsByShift(
        IReadOnlyList<DefectHistoryPoint> bounds, QualityAnalysisOptions options)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var group in bounds.GroupBy(b => new { b.DefectId, b.ShiftName }))
        {
            var ordered = group.OrderBy(b => b.Timestamp).ToList();
            var window = ordered.Where(b => b.Timestamp >= options.From && b.Timestamp <= options.To).ToList();
            if (window.Count == 0)
                continue;
            var baselineIndex = ordered.FindLastIndex(b => b.Timestamp < options.From);
            var count = baselineIndex >= 0
                ? Math.Max(0, window[^1].Count - ordered[baselineIndex].Count)
                : Math.Max(0, window[^1].Count - window[0].Count);
            if (count <= 0)
                continue;
            var shift = Blank(group.Key.ShiftName);
            result.TryGetValue(shift, out var existing);
            result[shift] = existing + count;
        }
        return result;
    }

    private static List<DefectHistoryPoint> FilterDefectBounds(
        IReadOnlyList<DefectHistoryPoint> bounds, QualityAnalysisOptions options)
        => bounds.Where(b =>
                (options.Shift is null || string.Equals(b.ShiftName, options.Shift, StringComparison.Ordinal))
                && (options.DefectName is null || b.DefectName.Contains(options.DefectName, StringComparison.OrdinalIgnoreCase)))
            .ToList();

    private IReadOnlyList<QualityAlarmContrast> BuildAlarmContrasts(
        QualityRecordSet record, IReadOnlyList<ProductionIncrement> increments)
    {
        var triggers = record.AlarmEvents
            .Where(x => x.EventType == Kanban.Collector.Core.Entities.AlarmEventType.Triggered)
            .OrderByDescending(x => x.EventTime)
            .Take(20)
            .ToList();
        var result = new List<QualityAlarmContrast>();
        foreach (var alarm in triggers)
        {
            var beforeStart = alarm.EventTime.AddMinutes(-AlarmWindowMinutes);
            var afterEnd = alarm.EventTime.AddMinutes(AlarmWindowMinutes);
            var deviceIncs = increments.Where(x =>
                string.Equals(x.Log.DeviceId, alarm.DeviceId, StringComparison.Ordinal)).ToList();
            var before = deviceIncs.Where(x => x.Log.Timestamp > beforeStart && x.Log.Timestamp <= alarm.EventTime).ToList();
            var after = deviceIncs.Where(x => x.Log.Timestamp > alarm.EventTime && x.Log.Timestamp <= afterEnd).ToList();
            var bOk = before.Sum(x => x.OkDelta);
            var bNg = before.Sum(x => x.NgDelta);
            var aOk = after.Sum(x => x.OkDelta);
            var aNg = after.Sum(x => x.NgDelta);
            if (bOk + bNg == 0 && aOk + aNg == 0)
                continue;
            var bRate = bOk + bNg > 0 ? (double)bNg / (bOk + bNg) : 0;
            var aRate = aOk + aNg > 0 ? (double)aNg / (aOk + aNg) : 0;
            var small = bOk + bNg < QualityStats.MinAlarmWindowPieces
                || aOk + aNg < QualityStats.MinAlarmWindowPieces;
            result.Add(new QualityAlarmContrast(
                DeviceName(record, alarm.DeviceId, alarm.DeviceName),
                alarm.EventTime, alarm.AlarmName,
                bOk, bNg, aOk, aNg, bRate, aRate,
                (aRate - bRate) * 100,
                QualityStats.IsSignificant(bNg, bOk + bNg, aNg, aOk + aNg, QualityStats.MinAlarmWindowPieces),
                small));
        }
        return result
            .OrderByDescending(x => Math.Abs(x.DeltaPercentagePoints))
            .ThenByDescending(x => x.BeforeOk + x.BeforeNg + x.AfterOk + x.AfterNg)
            .Take(MaxAlarmContrastRows)
            .ToList();
    }

    private IReadOnlyList<NonconformanceDto> BuildHistoricalNcrs(
        QualityRecordSet record, IReadOnlyList<QualityDefectRankRow> defects)
    {
        var keyword = defects.FirstOrDefault()?.DefectName;
        if (string.IsNullOrWhiteSpace(keyword))
            return [];
        var historical = _data.LoadHistoricalNcrs(keyword, null, 20)
            .Where(x => !string.IsNullOrWhiteSpace(x.RootCause))
            .OrderByDescending(x => x.CreatedAt)
            .ToList();
        return historical.Count > 0
            ? historical
            : record.Nonconformances.Where(x => !string.IsNullOrWhiteSpace(x.RootCause))
                .OrderByDescending(x => x.CreatedAt).Take(4).ToList();
    }

    private static IReadOnlyList<QualityHypothesis> BuildHypotheses(
        QualityRateSlice overall,
        QualityRateComparison comparison,
        IReadOnlyList<QualityDefectRankRow> defects,
        IReadOnlyList<QualityRateSlice> devices,
        IReadOnlyList<QualityRateSlice> recipes,
        IReadOnlyList<QualityRateSlice> products,
        IReadOnlyList<QualityRateSlice> shifts,
        IReadOnlyList<QualityAlarmContrast> alarms)
    {
        var list = new List<QualityHypothesis>();
        if (comparison.MixShiftDistance >= 0.15)
            list.Add(new QualityHypothesis(AssistantQualityVocabulary.HypothesisTitleMix,
                Fmt(AssistantQualityVocabulary.HypothesisMix, comparison.MixShiftDistance),
                AssistantQualityVocabulary.VerifyMix));
        var worstDevice = devices.FirstOrDefault(d => IsAboveRest(d, overall));
        if (worstDevice != null)
            list.Add(new QualityHypothesis(AssistantQualityVocabulary.HypothesisTitleDevice,
                Fmt(AssistantQualityVocabulary.HypothesisDevice, FormatRate(worstDevice)),
                AssistantQualityVocabulary.VerifyDevice));
        var worstShift = shifts.FirstOrDefault(s => IsAboveRest(s, overall));
        if (worstShift != null)
            list.Add(new QualityHypothesis(AssistantQualityVocabulary.HypothesisTitleShift,
                Fmt(AssistantQualityVocabulary.HypothesisShift, FormatRate(worstShift)),
                AssistantQualityVocabulary.VerifyShift));
        var worstRecipe = recipes.Concat(products).FirstOrDefault(r => IsAboveRest(r, overall));
        if (worstRecipe != null)
            list.Add(new QualityHypothesis(AssistantQualityVocabulary.HypothesisTitleRecipe,
                Fmt(AssistantQualityVocabulary.HypothesisRecipe, FormatRate(worstRecipe)),
                AssistantQualityVocabulary.VerifyRecipe));
        if (defects.Count > 0 && defects[0].Share >= 0.35)
            list.Add(new QualityHypothesis(AssistantQualityVocabulary.HypothesisTitleDefect,
                Fmt(AssistantQualityVocabulary.HypothesisDefect, defects[0].DefectName, defects[0].Share),
                AssistantQualityVocabulary.VerifyDefect));
        var alarm = alarms.FirstOrDefault(a => a.Significant && a.DeltaPercentagePoints > 0);
        if (alarm != null)
            list.Add(new QualityHypothesis(AssistantQualityVocabulary.HypothesisTitleAlarm,
                Fmt(AssistantQualityVocabulary.HypothesisAlarm,
                    Fmt(AssistantQualityVocabulary.AlarmContrastRow,
                        alarm.DeviceName, alarm.AlarmTime, alarm.AlarmName,
                        alarm.BeforeRate, alarm.BeforeOk + alarm.BeforeNg,
                        alarm.AfterRate, alarm.AfterOk + alarm.AfterNg,
                        AssistantQualityVocabulary.FormatDelta(alarm.DeltaPercentagePoints),
                        AssistantQualityVocabulary.SignificantYes)),
                AssistantQualityVocabulary.VerifyAlarm));
        if (!comparison.Significant)
        {
            // 前后段差异未达统计显著（含后半段无产量、样本不足）时必须显式声明，
            // 不能让「缺陷集中」等局部假设被误读成不良率持续升高的结论。
            list.Add(new QualityHypothesis(
                AssistantQualityVocabulary.HypothesisTitleRandom,
                AssistantQualityVocabulary.HypothesisRandom,
                AssistantQualityVocabulary.VerifyRandom));
        }
        else if (list.Count == 0)
        {
            list.Add(new QualityHypothesis(
                AssistantQualityVocabulary.HypothesisTitleInsufficient,
                AssistantQualityVocabulary.HypothesisFallback,
                AssistantQualityVocabulary.VerifyFallback));
        }
        return list;
    }

    private static bool IsAboveRest(QualityRateSlice slice, QualityRateSlice overall)
    {
        if (slice.Total < QualityStats.MinRateSamplePieces)
            return false;
        var restNg = overall.Ng - slice.Ng;
        var restTotal = overall.Total - slice.Total;
        return restTotal >= QualityStats.MinRateSamplePieces
            && slice.DefectRate > (restNg / (double)restTotal)
            && QualityStats.IsSignificant(slice.Ng, slice.Total, restNg, restTotal);
    }

    private static string FormatRate(QualityRateSlice slice)
        => Fmt(AssistantQualityVocabulary.RateCompact,
            slice.Label, slice.DefectRate, slice.Ng, slice.Total);

    private static void AppendComparisonLines(
        List<string> lines, IReadOnlyList<QualityRateSlice> slices, QualityRateSlice overall, int maxRows)
        => lines.AddRange(FormatComparisonLines(slices, overall, maxRows));

    private static IReadOnlyList<string> FormatComparisonLines(
        IReadOnlyList<QualityRateSlice> slices, QualityRateSlice overall, int maxRows)
    {
        var result = new List<string>();
        if (slices.Count == 0)
        {
            result.Add(Fmt(AssistantQualityVocabulary.NoData, AssistantQualityVocabulary.NoCompareData));
            return result;
        }
        result.Add(AssistantQualityVocabulary.CompareBalanced);
        foreach (var slice in slices.Take(maxRows))
        {
            var tag = slice.SmallSample
                ? Fmt(AssistantQualityVocabulary.SmallSampleTag, "")
                : IsAboveRest(slice, overall)
                    ? AssistantQualityVocabulary.SignificantTag
                    : "";
            result.Add(Fmt(AssistantQualityVocabulary.RateLine,
                slice.Label, slice.DefectRate, slice.Low95, slice.High95, slice.Ng, slice.Total) + tag);
        }
        if (slices.Count >= 2)
            result.Add(Fmt(AssistantQualityVocabulary.CompareBest, FormatRate(slices[0]), FormatRate(slices[^1])));
        return result;
    }

    private static string FormatSpcViolations(IReadOnlyList<SpcViolation> violations)
    {
        var counts = violations.GroupBy(x => x.Rule)
            .OrderBy(x => x.Key)
            .Select(x => $"{RuleText(x.Key)} ×{x.Count()}"
                + Fmt(AssistantQualityVocabulary.SpcFirstIndex, x.Min(v => v.Index) + 1));
        return string.Join("；", counts);
    }

    private static string RuleText(SpcViolationRule rule) => rule switch
    {
        SpcViolationRule.Beyond3Sigma => AssistantQualityVocabulary.SpcRule1,
        SpcViolationRule.NineSameSide => AssistantQualityVocabulary.SpcRule2,
        SpcViolationRule.SixTrending => AssistantQualityVocabulary.SpcRule3,
        SpcViolationRule.TwoOfThreeBeyond2Sigma => AssistantQualityVocabulary.SpcRule4,
        _ => rule.ToString(),
    };

    private readonly record struct MeasurementRow(
        string DeviceId, string DeviceName, string ItemName, string Unit,
        double? Lower, double? Upper, double Value);

    private static List<MeasurementRow> CollectMeasurements(
        QualityRecordSet record, QualityAnalysisOptions options, bool requireSpec = false)
    {
        var result = new List<MeasurementRow>();
        foreach (var insp in record.Inspections.Where(x => x.Status != QualityInspectionStatus.Void))
        {
            if (!Match(insp.ProductCode, options.ProductCode) || !ExactMatch(insp.BatchNo, options.BatchNo))
                continue;
            var deviceName = DeviceName(record, insp.DeviceId, insp.DeviceName);
            if (options.DeviceName is not null && !string.Equals(deviceName, options.DeviceName, StringComparison.Ordinal))
                continue;
            foreach (var item in insp.Items)
            {
                if (!string.IsNullOrWhiteSpace(options.ItemName)
                    && !string.Equals(item.ItemName, options.ItemName, StringComparison.Ordinal))
                    continue;
                if (requireSpec && !item.LowerLimit.HasValue && !item.UpperLimit.HasValue)
                    continue;
                foreach (var value in item.Measurements)
                {
                    if (double.IsFinite(value))
                        result.Add(new MeasurementRow(insp.DeviceId, deviceName, item.ItemName,
                            item.Unit ?? "", item.LowerLimit, item.UpperLimit, value));
                }
            }
        }
        return result;
    }

    private static IEqualityComparer<(string DeviceId, string DeviceName, string ItemName, string Unit, double? Lower, double? Upper)>
        ComparerForTuple()
        => new MeasurementGroupComparer();

    private sealed class MeasurementGroupComparer :
        IEqualityComparer<(string DeviceId, string DeviceName, string ItemName, string Unit, double? Lower, double? Upper)>
    {
        public bool Equals(
            (string DeviceId, string DeviceName, string ItemName, string Unit, double? Lower, double? Upper) x,
            (string DeviceId, string DeviceName, string ItemName, string Unit, double? Lower, double? Upper) y)
            => x.DeviceId == y.DeviceId && x.ItemName == y.ItemName
               && x.Lower.Equals(y.Lower) && x.Upper.Equals(y.Upper);

        public int GetHashCode(
            (string DeviceId, string DeviceName, string ItemName, string Unit, double? Lower, double? Upper) obj)
            => HashCode.Combine(obj.DeviceId, obj.ItemName, obj.Lower, obj.Upper);
    }

    private static int CountOutOfSpec(IReadOnlyList<double> values, double? lower, double? upper)
        => values.Count(v => (lower.HasValue && v < lower.Value) || (upper.HasValue && v > upper.Value));

    private static string DeviceName(QualityRecordSet record, string id, string snapshot)
    {
        if (!string.IsNullOrWhiteSpace(snapshot))
            return snapshot.Trim();
        var found = record.Devices.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.Ordinal));
        return found?.Name?.Trim() ?? Blank(id);
    }

    private static string RecipeOf(QualityRecordSet record, ProductionLog log)
        => record.Devices.FirstOrDefault(d => string.Equals(d.Id, log.DeviceId, StringComparison.Ordinal))?.RecipeName
            is { Length: > 0 } recipe ? recipe.Trim() : AssistantQualityVocabulary.Unfilled;

    private static string? ProductOf(QualityRecordSet record, ProductionLog log)
        => log.WorkOrderId is int id
            ? record.WorkOrders.FirstOrDefault(o => o.Id == id)?.ProductCode?.Trim()
            : null;

    private static NonconformanceDisposition ParseDisposition(string name)
        => Enum.TryParse<NonconformanceDisposition>(name, true, out var value)
            ? value : NonconformanceDisposition.Pending;

    private static string LimitText(double? value)
        => value.HasValue ? value.Value.ToString("0.###", CultureInfo.InvariantCulture) : AssistantQualityVocabulary.CpkSpecUnset;

    private static string Header(QualityAnalysisOptions options, QualityRecordSet record)
        => string.Join("\n",
            Fmt(AssistantQualityVocabulary.HeaderRange, options.From, options.To),
            Fmt(AssistantQualityVocabulary.HeaderScope, Scope(options, record)));

    private static string Scope(QualityAnalysisOptions options, QualityRecordSet record)
    {
        var parts = new List<string>();
        if (options.DeviceName is not null && record.Devices.Count == 1)
            parts.Add(Fmt(AssistantQualityVocabulary.ScopeDevice, record.Devices[0].Name));
        else if (options.DeviceName is not null)
            parts.Add(options.DeviceName);
        else
            parts.Add(AssistantQualityVocabulary.ScopeAll);
        if (options.ProductCode is not null)
            parts.Add(Fmt(AssistantQualityVocabulary.ScopeProduct, options.ProductCode));
        if (options.BatchNo is not null)
            parts.Add(Fmt(AssistantQualityVocabulary.ScopeBatch, options.BatchNo));
        if (options.Shift is not null)
            parts.Add(Fmt(AssistantQualityVocabulary.ScopeShift, options.Shift));
        return string.Join(" / ", parts);
    }

    private static string TraceKey(QualityAnalysisOptions options)
        => options.BatchNo ?? options.ProductCode ?? options.DefectName ?? options.Keyword ?? "";

    private static string FormatCoverage(int totalInDb, int loadedCount, int matchedCount, int displayedCount)
    {
        var coverage = totalInDb > 0 ? Math.Min(1.0, (double)loadedCount / totalInDb) : 1.0;
        return $"数据覆盖：数据库共 {totalInDb} 条，实际读取 {loadedCount} 条（覆盖率 {coverage:P0}），条件匹配 {matchedCount} 条，页面展示 {displayedCount} 条。";
    }

    private static string Blank(string? text) => string.IsNullOrWhiteSpace(text) ? "—" : text.Trim();

    private static string Short(string text, int max)
        => text.Length <= max ? text : text[..max] + "…";

    private static bool Match(string? value, string? filter)
        => string.IsNullOrWhiteSpace(filter)
           || (!string.IsNullOrWhiteSpace(value)
               && value.Contains(filter, StringComparison.OrdinalIgnoreCase));

    private static bool ExactMatch(string? value, string? filter)
        => string.IsNullOrWhiteSpace(filter)
           || (!string.IsNullOrWhiteSpace(value)
               && string.Equals(value.Trim(), filter.Trim(), StringComparison.OrdinalIgnoreCase));

    private static bool ExactMatchValue(string? value, string? filter)
        => !string.IsNullOrWhiteSpace(filter)
           && !string.IsNullOrWhiteSpace(value)
           && string.Equals(value.Trim(), filter.Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool MatchTraceKeyword(
        string? keyword,
        string? docNo,
        string? batchNo,
        string? sn,
        params string?[] fuzzyFields)
    {
        if (string.IsNullOrWhiteSpace(keyword))
            return true;
        return ExactMatchValue(docNo, keyword)
            || ExactMatchValue(batchNo, keyword)
            || ExactMatchValue(sn, keyword)
            || fuzzyFields.Any(v => !string.IsNullOrWhiteSpace(v)
                && v.Contains(keyword.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static bool MatchAny(string? filter, params string?[] values)
        => string.IsNullOrWhiteSpace(filter)
           || values.Any(v => !string.IsNullOrWhiteSpace(v)
               && v.Contains(filter, StringComparison.OrdinalIgnoreCase));

    private static bool MatchStatus(string statusText, string? filter)
        => string.IsNullOrWhiteSpace(filter)
           || statusText.Contains(filter, StringComparison.OrdinalIgnoreCase)
           || (filter == AssistantQualityVocabulary.StatusUnclosed
               && statusText is not (AssistantQualityVocabulary.StatusClosed
                   or AssistantQualityVocabulary.StatusVoid
                   or AssistantQualityVocabulary.StatusClosedEn
                   or AssistantQualityVocabulary.StatusVoidEn));

    private static string Fmt(string template, params object?[] args) => AssistantQualityVocabulary.FormatResult(template, args);

    /// <summary>解析工具参数（时间、设备与维度筛选），非法时间不回退到默认窗口。</summary>
    private QualityAnalysisOptions ParseOptions(string? argumentsJson, DateTime now, string? selectedDevice)
    {
        var args = ReadArguments(argumentsJson);
        var (from, to) = ResolveRange(Get(args, "period"), now);
        var device = Get(args, "device");
        if (AssistantQualityVocabulary.CurrentDeviceAliases.Contains(device, StringComparer.Ordinal))
            device = selectedDevice?.Trim() ?? "";
        if (AssistantQualityVocabulary.AllPlantAliases.Contains(device, StringComparer.Ordinal))
            device = "";
        var limit = Get(args, "limit");
        var maxRows = int.TryParse(limit, out var parsed) ? Math.Clamp(parsed, 1, 30) : 10;
        return new QualityAnalysisOptions(
            From: from,
            To: to,
            DeviceName: string.IsNullOrWhiteSpace(device) ? null : device,
            ProductCode: NullOrTrim(Get(args, "product")),
            BatchNo: NullOrTrim(Get(args, "batch")),
            Recipe: NullOrTrim(Get(args, "recipe")),
            Shift: NullOrTrim(Get(args, "shift")),
            DefectName: NullOrTrim(Get(args, "defect")),
            ItemName: NullOrTrim(Get(args, "item")),
            Keyword: NullOrTrim(Get(args, "keyword")),
            Status: NullOrTrim(Get(args, "status")),
            MaxRows: maxRows);
    }

    private (DateTime From, DateTime To) ResolveRange(string period, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(period))
            return (now.Date.AddDays(-(DefaultDays - 1)), now);
        var windows = AssistantQuery.ReadWindows(period, now);
        if (windows.Count == 0)
            throw new ArgumentException(Fmt(AssistantQualityVocabulary.InvalidPeriod, period));
        var resolved = AssistantQuery.ResolveWindows(
            new AssistantAsk(true, false, false, true, [], false, windows),
            now,
            _settings.GetShiftsSnapshot(),
            AssistantQuery.RetentionDays());
        var problems = resolved.Where(w => w.Problem != null).Select(w => w.Problem!).Distinct().ToList();
        if (problems.Count > 0)
            throw new ArgumentException(string.Join("；", problems));
        return (resolved.Min(w => w.From), resolved.Max(w => w.To));
    }

    private static Dictionary<string, string> ReadArguments(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return [];
            return doc.RootElement.EnumerateObject()
                .Where(p => p.Value.ValueKind == JsonValueKind.String)
                .ToDictionary(p => p.Name, p => p.Value.GetString() ?? "", StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string Get(IReadOnlyDictionary<string, string> args, string name)
        => args.TryGetValue(name, out var value) ? value.Trim() : "";

    private static string? NullOrTrim(string value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
