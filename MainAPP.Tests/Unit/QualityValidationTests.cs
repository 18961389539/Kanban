using Kanban.Collector.Core.Services;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using Xunit;

namespace MainAPP.Tests.Unit;

/// <summary>检验单录入校验单源规则（服务端仓储与 WPF 对话框共用口径）。</summary>
[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class QualityValidationTests
{
    private static QualityInspectionDto Valid() => new()
    {
        DeviceId = "dev-1",
        Type = QualityInspectionType.IPQC,
        SampleSize = 2,
        LotSize = 100,
        Aql = 1.0,
        AcceptanceNumber = 2,
        RejectionNumber = 3,
        Items =
        [
            new QualityInspectionItemDto
            {
                ItemName = "外径",
                Unit = "mm",
                Nominal = 10.0,
                LowerLimit = 9.8,
                UpperLimit = 10.2,
                Measurements = [10.0, 10.1],
            },
        ],
    };

    [Fact]
    public void ValidateInspection_ValidDto_DoesNotThrow()
        => QualityValidation.ValidateInspection(Valid());

    [Fact]
    public void ValidateInspection_MissingDeviceId_Throws()
        => Assert.Throws<ArgumentException>(() =>
            QualityValidation.ValidateInspection(Valid() with { DeviceId = "  " }));

    [Theory]
    [InlineData(QualityInspectionType.FQC)]
    [InlineData(QualityInspectionType.OQC)]
    public void ValidateInspection_FqcOrOqcWithoutTraceability_Throws(QualityInspectionType type)
    {
        var dto = Valid() with { Type = type, BatchNo = null, Sn = null };
        Assert.Throws<ArgumentException>(() => QualityValidation.ValidateInspection(dto));

        // 只填批次号或 SN 之一即可
        QualityValidation.ValidateInspection(dto with { BatchNo = "B-1" });
        QualityValidation.ValidateInspection(dto with { Sn = "SN-1" });
    }

    [Fact]
    public void ValidateInspection_InvalidLimitsAndNominal_Throw()
    {
        var lslGreater = Valid();
        lslGreater.Items[0] = lslGreater.Items[0] with { LowerLimit = 10.2, UpperLimit = 9.8 };
        Assert.Throws<ArgumentException>(() => QualityValidation.ValidateInspection(lslGreater));

        var equal = Valid();
        equal.Items[0] = equal.Items[0] with { LowerLimit = 10.0, UpperLimit = 10.0 };
        Assert.Throws<ArgumentException>(() => QualityValidation.ValidateInspection(equal));

        var nominalBelow = Valid();
        nominalBelow.Items[0] = nominalBelow.Items[0] with { Nominal = 9.0 };
        Assert.Throws<ArgumentException>(() => QualityValidation.ValidateInspection(nominalBelow));

        var nominalAbove = Valid();
        nominalAbove.Items[0] = nominalAbove.Items[0] with { Nominal = 11.0 };
        Assert.Throws<ArgumentException>(() => QualityValidation.ValidateInspection(nominalAbove));

        var nonFinite = Valid();
        nonFinite.Items[0] = nonFinite.Items[0] with { Nominal = double.NaN };
        Assert.Throws<ArgumentException>(() => QualityValidation.ValidateInspection(nonFinite));
    }

    [Fact]
    public void ValidateInspection_SampleSizeAndSamplingFields_ThrowOnInconsistency()
    {
        Assert.Throws<ArgumentException>(() =>
            QualityValidation.ValidateInspection(Valid() with { SampleSize = 1 })); // 小于测量次数 2
        Assert.Throws<ArgumentException>(() =>
            QualityValidation.ValidateInspection(Valid() with { SampleSize = 200, LotSize = 100 })); // 大于批量
        Assert.Throws<ArgumentException>(() =>
            QualityValidation.ValidateInspection(Valid() with { SampleSize = -1 }));
        Assert.Throws<ArgumentException>(() =>
            QualityValidation.ValidateInspection(Valid() with { LotSize = 0 }));
        Assert.Throws<ArgumentException>(() =>
            QualityValidation.ValidateInspection(Valid() with { Aql = 0 }));
        Assert.Throws<ArgumentException>(() =>
            QualityValidation.ValidateInspection(Valid() with { Aql = 100 }));
        Assert.Throws<ArgumentException>(() =>
            QualityValidation.ValidateInspection(Valid() with { RejectionNumber = 5 })); // Re != Ac + 1
        Assert.Throws<ArgumentException>(() =>
            QualityValidation.ValidateInspection(Valid() with { AcceptanceNumber = -1 }));
    }

    [Fact]
    public void ValidateInspection_ItemAndMeasurementLimits_Throw()
    {
        var tooManyItems = Valid();
        tooManyItems = tooManyItems with
        {
            SampleSize = 1,
            Items = Enumerable.Range(0, QualityValidation.MaxItems + 1)
                .Select(i => new QualityInspectionItemDto
                {
                    ItemName = $"I{i}",
                    LowerLimit = 0,
                    UpperLimit = 10,
                    Nominal = 5,
                    Measurements = [5],
                })
                .ToList(),
        };
        Assert.Throws<ArgumentException>(() => QualityValidation.ValidateInspection(tooManyItems));

        var tooManyMeasurements = Valid();
        tooManyMeasurements.Items[0] = tooManyMeasurements.Items[0] with
        {
            Measurements = Enumerable.Repeat(10.0, QualityValidation.MaxMeasurementsPerItem + 1).ToList(),
        };
        Assert.Throws<ArgumentException>(() => QualityValidation.ValidateInspection(tooManyMeasurements));
    }
}
