using System.Collections.Concurrent;
using InfraMonitorApi.Configuration;
using InfraMonitorApi.Data;
using InfraMonitorApi.Dtos;
using InfraMonitorApi.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace InfraMonitorApi.Services;

public sealed class TargetMonitorService(
    InfraMonitorDbContext dbContext,
    ITargetProbeService probeService,
    IOptionsMonitor<MonitorOptions> optionsMonitor,
    ILogger<TargetMonitorService> logger) : ITargetMonitorService
{
    public async Task<PingHistory> ProbeAndRecordTargetAsync(
        MonitorTarget target,
        CancellationToken cancellationToken = default)
    {
        var probe = await probeService.ProbeAsync(target.Url, cancellationToken);
        var entry = MapToEntity(target.Id, probe);

        dbContext.PingHistories.Add(entry);
        await dbContext.SaveChangesAsync(cancellationToken);

        return entry;
    }

    public async Task<SweepSummaryResponse> RunSweepAsync(CancellationToken cancellationToken = default)
    {
        var targets = await dbContext.MonitorTargets
            .AsNoTracking()
            .OrderBy(t => t.Id)
            .ToListAsync(cancellationToken);

        if (targets.Count == 0)
        {
            logger.LogDebug("Monitoring sweep skipped: no targets configured.");
            return new SweepSummaryResponse(0, 0, 0, DateTime.UtcNow);
        }

        var maxConcurrency = Math.Clamp(optionsMonitor.CurrentValue.MaxConcurrency, 1, 32);
        var results = new ConcurrentBag<PingHistory>();

        await Parallel.ForEachAsync(
            targets,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = maxConcurrency,
                CancellationToken = cancellationToken
            },
            async (target, ct) =>
            {
                var probe = await probeService.ProbeAsync(target.Url, ct);
                results.Add(MapToEntity(target.Id, probe));
            });

        var records = results.ToList();
        dbContext.PingHistories.AddRange(records);
        await dbContext.SaveChangesAsync(cancellationToken);

        await PruneOldHistoryAsync(cancellationToken);

        var healthyCount = records.Count(r => r.IsHealthy);
        var unhealthyCount = records.Count - healthyCount;

        logger.LogInformation(
            "Monitoring sweep completed: {Total} targets checked ({Healthy} healthy, {Unhealthy} unhealthy).",
            records.Count,
            healthyCount,
            unhealthyCount);

        return new SweepSummaryResponse(records.Count, healthyCount, unhealthyCount, DateTime.UtcNow);
    }

    private async Task PruneOldHistoryAsync(CancellationToken cancellationToken)
    {
        var retentionDays = optionsMonitor.CurrentValue.HistoryRetentionDays;
        if (retentionDays <= 0)
        {
            return;
        }

        var cutoffUtc = DateTime.UtcNow.AddDays(-retentionDays);
        var deleted = await dbContext.PingHistories
            .Where(h => h.TimestampUtc < cutoffUtc)
            .ExecuteDeleteAsync(cancellationToken);

        if (deleted > 0)
        {
            logger.LogInformation("Pruned {DeletedCount} ping history records older than {RetentionDays} days.", deleted, retentionDays);
        }
    }

    private static PingHistory MapToEntity(int targetId, ProbeResult probe)
    {
        return new PingHistory
        {
            MonitorTargetId = targetId,
            TimestampUtc = probe.TimestampUtc,
            LatencyMs = probe.LatencyMs,
            StatusCode = probe.StatusCode,
            IsHealthy = probe.IsHealthy,
            ErrorMessage = probe.ErrorMessage,
            SslExpiryDateUtc = probe.SslExpiryDateUtc,
            SslValid = probe.SslValid,
            SslIssuer = probe.SslIssuer,
            SslSubject = probe.SslSubject
        };
    }
}
