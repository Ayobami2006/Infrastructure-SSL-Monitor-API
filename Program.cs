using InfraMonitorApi.Configuration;
using InfraMonitorApi.Data;
using InfraMonitorApi.Endpoints;
using InfraMonitorApi.Services;
using InfraMonitorApi.Workers;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Support Render / Railway dynamic PORT binding
var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(port))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
}

// Strongly-typed configuration
builder.Services.Configure<MonitorOptions>(
    builder.Configuration.GetSection(MonitorOptions.SectionName));

// Database (EF Core + SQLite)
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Data Source=storage/inframonitor.db";

builder.Services.AddDbContext<InfraMonitorDbContext>(options =>
    options.UseSqlite(connectionString));

// Named HttpClient with SSL certificate inspection via HttpClientHandler
builder.Services.AddHttpClient(TargetProbeService.HttpClientName, client =>
{
    client.Timeout = Timeout.InfiniteTimeSpan; // Timeout is enforced per-probe via CancellationTokenSource
})
.ConfigurePrimaryHttpMessageHandler(TargetProbeService.CreateProbeHttpClientHandler);

// Application services & background worker
builder.Services.AddScoped<ITargetProbeService, TargetProbeService>();
builder.Services.AddScoped<ITargetMonitorService, TargetMonitorService>();
builder.Services.AddHostedService<TargetMonitorWorker>();

// API documentation, health checks, validation/error handling & CORS
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();
builder.Services.AddCors(options =>
{
    options.AddPolicy("FrontendCors", policy =>
    {
        if (allowedOrigins is { Length: > 0 } && !allowedOrigins.Contains("*"))
        {
            policy.WithOrigins(allowedOrigins)
                .AllowAnyHeader()
                .AllowAnyMethod();
        }
        else
        {
            policy.AllowAnyOrigin()
                .AllowAnyHeader()
                .AllowAnyMethod();
        }
    });
});

var app = builder.Build();

// Ensure SQLite database directory and schema/migrations exist before serving traffic
await DatabaseInitializer.InitializeAsync(app.Services);

app.UseExceptionHandler();
app.UseCors("FrontendCors");

if (app.Configuration.GetValue<bool>("EnableHttpsRedirection"))
{
    app.UseHttpsRedirection();
}

var swaggerEnabled = app.Configuration.GetValue("Swagger:Enabled", true);
if (app.Environment.IsDevelopment() || swaggerEnabled)
{
    app.MapOpenApi();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "InfraMonitor API v1");
        options.RoutePrefix = "swagger";
        options.DocumentTitle = "InfraMonitor API — Swagger UI";
    });
}

// Root discovery endpoint
app.MapGet("/", () => Results.Ok(new
{
    service = "InfraMonitorApi",
    description = "Infrastructure Uptime, Latency & SSL Certificate Monitor API",
    framework = ".NET 10",
    documentation = "/swagger",
    openApiSpec = "/openapi/v1.json",
    health = "/health",
    endpoints = new[]
    {
        "GET /api/targets",
        "POST /api/targets",
        "GET /api/targets/{id}",
        "GET /api/targets/{id}/history",
        "POST /api/targets/{id}/ping",
        "POST /api/targets/ping-all",
        "DELETE /api/targets/{id}"
    }
}))
.ExcludeFromDescription();

app.MapHealthChecks("/health");
app.MapTargetEndpoints();

app.Run();

// Expose Program for WebApplicationFactory integration tests
public partial class Program;
