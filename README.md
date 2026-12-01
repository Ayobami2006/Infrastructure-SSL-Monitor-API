# InfraMonitorApi — Infrastructure & SSL Monitor API

An enterprise-style **C# / .NET 10 ASP.NET Core Minimal API** and background monitoring service that tracks server uptime, HTTP response latency, and TLS/SSL certificate expiration dates for target URLs — complete with SQLite persistence (EF Core), Swagger UI, Docker containerization, Render/Railway deployment blueprints, automated integration tests, and a zero-dependency Netlify dashboard.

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
Open `frontend/index.html` directly in your browser (or serve `frontend/` via `npx serve frontend` / VS Code Live Server). It defaults to `http://localhost:5258`, and you can switch API URLs directly in the top bar.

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

## Containerization & Cloud Deployment

### Docker / Docker Compose
```bash
docker compose up --build
```
The API will be available at `http://localhost:8080/swagger` with SQLite data persisted in the `inframonitor_data` volume.

### Deploy Backend to Render or Railway
1. Push this repository to GitHub.
2. **Render**: Create a new **Blueprint** (uses `render.yaml`) or **Web Service** -> Docker runtime -> Render builds the `.NET 10` `Dockerfile` automatically and injects `PORT` (which `Program.cs` binds automatically).
3. **Railway**: Create a new project from the GitHub repo -> Railway detects `Dockerfile`, builds the image, and injects `PORT`.
4. *(Optional)* Attach a persistent disk/volume mounted at `/app/data` to keep SQLite history across redeploys.

### Deploy Dashboard to Netlify
1. In Netlify, create a new site from the same GitHub repository (or drag-and-drop the `frontend/` folder).
2. Set **Base directory** to `frontend` and **Publish directory** to `.` (already configured in `frontend/netlify.toml`).
3. Update `DEFAULT_API_BASE_URL` in `frontend/app.js` to your live Render/Railway URL (or connect dynamically via `?api=https://your-api.onrender.com`).
4. *(Recommended)* Set `Cors__AllowedOrigins__0=https://your-site.netlify.app` on your Render/Railway service.


### Web-App UI
Monitor Dashboard
![Monitor Dashboard](./Images/dashboard.png)

Swagger UI
![swagger](./Images/swagger.png)