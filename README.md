# InfraMonitorApi — Infrastructure & SSL Monitor API

An enterprise-style **C# / .NET 10 ASP.NET Core Minimal API** and background monitoring service that tracks server uptime, HTTP response latency, and TLS/SSL certificate expiration dates for target URLs — complete with SQLite persistence (EF Core), Swagger UI, Docker containerization, automated integration tests, and a zero-dependency Netlify dashboard.

## Live Demo

- **Monitoring Dashboard:** https://inframonitor-ui.netlify.app
- **Swagger UI (API Docs):** https://inframonitor-api.onrender.com/swagger
- **Health Check:** https://inframonitor-api.onrender.com/health

> *Note: The backend runs on Render's free tier, so the first request after 15 minutes of inactivity may take ~30–50 seconds to cold-start.*

---

## Architecture & Engineering Highlights

- **.NET 10 Minimal APIs** organized with typed route groups (`Endpoints/TargetEndpoints.cs`), `TypedResults`, immutable C# `record` DTOs, and RFC 7807 `ProblemDetails`.
- **Entity Framework Core + SQLite** (`Data/InfraMonitorDbContext.cs`) with Fluent API schema rules, composite descending indexes, cascade deletes, and automatic EF Core migrations on startup (`Data/DatabaseInitializer.cs`).
- **Background Worker (`IHostedService` / `BackgroundService`)**: `Workers/TargetMonitorWorker.cs` runs on a configurable `PeriodicTimer` (default every 5 minutes), uses `IServiceScopeFactory` to safely consume scoped services, probes targets concurrently via `Parallel.ForEachAsync`, and prunes old history based on retention settings.
- **`IHttpClientFactory` + Live SSL Inspection**: `Services/TargetProbeService.cs` configures a named `HttpClient` whose `HttpClientHandler.ServerCertificateCustomValidationCallback` extracts X.509 certificate expiration dates, issuers, and validation status into per-request `HttpRequestMessage.Options` (thread-safe, with an `SslStream` fallback for multiplexed HTTP/2 connections).
- **OpenAPI + Swagger UI**: Built-in .NET 10 OpenAPI document at `/openapi/v1.json` paired with interactive Swagger UI at `/swagger`.
- **Static Netlify Dashboard**: Standalone console in `frontend/` featuring live KPIs, target CRUD, SSL countdown badges, and an SVG latency trend chart modal.

---

## API Endpoints

| Method | Endpoint | Description |
| --- | --- | --- |
| `GET` | `/api/targets` | List all monitored URLs with latest status, latency, uptime %, and SSL expiry |
| `POST` | `/api/targets` | Add a new URL (`?checkNow=true` by default to probe immediately) |
| `GET` | `/api/targets/{id}` | Get current status and metrics for a single target |
| `GET` | `/api/targets/{id}/history` | Get ping latency and SSL history (`?limit=50`, max `500`) |
| `POST` | `/api/targets/{id}/ping` | Trigger an immediate probe for one target |
| `POST` | `/api/targets/ping-all` | Trigger an immediate monitoring sweep across all targets |
| `DELETE` | `/api/targets/{id}` | Remove a target and cascade-delete its history |
| `GET` | `/health` | Standard ASP.NET Core health check endpoint |
| `GET` | `/swagger` | Interactive Swagger UI documentation |

---

## Running Locally

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download)

### Start the API
```bash
dotnet restore
dotnet run
```

The API starts on `http://localhost:5258`:
- **Swagger UI:** `http://localhost:5258/swagger`
- **Health Check:** `http://localhost:5258/health`
- **Targets API:** `http://localhost:5258/api/targets`

### Run the Automated Tests
```bash
dotnet test tests/InfraMonitorApi.Tests/InfraMonitorApi.Tests.csproj
```

### Preview the Dashboard Locally
Open `frontend/index.html` directly in your browser (or serve `frontend/` via `npx serve frontend` / VS Code Live Server). Enter `http://localhost:5258` in the top **API** bar and click **Connect** to point it to your local instance.

---

## Configuration

All settings can be overridden via `appsettings.json` or environment variables (using `__` for nested keys):

| Setting | Default | Description |
| --- | --- | --- |
| `ConnectionStrings__DefaultConnection` | `Data Source=storage/inframonitor.db` | SQLite database path |
| `Monitor__IntervalMinutes` | `5` | Background sweep interval in minutes |
| `Monitor__TimeoutSeconds` | `15` | Per-target HTTP/TLS probe timeout |
| `Monitor__MaxConcurrency` | `5` | Max parallel probes per sweep |
| `Monitor__HistoryRetentionDays` | `30` | Retention window for `PingHistories` |
| `Monitor__RunImmediatelyOnStartup` | `true` | Run an initial sweep shortly after startup |
| `Swagger__Enabled` | `true` | Expose `/swagger` and `/openapi/v1.json` |
| `Cors__AllowedOrigins__0` | `*` | Allowed frontend origins (set your Netlify URL in production) |

---

## Web-App UI

**Monitor Dashboard**
![Monitor Dashboard](./Images/dashboard.png)

**Swagger UI**
![swagger](./Images/swagger.png)