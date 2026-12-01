namespace InfraMonitorApi.Configuration;

public sealed class MonitorOptions
{
    public const string SectionName = "Monitor";

    /// <summary>
    /// How frequently the background worker probes all registered targets.
    /// </summary>
    public int IntervalMinutes { get; set; } = 5;

    /// <summary>
    /// Per-target HTTP/TLS probe timeout in seconds.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 15;

    /// <summary>
    /// Maximum number of concurrent probes per sweep.
    /// </summary>
    public int MaxConcurrency { get; set; } = 5;

    /// <summary>
    /// Number of days of ping history to retain per target.
    /// </summary>
    public int HistoryRetentionDays { get; set; } = 30;

    /// <summary>
    /// Whether to run an initial monitoring sweep shortly after application startup.
    /// </summary>
    public bool RunImmediatelyOnStartup { get; set; } = true;
}
