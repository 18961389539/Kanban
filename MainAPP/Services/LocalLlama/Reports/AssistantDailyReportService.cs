using Kanban.Collector.Core.Services;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>
/// 生产日报聚合服务：把一个自然日内「开始」的各班次正式报告汇总成一份日报，
/// 与班次报告共用仓储，按日期幂等写入。
/// </summary>
public sealed class AssistantDailyReportService
{
    private readonly AssistantReportRepository _repository;

    public AssistantDailyReportService(AssistantReportRepository repository)
    {
        _repository = repository;
    }

    public IReadOnlyList<AssistantShiftReport> List(int limit = 60)
        => _repository.List(AssistantReportType.Daily, limit: limit);

    /// <summary>为指定自然日生成正式日报；已有则直接返回，不重复生成。</summary>
    public AssistantShiftReport? EnsureForDate(DateTime date, bool backfill = false)
    {
        var day = date.Date;
        var key = AssistantReportRepository.DailyKey(day);
        var existing = _repository.GetByKey(key);
        if (existing is { IsOfficial: true })
            return existing;

        // 班次归属到其「开始日期」，避免跨天班次同时计入两天的日报。
        var shifts = _repository.List(AssistantReportType.Shift, from: day, to: day.AddDays(1).AddTicks(-1), limit: 20)
            .Where(item => item.PeriodStart.Date == day)
            .OrderBy(item => item.PeriodStart)
            .ToList();
        if (shifts.Count == 0)
            return null;

        var previous = _repository.GetByKey(AssistantReportRepository.DailyKey(day.AddDays(-1)));
        var report = new AssistantShiftReport
        {
            Key = key,
            Type = AssistantReportType.Daily,
            ShiftName = AssistantShiftReportVocabulary.ReportTypeDaily,
            PeriodStart = day,
            PeriodEnd = day.AddDays(1),
            GeneratedAt = DateTime.Now,
            IsOfficial = true,
            IsBackfill = backfill,
            UsedLlm = false,
            Metrics = AssistantReportAggregator.Aggregate(shifts.Select(item => item.Metrics).ToList()),
            PreviousMetrics = previous?.Metrics,
            Issues = shifts.SelectMany(item => item.Issues).Take(5).ToList(),
            FocusPoints = shifts[^1].FocusPoints,
            SubReportKeys = shifts.Select(item => item.Key).ToList(),
            SubReports = shifts,
        };
        report.Content = AssistantShiftReportVocabulary.FormatReport(report);
        return _repository.AddOfficial(report);
    }
}

/// <summary>交接班报告聚合口径：跨报告累加原始统计量后重新计算合格率/性能率/可用率/OEE。</summary>
public static class AssistantReportAggregator
{
    public static AssistantReportMetrics Aggregate(IReadOnlyList<AssistantReportMetrics> parts)
    {
        var result = new AssistantReportMetrics();
        double weightedOee = 0;
        var weight = 0.0;
        foreach (var item in parts)
        {
            result.OkCount += item.OkCount;
            result.NgCount += item.NgCount;
            result.Output += item.Output;
            result.IdealOutput += item.IdealOutput;
            result.AlarmCount += item.AlarmCount;
            result.DowntimeMinutes += item.DowntimeMinutes;
            result.RunMinutes += item.RunMinutes;
            result.AlarmMinutes += item.AlarmMinutes;
            result.PausedMinutes += item.PausedMinutes;
            var w = item.RunMinutes > 0 ? item.RunMinutes : 1;
            weightedOee += item.Oee * w;
            weight += w;
        }
        result.PassRate = Kanban.Collector.Core.Services.OeeCalculator.CalculateQualityRate(result.OkCount, result.NgCount);
        if (result.IdealOutput > 0)
        {
            var performance = Kanban.Collector.Core.Services.OeeCalculator.CalculatePerformanceRate(
                result.OkCount, result.NgCount, result.IdealOutput);
            var availability = Kanban.Collector.Core.Services.OeeCalculator.CalculateAvailabilityRate(
                result.RunMinutes, result.AlarmMinutes);
            result.Oee = Kanban.Collector.Core.Services.OeeCalculator.CalculateOee(
                result.PassRate, performance, availability);
        }
        else
        {
            result.Oee = weight > 0 ? weightedOee / weight : 0;
        }
        return result;
    }
}
