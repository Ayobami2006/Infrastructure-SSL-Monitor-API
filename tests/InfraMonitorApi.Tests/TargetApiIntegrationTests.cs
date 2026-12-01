using System.Net;
using System.Net.Http.Json;
using InfraMonitorApi.Dtos;
using InfraMonitorApi.Endpoints;
using InfraMonitorApi.Services;

namespace InfraMonitorApi.Tests;

public sealed class TargetApiIntegrationTests : IClassFixture<InfraMonitorWebAppFactory>
{
    private readonly InfraMonitorWebAppFactory _factory;
    private readonly HttpClient _client;

    public TargetApiIntegrationTests(InfraMonitorWebAppFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Theory]
    [InlineData("https://GOOGLE.com/", true, "https://google.com")]
    [InlineData("http://Example.org:80/", true, "http://example.org")]
    [InlineData("https://api.example.com/v1/health", true, "https://api.example.com/v1/health")]
    [InlineData("ftp://files.example.com", false, "")]
    [InlineData("not-a-url", false, "")]
    public void TryNormalizeUrl_ValidatesAndNormalizesCorrectly(string input, bool expectedValid, string expectedNormalized)
    {
        var isValid = TargetEndpoints.TryNormalizeUrl(input, out var normalized);

        Assert.Equal(expectedValid, isValid);
        Assert.Equal(expectedNormalized, normalized);
    }

    [Fact]
    public async Task HealthAndOpenApiEndpoints_ReturnSuccess()
    {
        var healthResponse = await _client.GetAsync("/health");
        var openApiResponse = await _client.GetAsync("/openapi/v1.json");
        var swaggerResponse = await _client.GetAsync("/swagger/index.html");

        Assert.Equal(HttpStatusCode.OK, healthResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, openApiResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, swaggerResponse.StatusCode);
    }

    [Fact]
    public async Task TargetLifecycle_CreateListHistoryPingAndDelete_WorksEndToEnd()
    {
        _factory.FakeProbeService.ProbeHandler = _ => new ProbeResult(
            TimestampUtc: DateTime.UtcNow,
            LatencyMs: 85,
            StatusCode: 200,
            IsHealthy: true,
            ErrorMessage: null,
            SslExpiryDateUtc: DateTime.UtcNow.AddDays(60),
            SslValid: true,
            SslIssuer: "CN=Let's Encrypt R3",
            SslSubject: "CN=example.com");

        // 1. Create target
        var createResponse = await _client.PostAsJsonAsync("/api/targets", new CreateTargetRequest("Example Site", "https://EXAMPLE.com/"));
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var created = await createResponse.Content.ReadFromJsonAsync<TargetSummaryResponse>();
        Assert.NotNull(created);
        Assert.Equal("Example Site", created.Name);
        Assert.Equal("https://example.com", created.Url);
        Assert.Equal("Operational", created.Status);
        Assert.Equal(200, created.LastStatusCode);
        Assert.Equal(85, created.LastLatencyMs);
        Assert.True(created.SslValid);
        Assert.InRange(created.SslDaysRemaining!.Value, 58, 60);
        Assert.Equal(100.0, created.UptimePercentage);

        // 2. Duplicate URL returns 409 Conflict
        var duplicateResponse = await _client.PostAsJsonAsync("/api/targets", new CreateTargetRequest("Duplicate", "https://example.com"));
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);

        // 3. Trigger a second manual ping (simulating failure) and inspect history
        _factory.FakeProbeService.ProbeHandler = _ => new ProbeResult(
            TimestampUtc: DateTime.UtcNow,
            LatencyMs: 215,
            StatusCode: 503,
            IsHealthy: false,
            ErrorMessage: "HTTP 503 Service Unavailable",
            SslExpiryDateUtc: DateTime.UtcNow.AddDays(60),
            SslValid: true,
            SslIssuer: "CN=Let's Encrypt R3",
            SslSubject: "CN=example.com");

        var pingResponse = await _client.PostAsync($"/api/targets/{created.Id}/ping", content: null);
        Assert.Equal(HttpStatusCode.OK, pingResponse.StatusCode);

        var historyResponse = await _client.GetFromJsonAsync<TargetHistoryResponse>($"/api/targets/{created.Id}/history?limit=10");
        Assert.NotNull(historyResponse);
        Assert.Equal(2, historyResponse.History.Count);
        Assert.Equal(50.0, historyResponse.UptimePercentage);
        Assert.Equal(150.0, historyResponse.AverageLatencyMs);
        Assert.False(historyResponse.History[0].IsHealthy);
        Assert.Equal(503, historyResponse.History[0].StatusCode);
        Assert.Equal(DateTimeKind.Utc, historyResponse.History[0].TimestampUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, historyResponse.History[0].SslExpiryDateUtc!.Value.Kind);

        // 4. List all targets reflects updated Down status
        var list = await _client.GetFromJsonAsync<List<TargetSummaryResponse>>("/api/targets");
        Assert.NotNull(list);
        var match = Assert.Single(list, t => t.Id == created.Id);
        Assert.Equal("Down", match.Status);
        Assert.Equal(2, match.TotalChecks);

        // 5. Delete target removes it cleanly
        var deleteResponse = await _client.DeleteAsync($"/api/targets/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        var missingResponse = await _client.GetAsync($"/api/targets/{created.Id}");
        Assert.Equal(HttpStatusCode.NotFound, missingResponse.StatusCode);
    }

    [Fact]
    public async Task CreateTarget_WithInvalidPayload_ReturnsBadRequest()
    {
        var response = await _client.PostAsJsonAsync("/api/targets", new CreateTargetRequest("", "not-a-valid-url"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task TargetWithExpiringSsl_ReportsWarningStatus()
    {
        _factory.FakeProbeService.ProbeHandler = _ => new ProbeResult(
            TimestampUtc: DateTime.UtcNow,
            LatencyMs: 30,
            StatusCode: 200,
            IsHealthy: true,
            ErrorMessage: null,
            SslExpiryDateUtc: DateTime.UtcNow.AddDays(7),
            SslValid: true,
            SslIssuer: "CN=Expiring CA",
            SslSubject: "CN=soon.example.com");

        var response = await _client.PostAsJsonAsync("/api/targets", new CreateTargetRequest("Expiring SSL", "https://soon.example.com"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var created = await response.Content.ReadFromJsonAsync<TargetSummaryResponse>();
        Assert.NotNull(created);
        Assert.Equal("Warning", created.Status);

        // Clean up
        await _client.DeleteAsync($"/api/targets/{created.Id}");
    }
}
