namespace InfraMonitorApi.Dtos;

public sealed record CreateTargetRequest(
    string Name,
    string Url);

public sealed record TargetSummaryResponse(
    int Id,
    string Name,
    string Url,
    DateTime CreatedAtUtc,
    string Status,
    int? LastStatusCode,
    long? LastLatencyMs,
    DateTime? LastCheckedUtc,
    string? LastError,
    DateTime? SslExpiryDateUtc,
    int? SslDaysRemaining,
    bool? SslValid,
    string? SslIssuer,
    double? UptimePercentage,
    double? AverageLatencyMs,
    int TotalChecks);

public sealed record PingHistoryItemResponse(
    long Id,
    DateTime TimestampUtc,
    long LatencyMs,
    int? StatusCode,
    bool IsHealthy,
    string? ErrorMessage,
    DateTime? SslExpiryDateUtc,
    int? SslDaysRemaining,
    bool? SslValid,
    string? SslIssuer,
    string? SslSubject);

public sealed record TargetHistoryResponse(
    int TargetId,
    string Name,
    string Url,
    double? UptimePercentage,
    double? AverageLatencyMs,
    IReadOnlyList<PingHistoryItemResponse> History);

public sealed record SweepSummaryResponse(
    int TargetsChecked,
    int HealthyCount,
    int UnhealthyCount,
    DateTime CompletedAtUtc);
