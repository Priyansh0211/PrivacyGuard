using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivacyGuard.Migrations
{
    /// <inheritdoc />
    public partial class latest : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ConsecutiveSyncFailures",
                table: "DataSourceConfigs",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastSyncAttemptAtUtc",
                table: "DataSourceConfigs",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastSyncStatus",
                table: "DataSourceConfigs",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SyncIntervalHours",
                table: "DataSourceConfigs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SyncLeaseOwner",
                table: "DataSourceConfigs",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SyncLeaseUntilUtc",
                table: "DataSourceConfigs",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SyncPaused",
                table: "DataSourceConfigs",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "SchemaDriftFindings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataSourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MappingVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MappingVersionNumber = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Severity = table.Column<int>(type: "int", nullable: false),
                    SchemaName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    TableName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ColumnName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    Detail = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    FirstDetectedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastSeenAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ResolvedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    AcknowledgedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AcknowledgedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    AcknowledgeNote = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchemaDriftFindings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SchemaDriftFindings_DataSourceConfigs_DataSourceId",
                        column: x => x.DataSourceId,
                        principalTable: "DataSourceConfigs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SyncRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataSourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Trigger = table.Column<int>(type: "int", nullable: false),
                    TriggeredByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    TablesFound = table.Column<int>(type: "int", nullable: false),
                    NewTables = table.Column<int>(type: "int", nullable: false),
                    MissingTables = table.Column<int>(type: "int", nullable: false),
                    FlaggedForReReview = table.Column<int>(type: "int", nullable: false),
                    SuggestionsRefreshed = table.Column<bool>(type: "bit", nullable: false),
                    NewSuggestions = table.Column<int>(type: "int", nullable: false),
                    MappingVersionNumber = table.Column<int>(type: "int", nullable: true),
                    NewFindings = table.Column<int>(type: "int", nullable: false),
                    ResolvedFindings = table.Column<int>(type: "int", nullable: false),
                    OpenBlocking = table.Column<int>(type: "int", nullable: false),
                    OpenWarnings = table.Column<int>(type: "int", nullable: false),
                    ErrorMessage = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SyncRuns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SyncRuns_DataSourceConfigs_DataSourceId",
                        column: x => x.DataSourceId,
                        principalTable: "DataSourceConfigs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SchemaDriftFindings_DataSourceId_Fingerprint",
                table: "SchemaDriftFindings",
                columns: new[] { "DataSourceId", "Fingerprint" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SchemaDriftFindings_OrganizationId_DataSourceId_Status_Severity",
                table: "SchemaDriftFindings",
                columns: new[] { "OrganizationId", "DataSourceId", "Status", "Severity" });

            migrationBuilder.CreateIndex(
                name: "IX_SyncRuns_DataSourceId_StartedAtUtc",
                table: "SyncRuns",
                columns: new[] { "DataSourceId", "StartedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SchemaDriftFindings");

            migrationBuilder.DropTable(
                name: "SyncRuns");

            migrationBuilder.DropColumn(
                name: "ConsecutiveSyncFailures",
                table: "DataSourceConfigs");

            migrationBuilder.DropColumn(
                name: "LastSyncAttemptAtUtc",
                table: "DataSourceConfigs");

            migrationBuilder.DropColumn(
                name: "LastSyncStatus",
                table: "DataSourceConfigs");

            migrationBuilder.DropColumn(
                name: "SyncIntervalHours",
                table: "DataSourceConfigs");

            migrationBuilder.DropColumn(
                name: "SyncLeaseOwner",
                table: "DataSourceConfigs");

            migrationBuilder.DropColumn(
                name: "SyncLeaseUntilUtc",
                table: "DataSourceConfigs");

            migrationBuilder.DropColumn(
                name: "SyncPaused",
                table: "DataSourceConfigs");
        }
    }
}
