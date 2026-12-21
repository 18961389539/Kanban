using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;

namespace Kanban.Collector.Core.Services;

/// <summary>
/// 质量检验单录入规则（单源）：服务端仓储与 WPF 对话框共用同一组限制，
/// 避免「界面能录入、服务端能落库」的脏数据进入质量库。
/// </summary>
public static class QualityValidation
{
    public const int MaxItems = 100;
    public const int MaxMeasurementsPerItem = 1000;
    public const int MaxSampleSize = 100000;
    public const int MaxLotSize = 100_000_000;

    /// <summary>
    /// 服务端硬校验：设备、FQC/OQC 追溯信息、检验项/测量值数量上限、规格限顺序、名义值范围、样本数一致性。
    /// 校验失败抛出 <see cref="ArgumentException"/>（消息为英文，供日志/接口错误透传）。
    /// </summary>
    public static void ValidateInspection(QualityInspectionDto inspection)
    {
        ArgumentNullException.ThrowIfNull(inspection);
        if (string.IsNullOrWhiteSpace(inspection.DeviceId))
            throw new ArgumentException("DeviceId is required.", nameof(inspection));

        // FQC/OQC 必须可追溯到批次或单件 SN（至少其一）。
        if (inspection.Type is QualityInspectionType.FQC or QualityInspectionType.OQC
            && string.IsNullOrWhiteSpace(inspection.BatchNo)
            && string.IsNullOrWhiteSpace(inspection.Sn))
        {
            throw new ArgumentException(
                "FQC/OQC inspection requires BatchNo or Sn for traceability.", nameof(inspection));
        }

        if (inspection.SampleSize < 0)
            throw new ArgumentException("SampleSize cannot be negative.", nameof(inspection));
        if (inspection.SampleSize > MaxSampleSize)
            throw new ArgumentException($"SampleSize cannot exceed {MaxSampleSize}.", nameof(inspection));

        if (inspection.LotSize is <= 0)
            throw new ArgumentException("LotSize must be positive when provided.", nameof(inspection));
        if (inspection.LotSize is > MaxLotSize)
            throw new ArgumentException($"LotSize cannot exceed {MaxLotSize}.", nameof(inspection));
        if (inspection.Aql is { } aql && (!double.IsFinite(aql) || aql <= 0 || aql >= 100))
            throw new ArgumentException("Aql must be between 0 and 100 (percent).", nameof(inspection));
        if (inspection.AcceptanceNumber is < 0 || inspection.RejectionNumber is < 0)
            throw new ArgumentException("AcceptanceNumber/RejectionNumber cannot be negative.", nameof(inspection));
        if (inspection.AcceptanceNumber is { } ac && inspection.RejectionNumber is { } re && re != ac + 1)
            throw new ArgumentException("RejectionNumber must equal AcceptanceNumber + 1.", nameof(inspection));

        var effectiveItems = (inspection.Items ?? [])
            .Where(item => item is not null && !string.IsNullOrWhiteSpace(item.ItemName))
            .ToList();
        if (effectiveItems.Count > MaxItems)
            throw new ArgumentException($"Inspection cannot contain more than {MaxItems} items.", nameof(inspection));

        var maxMeasurements = 0;
        foreach (var item in effectiveItems)
        {
            if (item.LowerLimit is { } lsl && !double.IsFinite(lsl))
                throw new ArgumentException($"Item '{item.ItemName}' LowerLimit must be a finite number.", nameof(inspection));
            if (item.UpperLimit is { } usl && !double.IsFinite(usl))
                throw new ArgumentException($"Item '{item.ItemName}' UpperLimit must be a finite number.", nameof(inspection));
            if (item.Nominal is { } nominal && !double.IsFinite(nominal))
                throw new ArgumentException($"Item '{item.ItemName}' Nominal must be a finite number.", nameof(inspection));

            if (item.LowerLimit is { } lower && item.UpperLimit is { } upper && lower >= upper)
                throw new ArgumentException(
                    $"Item '{item.ItemName}' LowerLimit must be less than UpperLimit.", nameof(inspection));

            if (item.Nominal is { } nom)
            {
                if (item.LowerLimit is { } lo && nom < lo)
                    throw new ArgumentException(
                        $"Item '{item.ItemName}' Nominal must be within specification limits.", nameof(inspection));
                if (item.UpperLimit is { } up && nom > up)
                    throw new ArgumentException(
                        $"Item '{item.ItemName}' Nominal must be within specification limits.", nameof(inspection));
            }

            var count = (item.Measurements ?? []).Count(double.IsFinite);
            if (count > MaxMeasurementsPerItem)
                throw new ArgumentException(
                    $"Item '{item.ItemName}' cannot contain more than {MaxMeasurementsPerItem} measurements.",
                    nameof(inspection));
            if (count > maxMeasurements)
                maxMeasurements = count;
        }

        if (inspection.SampleSize > 0 && maxMeasurements > 0 && inspection.SampleSize < maxMeasurements)
            throw new ArgumentException(
                "SampleSize must be at least the number of measurements per item.", nameof(inspection));
        if (inspection.SampleSize > 0 && inspection.LotSize is { } lot && inspection.SampleSize > lot)
            throw new ArgumentException("SampleSize cannot exceed LotSize.", nameof(inspection));
    }
}
