using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InfraMonitorApi.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MonitorTargets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Url = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MonitorTargets", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PingHistories",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    MonitorTargetId = table.Column<int>(type: "INTEGER", nullable: false),
                    TimestampUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LatencyMs = table.Column<long>(type: "INTEGER", nullable: false),
                    StatusCode = table.Column<int>(type: "INTEGER", nullable: true),
                    IsHealthy = table.Column<bool>(type: "INTEGER", nullable: false),
                    ErrorMessage = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    SslExpiryDateUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    SslValid = table.Column<bool>(type: "INTEGER", nullable: true),
                    SslIssuer = table.Column<string>(type: "TEXT", maxLength: 512, nullable: true),
                    SslSubject = table.Column<string>(type: "TEXT", maxLength: 512, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PingHistories", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PingHistories_MonitorTargets_MonitorTargetId",
                        column: x => x.MonitorTargetId,
                        principalTable: "MonitorTargets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MonitorTargets_Url",
                table: "MonitorTargets",
                column: "Url",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PingHistories_MonitorTargetId_TimestampUtc",
                table: "PingHistories",
                columns: new[] { "MonitorTargetId", "TimestampUtc" },
                descending: new[] { false, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PingHistories");

            migrationBuilder.DropTable(
                name: "MonitorTargets");
        }
    }
}
