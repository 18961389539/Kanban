using Kanban.Analysis;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using MainAPP.Resources;
using MainAPP.Services;
using Xunit;

namespace MainAPP.Tests.Unit;

/// <summary>质量模块 CSV 导出（表头本地化 + 字段转义 + 多表结构）。</summary>
[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class QualityCsvExportTests
{
    [Fact]
    public void BuildInspectionsCsv_IncludesHeaderSamplingFieldsAndEscapedRemark()
    {
        var dto = new QualityInspectionDto
        {
            InspectionNo = "QI-20260301-001",
            Type = QualityInspectionType.FQC,
            DeviceName = "装配线1号",
            ProductCode = "P-100",
            BatchNo = "B-001",
            Sn = "SN-1",
            Inspector = "tester",
            SampleSize = 3,
            LotSize = 500,
            Aql = 1.0,
            AcceptanceNumber = 3,
            RejectionNumber = 4,
            Result = QualityInspectionResult.Fail,
            Status = QualityInspectionStatus.Open,
            Remark = "含,逗号\"引号",
            CreatedAt = new DateTime(2026, 3, 1, 8, 30, 0),
            Items =
            [
                new QualityInspectionItemDto { ItemName = "外径", Result = QualityInspectionResult.Pass },
                new QualityInspectionItemDto { ItemName = "长度", Result = QualityInspectionResult.Fail },
            ],
        };

        var csv = QualityCsvExport.BuildInspectionsCsv([dto]);
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        Assert.Equal(2, lines.Length);
        Assert.StartsWith(Strings.Qm_InspectionNo, lines[0]);
        Assert.Contains(Strings.Qm_LotSize, lines[0]);
        Assert.Contains(Strings.Qm_Aql, lines[0]);
        Assert.Contains(Strings.Qm_ClosedAt, lines[0]);
        Assert.Contains("QI-20260301-001", lines[1]);
        Assert.Contains("500", lines[1]);
        Assert.Contains("长度", lines[1]);
        Assert.Contains(CsvUtil.Escape(dto.Remark!), lines[1]);
        Assert.Contains("2026-03-01 08:30:00", lines[1]);
    }

    [Fact]
    public void BuildNonconformancesCsv_IncludesSourceInspectionAndItemName()
    {
        var dto = new NonconformanceDto
        {
            NcrNo = "NCR-20260301-001",
            InspectionId = 42,
            ItemName = "长度",
            DeviceName = "装配线1号",
            DefectName = "长度超差",
            Severity = NonconformanceSeverity.Major,
            Qty = 2,
            Disposition = NonconformanceDisposition.Rework,
            Status = NonconformanceStatus.InProgress,
            Owner = "张三",
            RootCause = "刀具磨损",
            Action = "更换刀具",
            CreatedBy = "tester",
            CreatedAt = new DateTime(2026, 3, 1, 9, 0, 0),
        };

        var csv = QualityCsvExport.BuildNonconformancesCsv([dto]);
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        Assert.Equal(2, lines.Length);
        Assert.Contains(Strings.Qm_InspectionRef, lines[0]);
        Assert.Contains(Strings.Qm_ItemName, lines[0]);
        Assert.Contains("NCR-20260301-001", lines[1]);
        Assert.Contains("42", lines[1]);
        Assert.Contains("长度", lines[1]);
        Assert.Contains("长度超差", lines[1]);
    }

    [Fact]
    public void BuildCapabilitiesCsv_FormatsNumbersAndEscapes()
    {
        var rows = new[]
        {
            new QualityCapabilityRowDto
            {
                DeviceName = "装配线1号",
                ItemName = "外径",
                Unit = "mm",
                LowerLimit = 9.8,
                UpperLimit = 10.2,
                SampleCount = 30,
                Mean = 10.0,
                StdDev = 0.05,
                Cp = 1.5,
                Cpk = 1.4,
                OutOfSpecCount = 1,
                EstimatedPpm = 250_000,
            },
        };

        var csv = QualityCsvExport.BuildCapabilitiesCsv(rows);
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        Assert.Equal(2, lines.Length);
        Assert.StartsWith(Strings.Lbl_Device, lines[0]);
        Assert.Contains("装配线1号", lines[1]);
        Assert.Contains("1.50", lines[1]);
        Assert.Contains("1.40", lines[1]);
        Assert.Contains("250000", lines[1]);
    }

    [Fact]
    public void Builders_EmptyCollection_ReturnHeaderOnly()
    {
        foreach (var csv in new[]
                 {
                     QualityCsvExport.BuildInspectionsCsv(Array.Empty<QualityInspectionDto>()),
                     QualityCsvExport.BuildNonconformancesCsv(Array.Empty<NonconformanceDto>()),
                     QualityCsvExport.BuildCapabilitiesCsv(Array.Empty<QualityCapabilityRowDto>()),
                 })
        {
            var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Assert.Single(lines);
            Assert.Contains(",", lines[0]);
        }
    }
}
