using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using MainAPP.Resources;
using MainAPP.Views;
using Xunit;

namespace MainAPP.Tests.Unit;

/// <summary>
/// 质量相关对话框的可测逻辑：检验项行解析与校验、AQL 解析、NCR 关闭前置校验、SPC 判异文本构建。
/// 这些逻辑原先内嵌在 WPF 对话框代码后置中（零测试覆盖），改为 internal static 后直接覆盖。
/// </summary>
public sealed class QualityDialogLogicTests
{
    // ──────────── QualityItemRow.TryBuildDto ────────────

    [Fact]
    public void ItemRow_ValidInput_BuildsDtoWithParsedMeasurements()
    {
        var row = new QualityItemRow
        {
            ItemName = " 外径 ",
            Unit = " mm ",
            NominalText = "10",
            LowerLimitText = "9.8",
            UpperLimitText = "10.2",
            MeasurementsText = "10.0, 10.1；9.9 10.05\t9.95",
            RemarkText = " 复测 ",
        };

        var ok = row.TryBuildDto(out var dto, out var error);

        Assert.True(ok);
        Assert.Equal("", error);
        Assert.NotNull(dto);
        Assert.Equal("外径", dto!.ItemName);
        Assert.Equal("mm", dto.Unit);
        Assert.Equal(10, dto.Nominal);
        Assert.Equal(9.8, dto.LowerLimit);
        Assert.Equal(10.2, dto.UpperLimit);
        Assert.Equal([10.0, 10.1, 9.9, 10.05, 9.95], dto.Measurements);
        Assert.Equal("复测", dto.Remark);
    }

    [Fact]
    public void ItemRow_EmptyOptionalFields_BuildsDtoWithoutLimits()
    {
        var row = new QualityItemRow { ItemName = "外观", MeasurementsText = "1" };

        Assert.True(row.TryBuildDto(out var dto, out _));
        Assert.Null(dto!.Nominal);
        Assert.Null(dto.LowerLimit);
        Assert.Null(dto.UpperLimit);
        Assert.Null(dto.Remark);
        Assert.Equal([1.0], dto.Measurements);
    }

    [Fact]
    public void ItemRow_NonNumericText_ReportsFieldValueAsError()
    {
        var row = new QualityItemRow { ItemName = "A", NominalText = "abc" };
        Assert.False(row.TryBuildDto(out var dto, out var error));
        Assert.Null(dto);
        Assert.Equal("abc", error);

        var badMeasurement = new QualityItemRow { ItemName = "A", MeasurementsText = "1, x, 3" };
        Assert.False(badMeasurement.TryBuildDto(out _, out var measureError));
        Assert.Equal("x", measureError);
    }

    [Fact]
    public void ItemRow_LowerNotLessThanUpper_IsRejected()
    {
        var equal = new QualityItemRow { ItemName = "A", LowerLimitText = "10", UpperLimitText = "10" };
        Assert.False(equal.TryBuildDto(out _, out var equalError));
        Assert.Equal(Strings.Qm_ValidationLowerUpper, equalError);

        var inverted = new QualityItemRow { ItemName = "A", LowerLimitText = "12", UpperLimitText = "10" };
        Assert.False(inverted.TryBuildDto(out _, out var invertedError));
        Assert.Equal(Strings.Qm_ValidationLowerUpper, invertedError);
    }

    [Fact]
    public void ItemRow_NominalOutsideLimits_IsRejected()
    {
        var below = new QualityItemRow { ItemName = "A", NominalText = "9", LowerLimitText = "10", UpperLimitText = "12" };
        Assert.False(below.TryBuildDto(out _, out var belowError));
        Assert.Equal(Strings.Qm_ValidationNominalRange, belowError);

        var above = new QualityItemRow { ItemName = "A", NominalText = "13", LowerLimitText = "10", UpperLimitText = "12" };
        Assert.False(above.TryBuildDto(out _, out var aboveError));
        Assert.Equal(Strings.Qm_ValidationNominalRange, aboveError);

        // 恰在边界上允许
        var onBoundary = new QualityItemRow { ItemName = "A", NominalText = "10", LowerLimitText = "10", UpperLimitText = "12" };
        Assert.True(onBoundary.TryBuildDto(out _, out _));
    }

