namespace InfraMonitorApi.Models;

public sealed class PingHistory
{
    public long Id { get; set; }

    public int MonitorTargetId { get; set; }

    public MonitorTarget MonitorTarget { get; set; } = null!;

    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;

    public long LatencyMs { get; set; }

    public int? StatusCode { get; set; }

    public bool IsHealthy { get; set; }

    public string? ErrorMessage { get; set; }

    public DateTime? SslExpiryDateUtc { get; set; }

    public bool? SslValid { get; set; }

    public string? SslIssuer { get; set; }

    public string? SslSubject { get; set; }
}
