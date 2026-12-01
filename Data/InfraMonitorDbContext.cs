using InfraMonitorApi.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace InfraMonitorApi.Data;

public sealed class InfraMonitorDbContext(DbContextOptions<InfraMonitorDbContext> options) : DbContext(options)
{
    public DbSet<MonitorTarget> MonitorTargets => Set<MonitorTarget>();

    public DbSet<PingHistory> PingHistories => Set<PingHistory>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>()
            .HaveConversion<UtcDateTimeConverter>();

        configurationBuilder.Properties<DateTime?>()
            .HaveConversion<NullableUtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MonitorTarget>(entity =>
        {
            entity.ToTable("MonitorTargets");
            entity.HasKey(t => t.Id);

            entity.Property(t => t.Name)
                .IsRequired()
                .HasMaxLength(120);

            entity.Property(t => t.Url)
                .IsRequired()
                .HasMaxLength(2048);

            entity.Property(t => t.CreatedAtUtc)
                .IsRequired();

            entity.HasIndex(t => t.Url)
                .IsUnique();
        });

        modelBuilder.Entity<PingHistory>(entity =>
        {
            entity.ToTable("PingHistories");
            entity.HasKey(h => h.Id);

            entity.Property(h => h.TimestampUtc)
                .IsRequired();

            entity.Property(h => h.LatencyMs)
                .IsRequired();

            entity.Property(h => h.IsHealthy)
                .IsRequired();

            entity.Property(h => h.ErrorMessage)
                .HasMaxLength(1024);

            entity.Property(h => h.SslIssuer)
                .HasMaxLength(512);

            entity.Property(h => h.SslSubject)
                .HasMaxLength(512);

            entity.HasOne(h => h.MonitorTarget)
                .WithMany(t => t.PingHistories)
                .HasForeignKey(h => h.MonitorTargetId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(h => new { h.MonitorTargetId, h.TimestampUtc })
                .IsDescending(false, true);
        });
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    private sealed class NullableUtcDateTimeConverter() : ValueConverter<DateTime?, DateTime?>(
        v => v.HasValue ? (v.Value.Kind == DateTimeKind.Utc ? v.Value : v.Value.ToUniversalTime()) : null,
        v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : null);
}
