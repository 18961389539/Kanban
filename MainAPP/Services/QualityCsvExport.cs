using System.Globalization;
using System.Text;
using Kanban.Analysis;
using Kanban.Contracts.Dtos;
using MainAPP.Resources;
using MainAPP.ViewModels;

namespace MainAPP.Services;

/// <summary>
/// 质量模块 CSV 导出（纯函数构建，UTF-8 BOM 写出由调用方负责）：
/// 检验单 / 不良处置单 / 过程能力三张表，表头走本地化资源。
/// </summary>
public static class QualityCsvExport
{
    private const string TimeFormat = "yyyy-MM-dd HH:mm:ss";

    public static string BuildInspectionsCsv(IEnumerable<QualityInspectionDto> inspections)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",",
            Escape(Strings.Qm_InspectionNo), Escape(Strings.Qm_Type), Escape(Strings.Lbl_Device), Escape(Strings.Qm_Product),
            Escape(Strings.Qm_Batch), Escape(Strings.Qm_Sn), Escape(Strings.Qm_Inspector), Escape(Strings.Qm_SampleSize),
            Escape(Strings.Qm_LotSize), Escape(Strings.Qm_Aql), Escape(Strings.Qm_Ac), Escape(Strings.Qm_Re),
            Escape(Strings.Qm_Result), Escape(Strings.Qm_Status), Escape(Strings.Lbl_Remark),
            Escape(Strings.Qm_ItemName), Escape(Strings.Qm_CreatedAt), Escape(Strings.Qm_ClosedAt)));
        foreach (var row in inspections)
        {
            var failedItems = string.Join("; ",
                row.Items.Where(item => item.Result == Kanban.Contracts.Enums.QualityInspectionResult.Fail)
                    .Select(item => item.ItemName));
            sb.AppendLine(string.Join(",",
                Escape(row.InspectionNo),
                Escape(QualityDisplay.TypeText(row.Type)),
                Escape(row.DeviceName),
                Escape(row.ProductCode),
                Escape(row.BatchNo ?? ""),
                Escape(row.Sn ?? ""),
                Escape(row.Inspector),
                row.SampleSize.ToString(CultureInfo.InvariantCulture),
                FormatInt(row.LotSize),
                FormatDouble(row.Aql, "0.###"),
                FormatInt(row.AcceptanceNumber),
                FormatInt(row.RejectionNumber),
                Escape(QualityDisplay.ResultText(row.Result)),
                Escape(QualityDisplay.InspectionStatusText(row.Status)),
                Escape(row.Remark ?? ""),
                Escape(failedItems),
                FormatDate(row.CreatedAt),
                FormatDate(row.ClosedAt)));
        }
        return sb.ToString();
    }

    public static string BuildNonconformancesCsv(IEnumerable<NonconformanceDto> ncrs)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",",
            Escape(Strings.Qm_NcrNo), Escape(Strings.Qm_InspectionRef), Escape(Strings.Qm_ItemName), Escape(Strings.Lbl_Device),
            Escape(Strings.Qm_Batch), Escape(Strings.Qm_Sn), Escape(Strings.Qm_Product), Escape(Strings.Qm_Defect), Escape(Strings.Qm_Description),
            Escape(Strings.Qm_Severity), Escape(Strings.Qm_Qty), Escape(Strings.Qm_Disposition), Escape(Strings.Qm_Status),
            Escape(Strings.Qm_Owner), Escape(Strings.Qm_RootCause), Escape(Strings.Qm_Action), Escape(Strings.Qm_CreatedBy),
            Escape(Strings.Qm_CreatedAt), Escape(Strings.Qm_ClosedAt)));
        foreach (var row in ncrs)
        {
            sb.AppendLine(string.Join(",",
                Escape(row.NcrNo),
                row.InspectionId?.ToString(CultureInfo.InvariantCulture) ?? "",
                Escape(row.ItemName ?? ""),
                Escape(row.DeviceName),
                Escape(row.BatchNo ?? ""),
                Escape(row.Sn ?? ""),
                Escape(row.ProductCode ?? ""),
                Escape(row.DefectName),
                Escape(row.Description ?? ""),
                Escape(QualityDisplay.SeverityText(row.Severity)),
                row.Qty.ToString(CultureInfo.InvariantCulture),
                Escape(QualityDisplay.DispositionText(row.Disposition)),
                Escape(QualityDisplay.NcrStatusText(row.Status)),
                Escape(row.Owner ?? ""),
                Escape(row.RootCause ?? ""),
                Escape(row.Action ?? ""),
                Escape(row.CreatedBy ?? ""),
                FormatDate(row.CreatedAt),
                FormatDate(row.ClosedAt)));
        }
        return sb.ToString();
    }

    public static string BuildCapabilitiesCsv(IEnumerable<QualityCapabilityRowDto> capabilities)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",",
            Escape(Strings.Lbl_Device), Escape(Strings.Qm_ItemName), Escape(Strings.Qm_Unit), Escape(Strings.Qm_LowerLimit), Escape(Strings.Qm_UpperLimit),
            Escape(Strings.Qm_Cap_Samples), Escape(Strings.Qm_Cap_Mean), Escape(Strings.Qm_Cap_StdDev),
            Escape(Strings.Qm_Cap_Cp), Escape(Strings.Qm_Cap_Cpk), Escape(Strings.Qm_Cap_Oos), Escape(Strings.Qm_Cap_Ppm)));
        foreach (var row in capabilities)
        {
            sb.AppendLine(string.Join(",",
                Escape(row.DeviceName),
                Escape(row.ItemName),
                Escape(row.Unit),
                FormatDouble(row.LowerLimit, "0.####"),
                FormatDouble(row.UpperLimit, "0.####"),
                row.SampleCount.ToString(CultureInfo.InvariantCulture),
                row.Mean.ToString("0.####", CultureInfo.InvariantCulture),
                row.StdDev.ToString("0.####", CultureInfo.InvariantCulture),
                FormatDouble(row.Cp, "0.00"),
                FormatDouble(row.Cpk, "0.00"),
                row.OutOfSpecCount.ToString(CultureInfo.InvariantCulture),
                row.EstimatedPpm.ToString(CultureInfo.InvariantCulture)));
        }
        return sb.ToString();
    }

    private static string Escape(string? value) => CsvUtil.Escape(value ?? "");

    private static string FormatDate(DateTime? value)
        => value?.ToString(TimeFormat, CultureInfo.InvariantCulture) ?? "";

    private static string FormatInt(int? value)
        => value?.ToString(CultureInfo.InvariantCulture) ?? "";

    private static string FormatDouble(double? value, string format)
        => value?.ToString(format, CultureInfo.InvariantCulture) ?? "";
}
