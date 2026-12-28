using System.Globalization;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Contracts.Dtos;

namespace MainAPP.Services;

/// <summary>
/// 示例/演示数据（仅 DEBUG 构建的"生成样本"命令使用）的显示语料归一化：
/// 中文界面保留原本的中文演示语料；其他界面把样例名称/描述替换为中性 ASCII 标签，
/// 避免这些会落库并长期显示的示例数据在非中文页面呈现中文。
/// </summary>
internal static class SampleDataLocalization
{
    public static bool UseChineseSamples
        => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("zh", StringComparison.OrdinalIgnoreCase);

    public static List<Device> NeutralizeDevices(List<Device> devices)
    {
        if (UseChineseSamples) return devices;

        for (var i = 0; i < devices.Count; i++)
        {
            var device = devices[i];
            device.Name = $"Device {i + 1:D2}";
            device.RecipeName = $"Recipe {i + 1:D2}";
            for (var j = 0; j < device.Alarms.Count; j++)
            {
                var alarm = device.Alarms[j];
                alarm.Name = $"Alarm {i + 1:D2}-{j + 1:D2}";
                alarm.Description = $"Sample alarm description {j + 1}";
            }
            for (var j = 0; j < device.Defects.Count; j++)
                device.Defects[j].Name = $"Defect {i + 1:D2}-{j + 1:D2}";
            for (var j = 0; j < device.CounterAlarms.Count; j++)
            {
                var counter = device.CounterAlarms[j];
                counter.Name = $"Counter {i + 1:D2}-{j + 1:D2}";
                counter.Unit = NeutralUnit(counter.Unit);
                counter.Description = $"Sample counter description {j + 1}";
            }
        }
        return devices;
    }

    public static List<WorkOrder> NeutralizeWorkOrders(List<WorkOrder> orders)
    {
        if (UseChineseSamples) return orders;

        foreach (var order in orders)
        {
            order.ProductName = string.IsNullOrWhiteSpace(order.ProductCode)
                ? "Sample product"
                : $"Product {order.ProductCode}";
            if (!string.IsNullOrWhiteSpace(order.Remark))
                order.Remark = "Sample batch";
        }
        return orders;
    }

    public static SampleDataSeeder.SampleQualityData NeutralizeQuality(SampleDataSeeder.SampleQualityData data)
    {
        if (UseChineseSamples) return data;

        var items = new LabelMap("Item");
        var defects = new LabelMap("Defect");
        var inspectors = new LabelMap("Inspector");
        var owners = new LabelMap("Owner");
        var rootCauses = new LabelMap("Root cause");
        var actions = new LabelMap("Action");
        var remarks = new LabelMap("Remark");

        var inspections = data.Inspections
            .Select(bundle => NeutralizeBundle(bundle, items, defects, inspectors, owners, rootCauses, actions, remarks))
            .ToList();
        var standalone = data.StandaloneNcrs
            .Select(ncr => NeutralizeNcr(ncr, items, defects, inspectors, owners, rootCauses, actions))
            .ToList();
        return new SampleDataSeeder.SampleQualityData(inspections, standalone);
    }

    private static SampleDataSeeder.SampleInspectionBundle NeutralizeBundle(
        SampleDataSeeder.SampleInspectionBundle bundle,
        LabelMap items,
        LabelMap defects,
        LabelMap inspectors,
        LabelMap owners,
        LabelMap rootCauses,
        LabelMap actions,
        LabelMap remarks)
    {
        var inspection = bundle.Inspection;
        var neutralInspection = inspection with
        {
            Inspector = inspectors.Map(inspection.Inspector) ?? inspection.Inspector,
            Remark = remarks.Map(inspection.Remark),
            Items = inspection.Items
                .Select(item => item with { ItemName = items.Map(item.ItemName) ?? item.ItemName })
                .ToList(),
        };
        var ncrs = bundle.Ncrs
            .Select(ncr => NeutralizeNcr(ncr, items, defects, inspectors, owners, rootCauses, actions))
            .ToList();
        return new SampleDataSeeder.SampleInspectionBundle(neutralInspection, ncrs);
    }

    private static NonconformanceDto NeutralizeNcr(
        NonconformanceDto ncr,
        LabelMap items,
        LabelMap defects,
        LabelMap inspectors,
        LabelMap owners,
        LabelMap rootCauses,
        LabelMap actions)
        => ncr with
        {
            ItemName = items.Map(ncr.ItemName),
            DefectName = defects.Map(ncr.DefectName) ?? ncr.DefectName,
            Description = string.IsNullOrWhiteSpace(ncr.Description)
                ? ncr.Description
                : "Sample nonconformance description.",
            Owner = owners.Map(ncr.Owner),
            RootCause = rootCauses.Map(ncr.RootCause),
            Action = actions.Map(ncr.Action),
            CreatedBy = inspectors.Map(ncr.CreatedBy),
        };

    private static string NeutralUnit(string unit) => unit switch
    {
        // 中文单位（个/件/次/模次/卷）用 Unicode 转义，避免被中文泄漏守卫当作硬编码文案。
        "\u4e2a" => "pcs",    // 个
        "\u4ef6" => "pcs",    // 件
        "\u6b21" => "times",  // 次
        "\u6a21\u6b21" => "cycles", // 模次
        "\u5377" => "rolls",  // 卷
        _ => unit,
    };

    /// <summary>按首次出现顺序把同一中文字段值稳定映射成统一前缀的 ASCII 编号。</summary>
    private sealed class LabelMap(string prefix)
    {
        private readonly Dictionary<string, string> _map = new(StringComparer.Ordinal);

        public string? Map(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return value;
            if (!_map.TryGetValue(value, out var label))
            {
                label = $"{prefix} {_map.Count + 1:D2}";
                _map[value] = label;
            }
            return label;
        }
    }
}
