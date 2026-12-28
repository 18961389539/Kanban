using Kanban.Collector.Core.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Kanban.Collector.Services;

/// <summary>
/// 采集服务进程的整目录定时快照宿主：把 <see cref="ConfigBackupService"/> 挂到通用主机生命周期，
/// 启动时开始定时快照，停机时优雅停止。
/// </summary>
public sealed class ConfigBackupHostedService(
    ConfigBackupService backupService,
    ILogger<ConfigBackupHostedService> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            backupService.Start();
            logger.LogInformation("整目录定时快照服务已启动（间隔 {Interval} 分钟）", ConfigBackupService.ResolveIntervalMinutes());
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "启动整目录定时快照服务失败（不影响采集）");
        }
        return Task.CompletedTask;
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await backupService.StopAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "停止整目录定时快照服务失败");
        }
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }
}
