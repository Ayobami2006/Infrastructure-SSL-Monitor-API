using InfraMonitorApi.Data;
using InfraMonitorApi.Dtos;
using InfraMonitorApi.Models;
using InfraMonitorApi.Services;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace InfraMonitorApi.Endpoints;

public static class TargetEndpoints
{
    public static IEndpointRouteBuilder MapTargetEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/targets")
            .WithTags("Targets");

        group.MapGet("/", GetAllTargetsAsync)
            .WithName("GetTargets")
            .WithSummary("List all monitored URLs and their current status")
            .Produces<IReadOnlyList<TargetSummaryResponse>>(StatusCodes.Status200OK);

        group.MapGet("/{id:int}", GetTargetByIdAsync)
            .WithName("GetTargetById")
            .WithSummary("Get a single monitored target and its current status")
            .Produces<TargetSummaryResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/", CreateTargetAsync)
            .WithName("CreateTarget")
            .WithSummary("Add a new URL to be monitored")
            .Produces<TargetSummaryResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/{id:int}/history", GetTargetHistoryAsync)
            .WithName("GetTargetHistory")
            .WithSummary("Get the ping latency and SSL history for a specific target")
            .Produces<TargetHistoryResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{id:int}/ping", PingTargetNowAsync)
            .WithName("PingTargetNow")
            .WithSummary("Trigger an immediate health and SSL check for a target")
            .Produces<PingHistoryItemResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/ping-all", PingAllTargetsNowAsync)
            .WithName("PingAllTargetsNow")
            .WithSummary("Trigger an immediate monitoring sweep across all targets")
            .Produces<SweepSummaryResponse>(StatusCodes.Status200OK);

        group.MapDelete("/{id:int}", DeleteTargetAsync)
            .WithName("DeleteTarget")
            .WithSummary("Remove a target and its ping history from monitoring")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<Ok<IReadOnlyList<TargetSummaryResponse>>> GetAllTargetsAsync(
        InfraMonitorDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var targets = await dbContext.MonitorTargets
            .AsNoTracking()
            .OrderBy(t => t.Id)
            .ToListAsync(cancellationToken);

        if (targets.Count == 0)
        {
            return TypedResults.Ok<IReadOnlyList<TargetSummaryResponse>>([]);
        }

        var stats = await dbContext.PingHistories
            .AsNoTracking()
            .GroupBy(h => h.MonitorTargetId)
            .Select(g => new
            {
                TargetId = g.Key,
                TotalChecks = g.Count(),
                HealthyChecks = g.Count(x => x.IsHealthy),
                AverageLatencyMs = g.Average(x => (double)x.LatencyMs),
                LatestId = g.Max(x => x.Id)
            })
            .ToDictionaryAsync(x => x.TargetId, cancellationToken);

        var latestIds = stats.Values.Select(s => s.LatestId).ToList();
        var latestPings = await dbContext.PingHistories
            .AsNoTracking()
            .Where(h => latestIds.Contains(h.Id))
            .ToDictionaryAsync(h => h.MonitorTargetId, cancellationToken);

        var response = targets.Select(target =>
        {
            stats.TryGetValue(target.Id, out var stat);
            latestPings.TryGetValue(target.Id, out var latest);
            return BuildSummary(
                target,
                latest,
                stat?.TotalChecks ?? 0,
                stat?.HealthyChecks ?? 0,
                stat?.AverageLatencyMs);
        }).ToList();

        return TypedResults.Ok<IReadOnlyList<TargetSummaryResponse>>(response);
    }

    private static async Task<Results<Ok<TargetSummaryResponse>, ProblemHttpResult>> GetTargetByIdAsync(
        int id,
        InfraMonitorDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var target = await dbContext.MonitorTargets
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

        if (target is null)
        {
            return TypedResults.Problem(
                title: "Target not found",
                detail: $"Monitor target with id {id} was not found.",
                statusCode: StatusCodes.Status404NotFound);
        }

        var latest = await dbContext.PingHistories
            .AsNoTracking()
            .Where(h => h.MonitorTargetId == id)
            .OrderByDescending(h => h.Id)
            .FirstOrDefaultAsync(cancellationToken);

        var stat = await dbContext.PingHistories
            .AsNoTracking()
            .Where(h => h.MonitorTargetId == id)
            .GroupBy(h => h.MonitorTargetId)
            .Select(g => new
            {
                TotalChecks = g.Count(),
                HealthyChecks = g.Count(x => x.IsHealthy),
                AverageLatencyMs = g.Average(x => (double)x.LatencyMs)
            })
            .FirstOrDefaultAsync(cancellationToken);

        return TypedResults.Ok(BuildSummary(
            target,
            latest,
            stat?.TotalChecks ?? 0,
            stat?.HealthyChecks ?? 0,
            stat?.AverageLatencyMs));
    }

