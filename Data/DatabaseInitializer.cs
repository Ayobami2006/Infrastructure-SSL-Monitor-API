using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace InfraMonitorApi.Data;

public static class DatabaseInitializer
{
    public static async Task InitializeAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<InfraMonitorDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseInitializer");

        if (dbContext.Database.IsSqlite())
        {
            var connectionString = dbContext.Database.GetConnectionString();
            if (!string.IsNullOrWhiteSpace(connectionString))
            {
                var builder = new SqliteConnectionStringBuilder(connectionString);
                if (!string.IsNullOrWhiteSpace(builder.DataSource) &&
                    !string.Equals(builder.DataSource, ":memory:", StringComparison.OrdinalIgnoreCase))
                {
                    var fullPath = Path.GetFullPath(builder.DataSource);
                    var directory = Path.GetDirectoryName(fullPath);
                    if (!string.IsNullOrEmpty(directory))
                    {
                        Directory.CreateDirectory(directory);
                    }
                }
            }
        }

        var migrations = dbContext.Database.GetMigrations();
        if (migrations.Any())
        {
            logger.LogInformation("Applying pending EF Core migrations...");
            await dbContext.Database.MigrateAsync(cancellationToken);
        }
        else
        {
            logger.LogInformation("Ensuring database schema exists...");
            await dbContext.Database.EnsureCreatedAsync(cancellationToken);
        }
    }
}
