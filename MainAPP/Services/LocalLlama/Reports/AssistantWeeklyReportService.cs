using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>
/// 生产周报聚合服务：按周一至周日汇总已生成的日报，按周起始日幂等写入。
/// </summary>
public sealed class AssistantWeeklyReportService
{
    private readonly AssistantReportRepository _repository;

    public AssistantWeeklyReportService(AssistantReportRepository repository)
    {
        _repository = repository;
    }

    public static DateTime WeekStart(DateTime date)
        => date.Date.AddDays(-((int)date.DayOfWeek + 6) % 7);

    public IReadOnlyList<AssistantShiftReport> List(int limit = 30)
        => _repository.List(AssistantReportType.Weekly, limit: limit);

    /// <summary>为指定日期所在周生成正式周报；已有则直接返回。</summary>
    public AssistantShiftReport? EnsureForWeek(DateTime date, bool backfill = false)
    {
        var weekStart = WeekStart(date);
        var weekEnd = weekStart.AddDays(7);
        var key = AssistantReportRepository.WeeklyKey(weekStart);
        var existing = _repository.GetByKey(key);
        if (existing is { IsOfficial: true })
            return existing;

        var dailies = _repository.List(AssistantReportType.Daily, from: weekStart, to: weekEnd.AddTicks(-1), limit: 10)
            .Where(item => item.PeriodStart >= weekStart && item.PeriodStart < weekEnd)
            .OrderBy(item => item.PeriodStart)
            .ToList();
        if (dailies.Count == 0)
            return null;

        var previous = _repository.GetByKey(AssistantReportRepository.WeeklyKey(weekStart.AddDays(-7)));
        var report = new AssistantShiftReport
        {
            Key = key,
            Type = AssistantReportType.Weekly,
            ShiftName = AssistantShiftReportVocabulary.ReportTypeWeekly,
            PeriodStart = weekStart,
            PeriodEnd = weekEnd,
            GeneratedAt = DateTime.Now,
            IsOfficial = true,
            IsBackfill = backfill,
            UsedLlm = false,
            Metrics = AssistantReportAggregator.Aggregate(dailies.Select(item => item.Metrics).ToList()),
            PreviousMetrics = previous?.Metrics,
            Issues = dailies.SelectMany(item => item.Issues).Take(5).ToList(),
            FocusPoints = dailies[^1].FocusPoints,
            SubReportKeys = dailies.Select(item => item.Key).ToList(),
            SubReports = dailies,
        };
        report.Content = AssistantShiftReportVocabulary.FormatReport(report);
        return _repository.AddOfficial(report);
    }
}
