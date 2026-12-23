using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using Kanban.Contracts.Metrics;
using LicenseManager.Models;
using LicenseManager.Services;
using MainAPP.Models;
using OfflineCause = Kanban.Contracts.Enums.OfflineCause;
using MainAPP.ViewModels;
using Microsoft.Extensions.Logging;

namespace MainAPP.Services;

/// <summary>按领域拆分：Text。</summary>
public sealed partial class AssistantFactSheet
{
    private static string StatusText(int word, OfflineCause cause = OfflineCause.None) => word switch
    {
        (int)DeviceStatus.Running => "运行",
        (int)DeviceStatus.Alarm => "报警",
        (int)DeviceStatus.Paused => "待机",
        _ => cause switch
        {
            OfflineCause.PlcReported => "离线(PLC)",
            OfflineCause.CommsLost => "离线(通讯中断)",
            OfflineCause.AcquisitionStopped => "离线(采集停止)",
            OfflineCause.GapFilled => "离线(采集空窗)",
            _ => "离线",
        },
    };

    private static decimal Round1(double value)
        => decimal.Round((decimal)value, 1, MidpointRounding.AwayFromZero);

    private static string Percent(double rate) => $"{rate * 100:0.0}%";

    private static string Hours(double seconds) => $"{seconds / 3600:0.0}";

    private static string DurationText(TimeSpan span)
        => span.TotalHours >= 1
            ? $"{span.TotalHours:0.0} 小时"
            : $"{Math.Max(1, (int)Math.Round(span.TotalMinutes))} 分钟";

    private static string Blank(string? text) => string.IsNullOrWhiteSpace(text) ? "未填" : text.Trim();
}