    private static async Task<Results<Created<TargetSummaryResponse>, ValidationProblem, ProblemHttpResult>> CreateTargetAsync(
        CreateTargetRequest request,
        InfraMonitorDbContext dbContext,
        ITargetMonitorService monitorService,
        bool checkNow = true,
        CancellationToken cancellationToken = default)
    {
        var errors = new Dictionary<string, string[]>();

        var trimmedName = request.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            errors["name"] = ["Target name is required."];
        }
        else if (trimmedName.Length > 120)
        {
            errors["name"] = ["Target name must be 120 characters or fewer."];
        }

        if (!TryNormalizeUrl(request.Url, out var normalizedUrl))
        {
            errors["url"] = ["A valid absolute http:// or https:// URL is required."];
        }
        else if (normalizedUrl.Length > 2048)
        {
            errors["url"] = ["Target URL must be 2048 characters or fewer."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var exists = await dbContext.MonitorTargets
            .AsNoTracking()
            .AnyAsync(t => t.Url == normalizedUrl, cancellationToken);

        if (exists)
        {
            return TypedResults.Problem(
                title: "Duplicate target",
                detail: $"Target URL '{normalizedUrl}' is already being monitored.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var target = new MonitorTarget
        {
            Name = trimmedName,
            Url = normalizedUrl,
            CreatedAtUtc = DateTime.UtcNow
        };

        dbContext.MonitorTargets.Add(target);
        await dbContext.SaveChangesAsync(cancellationToken);

        PingHistory? initialPing = null;
        if (checkNow)
        {
            initialPing = await monitorService.ProbeAndRecordTargetAsync(target, cancellationToken);
        }

        var summary = BuildSummary(
            target,
            initialPing,
            initialPing is null ? 0 : 1,
            initialPing?.IsHealthy == true ? 1 : 0,
            initialPing?.LatencyMs);

        return TypedResults.Created($"/api/targets/{target.Id}", summary);
    }

    private static async Task<Results<Ok<TargetHistoryResponse>, ProblemHttpResult>> GetTargetHistoryAsync(
        int id,
        InfraMonitorDbContext dbContext,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var target = await dbContext.MonitorTargets
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

        if (target is null)
        {
            return TypedResults.Problem(
                title: "Target not found",
                detail: $"Monitor target with id {id} was not found.",
                statusCode: StatusCodes.Status404NotFound);
        }

        var clampedLimit = Math.Clamp(limit, 1, 500);

        var history = await dbContext.PingHistories
            .AsNoTracking()
            .Where(h => h.MonitorTargetId == id)
            .OrderByDescending(h => h.TimestampUtc)
            .ThenByDescending(h => h.Id)
            .Take(clampedLimit)
            .ToListAsync(cancellationToken);

        var stat = await dbContext.PingHistories
            .AsNoTracking()
            .Where(h => h.MonitorTargetId == id)
            .GroupBy(h => h.MonitorTargetId)
            .Select(g => new
            {
                TotalChecks = g.Count(),
                HealthyChecks = g.Count(x => x.IsHealthy),
                AverageLatencyMs = g.Average(x => (double)x.LatencyMs)
            })
            .FirstOrDefaultAsync(cancellationToken);

        double? uptimePercentage = stat is { TotalChecks: > 0 }
            ? Math.Round((double)stat.HealthyChecks / stat.TotalChecks * 100.0, 2)
            : null;

        double? avgLatencyMs = stat is { TotalChecks: > 0 }
            ? Math.Round(stat.AverageLatencyMs, 1)
            : null;

        var items = history.Select(MapHistoryItem).ToList();

        return TypedResults.Ok(new TargetHistoryResponse(
            target.Id,
            target.Name,
            target.Url,
            uptimePercentage,
            avgLatencyMs,
            items));
    }

    private static async Task<Results<Ok<PingHistoryItemResponse>, ProblemHttpResult>> PingTargetNowAsync(
        int id,
        InfraMonitorDbContext dbContext,
        ITargetMonitorService monitorService,
        CancellationToken cancellationToken)
    {
        var target = await dbContext.MonitorTargets
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

        if (target is null)
        {
            return TypedResults.Problem(
                title: "Target not found",
                detail: $"Monitor target with id {id} was not found.",
                statusCode: StatusCodes.Status404NotFound);
        }

        var record = await monitorService.ProbeAndRecordTargetAsync(target, cancellationToken);
        return TypedResults.Ok(MapHistoryItem(record));
    }

    private static async Task<Ok<SweepSummaryResponse>> PingAllTargetsNowAsync(
        ITargetMonitorService monitorService,
        CancellationToken cancellationToken)
    {
        var summary = await monitorService.RunSweepAsync(cancellationToken);
        return TypedResults.Ok(summary);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteTargetAsync(
        int id,
        InfraMonitorDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var deleted = await dbContext.MonitorTargets
            .Where(t => t.Id == id)
            .ExecuteDeleteAsync(cancellationToken);

        if (deleted == 0)
        {
            return TypedResults.Problem(
                title: "Target not found",
                detail: $"Monitor target with id {id} was not found.",
                statusCode: StatusCodes.Status404NotFound);
        }

        return TypedResults.NoContent();
    }

    private static TargetSummaryResponse BuildSummary(
        MonitorTarget target,
        PingHistory? latest,
        int totalChecks,
        int healthyChecks,
        double? averageLatencyMs)
    {
        var sslDaysRemaining = CalculateSslDaysRemaining(latest?.SslExpiryDateUtc);
        var status = DetermineStatus(latest, sslDaysRemaining);

        double? uptimePercentage = totalChecks > 0
            ? Math.Round((double)healthyChecks / totalChecks * 100.0, 2)
            : null;

        double? roundedAvgLatency = averageLatencyMs.HasValue
            ? Math.Round(averageLatencyMs.Value, 1)
            : null;

        return new TargetSummaryResponse(
            target.Id,
            target.Name,
            target.Url,
            target.CreatedAtUtc,
            status,
            latest?.StatusCode,
            latest?.LatencyMs,
            latest?.TimestampUtc,
            latest?.ErrorMessage,
            latest?.SslExpiryDateUtc,
            sslDaysRemaining,
            latest?.SslValid,
            latest?.SslIssuer,
            uptimePercentage,
            roundedAvgLatency,
            totalChecks);
    }

    private static PingHistoryItemResponse MapHistoryItem(PingHistory history)
    {
        return new PingHistoryItemResponse(
            history.Id,
            history.TimestampUtc,
            history.LatencyMs,
            history.StatusCode,
            history.IsHealthy,
            history.ErrorMessage,
            history.SslExpiryDateUtc,
            CalculateSslDaysRemaining(history.SslExpiryDateUtc),
            history.SslValid,
            history.SslIssuer,
            history.SslSubject);
    }

    private static string DetermineStatus(PingHistory? latest, int? sslDaysRemaining)
    {
        if (latest is null)
        {
            return "Pending";
        }

        if (!latest.IsHealthy)
        {
            return "Down";
        }

        if (sslDaysRemaining is <= 14)
        {
            return "Warning";
        }

        return "Operational";
    }

    private static int? CalculateSslDaysRemaining(DateTime? sslExpiryDateUtc)
    {
        if (!sslExpiryDateUtc.HasValue)
        {
            return null;
        }

        return (int)Math.Floor((sslExpiryDateUtc.Value - DateTime.UtcNow).TotalDays);
    }

    public static bool TryNormalizeUrl(string? rawUrl, out string normalizedUrl)
    {
        normalizedUrl = string.Empty;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return false;
        }

        var trimmed = rawUrl.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(uri.Host))
        {
            return false;
        }

        var builder = new UriBuilder(uri)
        {
            Scheme = uri.Scheme.ToLowerInvariant(),
            Host = uri.Host.ToLowerInvariant(),
            Fragment = string.Empty
        };

        if ((builder.Scheme == "http" && builder.Port == 80) ||
            (builder.Scheme == "https" && builder.Port == 443))
        {
            builder.Port = -1;
        }

        var formatted = builder.Uri.AbsoluteUri;
        if (uri.AbsolutePath == "/" && string.IsNullOrEmpty(uri.Query))
        {
            formatted = formatted.TrimEnd('/');
        }

        normalizedUrl = formatted;
        return true;
    }
}
