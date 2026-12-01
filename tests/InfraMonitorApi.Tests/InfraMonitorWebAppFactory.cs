using InfraMonitorApi.Data;
using InfraMonitorApi.Services;
using InfraMonitorApi.Workers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace InfraMonitorApi.Tests;

public sealed class FakeTargetProbeService : ITargetProbeService
{
    public Func<string, ProbeResult> ProbeHandler { get; set; } = url => new ProbeResult(
        TimestampUtc: DateTime.UtcNow,
        LatencyMs: 42,
        StatusCode: 200,
        IsHealthy: true,
        ErrorMessage: null,
        SslExpiryDateUtc: url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? DateTime.UtcNow.AddDays(90)
            : null,
        SslValid: url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? true : null,
        SslIssuer: url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? "CN=Test CA" : null,
        SslSubject: url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? "CN=example.com" : null);

    public Task<ProbeResult> ProbeAsync(string url, CancellationToken cancellationToken = default)
        => Task.FromResult(ProbeHandler(url));
}

public sealed class InfraMonitorWebAppFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public FakeTargetProbeService FakeProbeService { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        builder.ConfigureServices(services =>
        {
            // Remove real DbContext registration and replace with shared in-memory SQLite connection
            services.RemoveAll<DbContextOptions<InfraMonitorDbContext>>();
            services.RemoveAll<InfraMonitorDbContext>();

            services.AddDbContext<InfraMonitorDbContext>(options =>
                options.UseSqlite(_connection));

            // Disable background worker timer during deterministic API tests
            var workerDescriptor = services.FirstOrDefault(
                d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(TargetMonitorWorker));
            if (workerDescriptor is not null)
            {
                services.Remove(workerDescriptor);
            }

            // Replace external network probe with deterministic fake
            services.RemoveAll<ITargetProbeService>();
            services.AddSingleton<ITargetProbeService>(FakeProbeService);
        });
    }

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
