using InfraMonitorApi.Configuration;
using InfraMonitorApi.Services;
using Microsoft.Extensions.Options;

namespace InfraMonitorApi.Workers;

public sealed class TargetMonitorWorker(
    IServiceScopeFactory scopeFactory,
    IOptionsMonitor<MonitorOptions> optionsMonitor,
    ILogger<TargetMonitorWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var options = optionsMonitor.CurrentValue;
        var interval = TimeSpan.FromMinutes(Math.Max(1, options.IntervalMinutes));

        logger.LogInformation(
            "TargetMonitorWorker started. Sweep interval: {IntervalMinutes} minute(s).",
            interval.TotalMinutes);

        if (options.RunImmediatelyOnStartup)
        {
            // Small delay so the web host finishes starting before the first sweep
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                await RunSafeSweepAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }

        using var timer = new PeriodicTimer(interval);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    break;
                }

                await RunSafeSweepAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled error inside TargetMonitorWorker loop.");
            }
        }

        logger.LogInformation("TargetMonitorWorker stopped.");
    }

    private async Task RunSafeSweepAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var monitorService = scope.ServiceProvider.GetRequiredService<ITargetMonitorService>();
            await monitorService.RunSweepAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Monitoring sweep failed.");
        }
    }
}