    [Fact]
    public void ItemRow_TooManyMeasurements_IsRejectedWithLocalizedMessage()
    {
        var count = Kanban.Collector.Core.Services.QualityValidation.MaxMeasurementsPerItem + 1;
        var row = new QualityItemRow
        {
            ItemName = "A",
            MeasurementsText = string.Join(",", Enumerable.Repeat("5", count)),
        };

        Assert.False(row.TryBuildDto(out _, out var error));
        Assert.Equal(
            string.Format(Strings.Qm_ValidationTooManyMeasurements, Kanban.Collector.Core.Services.QualityValidation.MaxMeasurementsPerItem),
            error);
    }

    [Fact]
    public void ItemRow_IsEmpty_OnlyTrueWhenAllFieldsBlank()
    {
        var empty = new QualityItemRow();
        Assert.True(empty.IsEmpty);

        empty.MeasurementsText = "5";
        Assert.False(empty.IsEmpty);
    }

    // ──────────── QualityInspectionDialog.TryParseAql ────────────

    [Theory]
    [InlineData("2.5", true, 2.5)]
    [InlineData(" 0.65 ", true, 0.65)]
    [InlineData("99.9", true, 99.9)]
    [InlineData("", true, null)]
    [InlineData("  ", true, null)]
    [InlineData("0", false, null)]
    [InlineData("100", false, null)]
    [InlineData("-1", false, null)]
    [InlineData("abc", false, null)]
    [InlineData("NaN", false, null)]
    [InlineData("Infinity", false, null)]
    public void Aql_Parse_ValidatesRange(string text, bool expectedOk, double? expectedValue)
    {
        var ok = QualityInspectionDialog.TryParseAql(text, out var value);
        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedValue, value);
    }

    // ──────────── NonconformanceDialog.IsCloseReady ────────────

    [Fact]
    public void NcrClose_Ready_RequiresDispositionOwnerRootCauseAndAction()
    {
        Assert.True(NonconformanceDialog.IsCloseReady(
            NonconformanceDisposition.Rework, "张三", "设备磨损", "更换夹具"));
        Assert.True(NonconformanceDialog.IsCloseReady(
            NonconformanceDisposition.Scrap, "李四", "来料不良", "报废处理"));

        // 处置待定不可关闭
        Assert.False(NonconformanceDialog.IsCloseReady(
            NonconformanceDisposition.Pending, "张三", "设备磨损", "更换夹具"));
        // 任一必填为空/空白不可关闭
        Assert.False(NonconformanceDialog.IsCloseReady(NonconformanceDisposition.Rework, null, "原因", "措施"));
        Assert.False(NonconformanceDialog.IsCloseReady(NonconformanceDisposition.Rework, "张三", " ", "措施"));
        Assert.False(NonconformanceDialog.IsCloseReady(NonconformanceDisposition.Rework, "张三", "原因", null));
    }

    // ──────────── SpcChartDialog.BuildViolationsText ────────────

    [Fact]
    public void SpcViolationsText_NoViolations_ReturnsLocalizedNone()
    {
        var data = new QualitySpcChartResponse();

        Assert.Equal(Strings.Qm_SpcNoViolations, SpcChartDialog.BuildViolationsText(data));
    }

    [Fact]
    public void SpcViolationsText_FormatsPointNumberRuleAndValue()
    {
        var data = new QualitySpcChartResponse
        {
            Points =
            [
                new QualitySpcPointDto { Index = 0, Value = 10.5 },
                new QualitySpcPointDto { Index = 2, Value = 12.25, IsOutOfControl = true },
            ],
            Violations =
            [
                new QualitySpcViolationDto { Rule = 1, Index = 0 },
                new QualitySpcViolationDto { Rule = 9, Index = 5 }, // 缺失点值 + 未知规则
            ],
        };

        var text = SpcChartDialog.BuildViolationsText(data);
        var lines = text.Split(Environment.NewLine);

        Assert.Equal(2, lines.Length);
        Assert.Equal(string.Format(Strings.Qm_SpcViolationFormat, 1, Strings.Qm_SpcRule1, "10.5"), lines[0]);
        Assert.Equal(string.Format(Strings.Qm_SpcViolationFormat, 6, "9", "—"), lines[1]);
    }
}
