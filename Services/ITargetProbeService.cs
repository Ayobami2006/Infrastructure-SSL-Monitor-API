namespace InfraMonitorApi.Services;

public sealed record ProbeResult(
    DateTime TimestampUtc,
    long LatencyMs,
    int? StatusCode,
    bool IsHealthy,
    string? ErrorMessage,
    DateTime? SslExpiryDateUtc,
    bool? SslValid,
    string? SslIssuer,
    string? SslSubject);

public interface ITargetProbeService
{
    Task<ProbeResult> ProbeAsync(string url, CancellationToken cancellationToken = default);
}
