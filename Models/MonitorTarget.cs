namespace InfraMonitorApi.Models;

public sealed class MonitorTarget
{
    public int Id { get; set; }

    public required string Name { get; set; }

    public required string Url { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<PingHistory> PingHistories { get; set; } = [];
}
