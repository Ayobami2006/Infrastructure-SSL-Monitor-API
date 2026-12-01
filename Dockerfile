# Stage 1: Build & Publish (.NET 10 SDK)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy csproj first to leverage Docker layer caching for NuGet restore
COPY ["InfraMonitorApi.csproj", "./"]
RUN dotnet restore "InfraMonitorApi.csproj"

# Copy remaining source files and publish
COPY . .
RUN dotnet publish "InfraMonitorApi.csproj" -c Release -o /app/publish /p:UseAppHost=false

# Stage 2: Runtime (.NET 10 ASP.NET Core)
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# Create persistent SQLite data directory owned by the non-root 'app' user
RUN mkdir -p /app/data && chown -R app:app /app/data

COPY --from=build /app/publish .

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080 \
    ConnectionStrings__DefaultConnection="Data Source=/app/data/inframonitor.db" \
    Swagger__Enabled=true

EXPOSE 8080

USER app

ENTRYPOINT ["dotnet", "InfraMonitorApi.dll"]
