using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Metrics;

namespace MainAPP.Services;

/// <summary>P1-05 质量分析查询条件。时间窗统一按 [From, To] 闭区间解释。</summary>
public sealed record QualityAnalysisOptions(
    DateTime From,
    DateTime To,
    string? DeviceId = null,
    string? DeviceName = null,
    string? ProductCode = null,
    string? BatchNo = null,
    string? Recipe = null,
    string? Shift = null,
    string? DefectName = null,
    string? ItemName = null,
    string? Keyword = null,
    string? Status = null,
    int MaxRows = 10);

/// <summary>质量数据读取覆盖情况（数据库总数 / 实际读取 / 条件匹配 / 页面展示 / 覆盖率）。</summary>
public sealed record QualityDataCoverage(
    int InspectionsTotalInDb,
    int InspectionsLoaded,
    int NcrsTotalInDb,
    int NcrsLoaded,
    int SnEventsTotalInDb,
    int SnEventsLoaded)
{
    public int TotalInDb => InspectionsTotalInDb + NcrsTotalInDb + SnEventsTotalInDb;
    public int LoadedCount => InspectionsLoaded + NcrsLoaded + SnEventsLoaded;
    public double CoverageRate => TotalInDb > 0 ? Math.Min(1.0, (double)LoadedCount / TotalInDb) : 1.0;
}

/// <summary>一次质量分析所需的归一化数据快照（由数据加载器从各单源服务读取）。</summary>
public sealed record QualityRecordSet(
    IReadOnlyList<ProductionLog> ProductionLogs,
    IReadOnlyList<DefectHistoryPoint> DefectBounds,
    IReadOnlyList<AlarmEventRecord> AlarmEvents,
    IReadOnlyList<QualityInspectionDto> Inspections,
    IReadOnlyList<NonconformanceDto> Nonconformances,
    IReadOnlyList<WorkOrder> WorkOrders,
    IReadOnlyList<Device> Devices,
    IReadOnlyList<SnEventRecord> SnEvents,
    QualityOverviewDto? Overview,
    IReadOnlyList<string> KnowledgeHints,
    string? Problem = null,
    QualityDataCoverage? Coverage = null);

/// <summary>一组良率/不良率统计切片。</summary>
public sealed record QualityRateSlice(
    string Label,
    int Ok,
    int Ng,
    int Total,
    double DefectRate,
    double Low95,
    double High95,
    bool SmallSample,
    string? ProductCode = null,
    string? Recipe = null,
    string? DeviceId = null,
    string? Shift = null,
    DateTime? Day = null)
{
    public static QualityRateSlice Create(string label, int ok, int ng, string? productCode = null,
        string? recipe = null, string? deviceId = null, string? shift = null,
        DateTime? day = null, int minSample = QualityStats.MinRateSamplePieces)
        => new(label, ok, ng, ok + ng,
            ok + ng > 0 ? (double)ng / (ok + ng) : 0,
            QualityStats.WilsonLow(ng, ok + ng),
            QualityStats.WilsonHigh(ng, ok + ng),
            ok + ng < minSample,
            productCode, recipe, deviceId, shift, day);
}

/// <summary>前后两段对比与统计显著性结论。</summary>
public sealed record QualityRateComparison(
    QualityRateSlice Early,
    QualityRateSlice Late,
    double DeltaPercentagePoints,
    bool Significant,
    double MixShiftDistance);

/// <summary>帕累托一行（缺陷类型 + 新增件数 + 累计占比 + ABC 分级）。</summary>
public sealed record QualityDefectRankRow(
    string DefectName,
    int Count,
    double Share,
    double CumulativeShare,
    string AbcClass);

/// <summary>报警前后质量对比行。</summary>
public sealed record QualityAlarmContrast(
    string DeviceName,
    DateTime AlarmTime,
    string AlarmName,
    int BeforeOk,
    int BeforeNg,
    int AfterOk,
    int AfterNg,
    double BeforeRate,
    double AfterRate,
    double DeltaPercentagePoints,
    bool Significant,
    bool SmallSample);

/// <summary>待验证原因假设（含证据与验证动作）。</summary>
public sealed record QualityHypothesis(string Title, string Evidence, string Verification);

/// <summary>不良率升高综合诊断报告（8 步）。</summary>
public sealed record QualityRiseDiagnosis(
    DateTime From,
    DateTime To,
    QualityRateSlice Overall,
    IReadOnlyList<QualityRateSlice> Daily,
    QualityRateComparison Comparison,
    IReadOnlyList<QualityDefectRankRow> Defects,
    IReadOnlyList<QualityRateSlice> Devices,
    IReadOnlyList<QualityRateSlice> Recipes,
    IReadOnlyList<QualityRateSlice> Products,
    IReadOnlyList<QualityRateSlice> Shifts,
    IReadOnlyList<QualityAlarmContrast> Alarms,
    IReadOnlyList<NonconformanceDto> HistoryNcrs,
    IReadOnlyList<string> KnowledgeHints,
    IReadOnlyList<QualityHypothesis> Hypotheses);

/// <summary>质量分析数据加载抽象，便于无数据库单元测试替换。</summary>
public interface IQualityAnalysisData
{
    QualityRecordSet Load(QualityAnalysisOptions options, DateTime now);

    /// <summary>按关键词 / 设备检索历史不合格品报告（用于「相关历史质量问题」检索）。</summary>
    IReadOnlyList<NonconformanceDto> LoadHistoricalNcrs(string? keyword, string? deviceId, int limit);
}
