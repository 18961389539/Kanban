using System.Globalization;
using MainAPP.Resources;
using MainAPP.Services;
using Xunit;

namespace MainAPP.Tests.Unit;

[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public class AssistantEvidenceTests
{
    private static readonly DateTime Now = new(2026, 12, 22, 18, 0, 0);
    private static readonly DateTime From = new(2026, 12, 22, 0, 0, 0);
    private static readonly DateTime To = new(2026, 12, 22, 18, 0, 0);
    private static readonly DateTime YesterdayFrom = new(2026, 12, 21, 0, 0, 0);
    private static readonly DateTime YesterdayTo = new(2026, 12, 21, 23, 59, 0);
    private static readonly DateTime LastYearFrom = new(2025, 12, 22, 0, 0, 0);
    private static readonly DateTime LastYearTo = new(2025, 12, 22, 23, 59, 0);

    // 固定数据集：三台设备、11 个关键指标，所有数值互不相同，便于精确定位交叉引用。
    private static readonly (string Name, string Id)[] Devices =
        [("设备A", "dA"), ("设备B", "dB"), ("设备C", "dC")];

    private static readonly (string Metric, string Alias, string Unit, decimal A, decimal B, decimal C)[] KeyMetrics =
    [
        (AssistantMetric.Output, "产量", AssistantUnit.Piece, 1201m, 902m, 603m),
        (AssistantMetric.OkCount, "合格", AssistantUnit.Piece, 1153m, 857m, 543m),
        (AssistantMetric.NgCount, "不良", AssistantUnit.Piece, 48m, 45m, 60m),
        (AssistantMetric.Oee, "综合 OEE", AssistantUnit.Percent, 85.1m, 72.2m, 60.3m),
        (AssistantMetric.QualityRate, "良品率", AssistantUnit.Percent, 96.1m, 95.2m, 90.3m),
        (AssistantMetric.PerformanceRate, "性能率", AssistantUnit.Percent, 90.1m, 80.2m, 75.3m),
        (AssistantMetric.AvailabilityRate, "开动率", AssistantUnit.Percent, 98.3m, 94.6m, 88.7m),
        (AssistantMetric.RunTime, "运行", AssistantUnit.Hour, 8.1m, 6.2m, 4.3m),
        (AssistantMetric.AlarmTime, "报警时长", AssistantUnit.Hour, 0.1m, 0.3m, 0.5m),
        (AssistantMetric.Downtime, "停机", AssistantUnit.Hour, 0.5m, 1.1m, 1.6m),
        (AssistantMetric.TargetCycle, "目标产能", AssistantUnit.PiecesPerHour, 201m, 202m, 203m),
    ];

    private static AssistantEvidenceStore BuildStore()
    {
        var store = new AssistantEvidenceStore
        {
            WindowFrom = From,
            WindowTo = To,
            SelectedDeviceName = "设备A",
        };
        foreach (var (name, id) in Devices)
            store.RegisterDevice(id, name);

        foreach (var (metric, _, unit, a, b, c) in KeyMetrics)
        {
            var values = new Dictionary<string, decimal> { ["dA"] = a, ["dB"] = b, ["dC"] = c };
            foreach (var (name, id) in Devices)
                Add(store, id, metric, values[id], unit, From, To, AssistantEvidenceText.SourceOee);
        }

        // 昨日、去年同期与班次基线，供派生指标计算
        Add(store, "dA", AssistantMetric.Output, 1000m, AssistantUnit.Piece, YesterdayFrom, YesterdayTo, "yesterday");
        Add(store, "dB", AssistantMetric.Output, 800m, AssistantUnit.Piece, YesterdayFrom, YesterdayTo, "yesterday");
        Add(store, "dC", AssistantMetric.Output, 500m, AssistantUnit.Piece, YesterdayFrom, YesterdayTo, "yesterday");
        Add(store, "dA", AssistantMetric.Oee, 84.6m, AssistantUnit.Percent, YesterdayFrom, YesterdayTo, "yesterday");
        Add(store, "dA", AssistantMetric.Output, 800m, AssistantUnit.Piece, LastYearFrom, LastYearTo, "last_year");
        Add(store, "dA", AssistantMetric.Output, 700m, AssistantUnit.Piece, From, From.AddHours(8), "shift_a");
        Add(store, "dA", AssistantMetric.Output, 500m, AssistantUnit.Piece, From.AddHours(8), To, "shift_b");
        return store;
    }

    private static AssistantEvidence Add(
        AssistantEvidenceStore store, string deviceId, string metric, decimal value, string unit,
        DateTime from, DateTime to, string source)
        => store.Add(new AssistantEvidence("", deviceId, metric, value, unit, from, to, source, Now));

    private static AssistantValidationResult Check(string answer, AssistantEvidenceStore? store = null)
        => AssistantAnswerValidator.Validate(answer, store ?? BuildStore(), Now);

    // ──────────── 正确绑定：3 设备 × 11 指标 = 33 条 ────────────

    public static IEnumerable<object[]> ValidBindingCases()
    {
        var store = BuildStore();
        foreach (var (name, id) in Devices)
        foreach (var (metric, alias, unit, a, b, c) in KeyMetrics)
        {
            var value = id == "dA" ? a : id == "dB" ? b : c;
            yield return [name, id, metric, value, unit, $"{name}今天{alias}{AssistantUnit.Format(value, unit)}"];
        }
    }

    [Theory]
    [MemberData(nameof(ValidBindingCases))]
    public void Valid_DeviceMetricBinding_Passes(string name, string id, string metric, decimal value, string unit, string answer)
    {
        var result = Check(answer);
        Assert.True(result.IsValid, $"应通过：{answer}；违规={string.Join(",", result.Violations.Select(v => v.Kind))}");
        Assert.NotEmpty(result.Matched);
        Assert.Contains(result.Matched, item => item.Metric == metric && item.DeviceId == id);
    }

    // ──────────── 交叉引用：3 设备 × 11 指标 × 2 个错误设备值 = 66 条 ────────────

    public static IEnumerable<object[]> CrossDeviceCases()
    {
        foreach (var (name, id) in Devices)
        foreach (var (_, alias, unit, a, b, c) in KeyMetrics)
        {
            var own = id == "dA" ? a : id == "dB" ? b : c;
            var otherValues = new[] { a, b, c }.Where(v => v != own).Distinct().ToArray();
            foreach (var foreign in otherValues)
                yield return [$"{name}今天{alias}{AssistantUnit.Format(foreign, unit)}"];
        }
    }

    [Theory]
    [MemberData(nameof(CrossDeviceCases))]
    public void CrossDevice_IsRejected(string answer)
    {
        var result = Check(answer);
        Assert.False(result.IsValid, $"应拒绝交叉引用：{answer}");
        Assert.Contains(result.Violations, v => v.Kind == AssistantViolationKind.CrossDevice);
    }

    // ──────────── 用户给出的典型示例 ────────────

    [Fact]
    public void UserExample_DeviceAWithDeviceBNumbers_IsRejected()
    {
        var answer = "设备A今天生产900件，OEE为72%。";
        var store = BuildStore();
        Add(store, "dA", AssistantMetric.Output, 1200m, AssistantUnit.Piece, From, To, "today");
        Add(store, "dA", AssistantMetric.Oee, 85m, AssistantUnit.Percent, From, To, "today");
        Add(store, "dB", AssistantMetric.Output, 900m, AssistantUnit.Piece, From, To, "today");
        Add(store, "dB", AssistantMetric.Oee, 72m, AssistantUnit.Percent, From, To, "today");

        var result = AssistantAnswerValidator.Validate(answer, store, Now);
        Assert.False(result.IsValid);
        Assert.Equal(2, result.Violations.Count(v => v.Kind == AssistantViolationKind.CrossDevice));
        Assert.Contains(AssistantEvidenceText.CrossDevice, result.Violations[0].Detail);
    }

    // ──────────── 时间范围错误 ────────────

    public static IEnumerable<object[]> TimeRangeCases()
    {
        foreach (var (name, id) in Devices)
        {
            var ownOutput = id == "dA" ? 1201m : id == "dB" ? 902m : 603m;
            var ownOee = id == "dA" ? 85.1m : id == "dB" ? 72.2m : 60.3m;
            yield return [$"{name}昨天产量{ownOutput}件"];
            yield return [$"{name}前天产量{ownOutput}件"];
            yield return [$"{name}明天产量{ownOutput}件"];
            yield return [$"{name}昨天综合 OEE {ownOee}%"];
            yield return [$"{name}前天综合 OEE {ownOee}%"];
        }
    }

    [Theory]
    [MemberData(nameof(TimeRangeCases))]
    public void WrongTimeRange_IsDetected(string answer)
    {
        var result = Check(answer);
        Assert.False(result.IsValid, $"应识别时间范围错误：{answer}");
        Assert.Contains(result.Violations, v => v.Kind == AssistantViolationKind.TimeRange);
    }

    // ──────────── 单位错误 ────────────

    public static IEnumerable<object[]> UnitMismatchCases()
    {
        // 每例：指标与数值都正确属于该设备，只把单位写错
        yield return ["设备A今天产量1201%"];
        yield return ["设备A今天综合 OEE 85.1件"];
        yield return ["设备A今天运行8.1分钟"];
        yield return ["设备A今天报警时长0.1件"];
        yield return ["设备B今天产量902%"];
        yield return ["设备B今天综合 OEE 72.2件"];
        yield return ["设备C今天目标产能203%"];
        yield return ["设备C今天良品率90.3件"];
        yield return ["设备A今天停机0.5件"];
        yield return ["设备A今天性能率90.1小时"];
        yield return ["设备B今天开动率94.6件"];
        yield return ["设备C今天不良60小时"];
    }

    [Theory]
    [MemberData(nameof(UnitMismatchCases))]
    public void WrongUnit_IsDetected(string answer)
    {
        var result = Check(answer);
        Assert.False(result.IsValid, $"应识别单位错误：{answer}");
        Assert.Contains(result.Violations, v => v.Kind == AssistantViolationKind.UnitMismatch);
    }

    // ──────────── 虚构数值 ────────────

    [Theory]
    [InlineData("设备A今天产量9999件")]
    [InlineData("设备A今天综合 OEE 99.9%")]
    [InlineData("设备B今天产量12345件")]
    [InlineData("设备B今天良品率11.1%")]
    [InlineData("设备C今天停机888.8小时")]
    [InlineData("设备C今天合格77777件")]
    [InlineData("全厂今天产量888888件")]
    [InlineData("设备A今天不良42件")]
    public void FabricatedNumber_IsRejected(string answer)
    {
        var result = Check(answer);
        Assert.False(result.IsValid, $"应拒绝虚构数值：{answer}");
        Assert.Contains(result.Violations, v => v.Kind == AssistantViolationKind.Fabricated);
    }

    // ──────────── 无数据禁止虚构 ────────────

    [Theory]
    [InlineData("设备A今天产量1200件")]
    [InlineData("设备A今天 OEE 为85%")]
    [InlineData("今天生产了900件")]
    [InlineData("综合 OEE 72%")]
    [InlineData("下降了12.3个百分点")]
    public void NoEvidence_ForbidsAnyBusinessNumber(string answer)
    {
        var result = AssistantAnswerValidator.Validate(answer, new AssistantEvidenceStore(), Now);
        Assert.False(result.IsValid);
        Assert.Contains(result.Violations, v => v.Kind == AssistantViolationKind.NoData);
    }

    [Fact]
    public void NoEvidence_AllowsTextOnlyAnswer()
    {
        var result = AssistantAnswerValidator.Validate("这段时间没有查到数据。", new AssistantEvidenceStore(), Now);
        Assert.True(result.IsValid);
    }

    // ──────────── 派生指标全部由 C# 计算 ────────────

    private static AssistantEvidence Get(AssistantEvidenceStore store, string deviceId, string metric, DateTime? from = null, string? source = null)
        => store.All.First(item => item.DeviceId == deviceId && item.Metric == metric
            && (from == null || item.From == from.Value)
            && (source == null || item.Source == source));

    private static readonly (string Label, string Metric, decimal Expected, string Unit, string CaseId)[] CalculatorCases =
    [
        ("环比-产量差值", AssistantMetric.PeriodOverPeriod, 201m, AssistantUnit.Piece, "POD_Delta"),
        ("环比-百分比变化", AssistantMetric.PercentChange, 20.1m, AssistantUnit.Percent, "POD_Pct"),
        ("同比-百分比变化", AssistantMetric.YearOverYear, 50.1m, AssistantUnit.Percent, "YOY"),
        ("百分比变化", AssistantMetric.PercentChange, 20.1m, AssistantUnit.Percent, "PctChange"),
        ("百分点变化-OEE", AssistantMetric.PercentagePointChange, 0.5m, AssistantUnit.PercentagePoint, "PPChange"),
        ("OEE损失-总计", AssistantMetric.OeeLoss, 14.9m, AssistantUnit.PercentagePoint, "OeeLossTotal"),
        ("OEE损失-良品", AssistantMetric.OeeLoss, 3.5m, AssistantUnit.PercentagePoint, "OeeLossQuality"),
        ("OEE损失-性能", AssistantMetric.OeeLoss, 9.4m, AssistantUnit.PercentagePoint, "OeeLossPerformance"),
        ("OEE损失-开动", AssistantMetric.OeeLoss, 1.5m, AssistantUnit.PercentagePoint, "OeeLossAvailability"),
        ("产能损失", AssistantMetric.CapacityLoss, 427m, AssistantUnit.Piece, "CapacityLoss"),
        ("平均故障时间MTBF", AssistantMetric.Mtbf, 2.7m, AssistantUnit.Hour, "Mtbf"),
        ("平均修复时间MTTR", AssistantMetric.Mttr, 10.0m, AssistantUnit.Minute, "Mttr"),
        ("排名-降序第1", AssistantMetric.Rank, 1m, AssistantUnit.Rank, "RankDesc1"),
        ("排名-降序第3", AssistantMetric.Rank, 3m, AssistantUnit.Rank, "RankDesc3"),
        ("排名-升序第1", AssistantMetric.Rank, 1m, AssistantUnit.Rank, "RankAsc1"),
        ("趋势变化", AssistantMetric.Trend, 201m, AssistantUnit.Piece, "Trend"),
        ("班次对比-差值", AssistantMetric.ShiftComparison, 200m, AssistantUnit.Piece, "ShiftDelta"),
        ("班次对比-百分比", AssistantMetric.PercentChange, 40.0m, AssistantUnit.Percent, "ShiftPct"),
    ];

    public static IEnumerable<object[]> CalculatorCaseRows()
        => CalculatorCases.Select(c => new object[] { c.Label, c.Metric, c.Expected, c.Unit, c.CaseId });

    private static AssistantEvidence Compute(string caseId, AssistantEvidenceStore s)
    {
        var calc = new AssistantMetricCalculator(s, Now);
        AssistantEvidence Q(string d, string m, DateTime? f = null, string? src = null) => Get(s, d, m, f, src);
        var outputs = new[] { Q("dA", AssistantMetric.Output), Q("dB", AssistantMetric.Output), Q("dC", AssistantMetric.Output) };
        IReadOnlyList<AssistantEvidence> OeeLoss() => calc.OeeLoss(Q("dA", AssistantMetric.QualityRate), Q("dA", AssistantMetric.PerformanceRate), Q("dA", AssistantMetric.AvailabilityRate), From, To);
        return caseId switch
        {
            "POD_Delta" => calc.PeriodOverPeriod(Q("dA", AssistantMetric.Output), Q("dA", AssistantMetric.Output, YesterdayFrom)).Single(e => e.Metric == AssistantMetric.PeriodOverPeriod),
            "POD_Pct" => calc.PeriodOverPeriod(Q("dA", AssistantMetric.Output), Q("dA", AssistantMetric.Output, YesterdayFrom)).Single(e => e.Metric == AssistantMetric.PercentChange),
            "YOY" => calc.YearOverYear(Q("dA", AssistantMetric.Output), Q("dA", AssistantMetric.Output, LastYearFrom)).Single(),
            "PctChange" => calc.PercentChange(Q("dA", AssistantMetric.Output), Q("dA", AssistantMetric.Output, YesterdayFrom)).Single(),
            "PPChange" => calc.PercentagePointChange(Q("dA", AssistantMetric.Oee), Q("dA", AssistantMetric.Oee, YesterdayFrom)),
            "OeeLossTotal" => OeeLoss().Single(e => e.Source.Contains("total")),
            "OeeLossQuality" => OeeLoss().Single(e => e.Source.Contains("quality")),
            "OeeLossPerformance" => OeeLoss().Single(e => e.Source.Contains("performance")),
            "OeeLossAvailability" => OeeLoss().Single(e => e.Source.Contains("availability")),
            "CapacityLoss" => calc.CapacityLoss("dA", 201m, 8.1m, Q("dA", AssistantMetric.Output), From, To)!,
            "Mtbf" => calc.Mtbf("dA", 8.1m, 3, From, To)!,
            "Mttr" => calc.Mttr("dA", 30m, 3, From, To)!,
            "RankDesc1" => calc.Rank(outputs).Single(e => e.DeviceId == "dA"),
            "RankDesc3" => calc.Rank(outputs).Single(e => e.DeviceId == "dC"),
            "RankAsc1" => calc.Rank(outputs, descending: false).Single(e => e.DeviceId == "dC"),
            "Trend" => calc.Trend([Q("dA", AssistantMetric.Output, YesterdayFrom), Q("dA", AssistantMetric.Output)])!,
            "ShiftDelta" => calc.ShiftComparison(Q("dA", AssistantMetric.Output, From, "shift_a"), Q("dA", AssistantMetric.Output, From.AddHours(8), "shift_b")).Single(e => e.Metric == AssistantMetric.ShiftComparison),
            "ShiftPct" => calc.ShiftComparison(Q("dA", AssistantMetric.Output, From, "shift_a"), Q("dA", AssistantMetric.Output, From.AddHours(8), "shift_b")).Single(e => e.Metric == AssistantMetric.PercentChange),
            _ => throw new ArgumentOutOfRangeException(nameof(caseId)),
        };
    }

    [Theory]
    [MemberData(nameof(CalculatorCaseRows))]
    public void DerivedMetrics_AreComputedByCSharp(
        string label, string metric, decimal expected, string unit, string caseId)
    {
        var store = BuildStore();
        var evidence = Compute(caseId, store);
        Assert.Equal(metric, evidence.Metric);
        Assert.Equal(unit, evidence.Unit);
        Assert.Equal(expected, evidence.Value);
        Assert.StartsWith("calc:", evidence.Source, StringComparison.Ordinal);
        Assert.True(AssistantEvidenceVocabulary.DerivedMetrics.Contains(evidence.Metric));
        Assert.Equal(Now, evidence.CollectedAt);
        _ = label;
    }

    [Theory]
    [InlineData("设备A今天OEE下降了12.3个百分点")]
    [InlineData("设备A今天产量环比增长201件")]
    [InlineData("设备A今天产量同比增长50.1%")]
    [InlineData("设备A今天产能损失427件")]
    [InlineData("设备A今天排名1名")]
    [InlineData("设备A今天平均故障时间2.7小时")]
    [InlineData("设备A今天趋势变化201件")]
    public void UngroundedDerivedMetric_IsRejected(string answer)
    {
        var result = Check(answer);
        Assert.False(result.IsValid, $"未经 C# 计算的派生指标应拒绝：{answer}");
        Assert.Contains(result.Violations, v => v.Kind == AssistantViolationKind.UngroundedDerived);
    }

    [Theory]
    [InlineData("设备A今天OEE下降了0.5个百分点")]
    [InlineData("设备A今天产量环比增长201件")]
    public void GroundedDerivedMetric_Passes(string answer)
    {
        var store = BuildStore();
        var calc = new AssistantMetricCalculator(store, Now);
        var aToday = Get(store, "dA", AssistantMetric.Output);
        var aYesterday = Get(store, "dA", AssistantMetric.Output, YesterdayFrom);
        calc.PeriodOverPeriod(aToday, aYesterday);
        calc.PercentagePointChange(Get(store, "dA", AssistantMetric.Oee), Get(store, "dA", AssistantMetric.Oee, YesterdayFrom));

        var result = AssistantAnswerValidator.Validate(answer, store, Now);
        Assert.True(result.IsValid, $"已由 C# 计算的派生指标应通过：{answer}；违规={string.Join(",", result.Violations.Select(v => v.Kind))}");
    }

    // ──────────── 图表数据与原始查询结果一致 ────────────

    [Theory]
    [InlineData("dA")]
    [InlineData("dB")]
    [InlineData("dC")]
    public void ChartData_ComesDirectlyFromEvidence(string deviceId)
    {
        var store = BuildStore();
        var series = store.All.Where(item => item.DeviceId == deviceId && item.Metric == AssistantMetric.Output)
            .OrderBy(item => item.From).ToList();
        var (labels, values) = AssistantEvidenceFormatter.FormatChart(series);
        Assert.Equal(series.Count, labels.Count);
        Assert.Equal(series.Count, values.Count);
        for (var i = 0; i < series.Count; i++)
        {
            Assert.Equal((double)series[i].Value, values[i], 6);
            Assert.Equal(series[i].From.ToString("HH:mm", CultureInfo.InvariantCulture), labels[i]);
        }
    }

    // ──────────── 关键指标支持查看数据来源 ────────────

    [Fact]
    public void Evidence_HasCompleteSourceAndValidatorTracksMatched()
    {
        var store = BuildStore();
        var result = Check("设备A今天产量1201件，综合 OEE 85.1%");
        Assert.True(result.IsValid);
        Assert.Equal(2, result.Matched.Count);
        foreach (var item in result.Matched)
        {
            Assert.False(string.IsNullOrWhiteSpace(item.EvidenceId));
            Assert.Equal("dA", item.DeviceId);
            Assert.Equal(From, item.From);
            Assert.Equal(To, item.To);
            Assert.Equal(AssistantEvidenceText.SourceOee, item.Source);
            Assert.Equal(Now, item.CollectedAt);
        }

        var source = AssistantEvidenceFormatter.FormatSource(result.Matched);
        Assert.Contains(AssistantEvidenceText.SourcePrefix, source, StringComparison.Ordinal);
        Assert.Contains(AssistantEvidenceText.SourceOee, source, StringComparison.Ordinal);
        Assert.Contains(AssistantEvidenceText.ViewRaw, AssistantEvidenceFormatter.FormatActions(), StringComparison.Ordinal);
    }

    [Fact]
    public void FactsListing_ContainsEveryEvidenceIdAndMetric()
    {
        var store = BuildStore();
        var facts = AssistantEvidenceFormatter.FormatFacts(store);
        foreach (var item in store.All)
        {
            Assert.Contains(item.EvidenceId, facts, StringComparison.Ordinal);
            Assert.Contains(item.Metric, facts, StringComparison.Ordinal);
        }
    }

    // ──────────── 证据库反查与设备登记 ────────────

    [Theory]
    [InlineData("设备A", "dA")]
    [InlineData("设备B", "dB")]
    [InlineData("设备C", "dC")]
    public void Store_ResolvesRegisteredDevice(string name, string expectedId)
    {
        Assert.Equal(expectedId, BuildStore().ResolveDevice(name));
    }

    [Fact]
    public void Store_AutoNumbersEvidenceIds()
    {
        var store = new AssistantEvidenceStore();
        var ids = Enumerable.Range(0, 5).Select(_ => store.Add(new AssistantEvidence("", "dA", AssistantMetric.Output, 1m, AssistantUnit.Piece, From, To, "s", Now)).EvidenceId).ToList();
        Assert.Equal(["E0001", "E0002", "E0003", "E0004", "E0005"], ids);
    }

    [Fact]
    public void VerifiedAnswer_ReplacesFabricatedNumbersWithEvidence()
    {
        var store = BuildStore();
        var verdict = AssistantAnswerValidator.Validate("设备A今天产量9999件", store, Now);
        Assert.False(verdict.IsValid);
        var text = AssistantEvidenceFormatter.FormatVerifiedAnswer(verdict, store);
        Assert.Contains(AssistantEvidenceText.ViolationPrefix, text, StringComparison.Ordinal);
        Assert.DoesNotContain("9999", text, StringComparison.Ordinal);
        Assert.Contains(AssistantEvidenceText.ViewRaw, text, StringComparison.Ordinal);
    }
}
