using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivacyGuard.Migrations
{
    /// <inheritdoc />
    public partial class AddMultiDbConnectorSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ComplianceJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataPrincipalId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SourceRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    JobType = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    DryRunSummaryJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ApprovedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ApprovedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LockedBy = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    LockedUntilUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    NextAttemptAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RetryCount = table.Column<int>(type: "int", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    IdempotencyKey = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComplianceJobs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DataSourceConfigs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrgUnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SourceName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    DbType = table.Column<int>(type: "int", nullable: false),
                    ConnectionMode = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    EncryptedDiscoveryConnStr = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    EncryptedExecutionConnStr = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    LastHealthStatus = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    LastCheckedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataSourceConfigs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LegalHoldRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataPrincipalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataSourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    CaseReference = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    PlacedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PlacedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReleasedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReleasedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LegalHoldRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ComplianceJobSteps",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ComplianceJobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataSourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    EstimatedRows = table.Column<int>(type: "int", nullable: false),
                    MatchedRows = table.Column<int>(type: "int", nullable: false),
                    AffectedRows = table.Column<int>(type: "int", nullable: false),
                    VerifiedZeroAfter = table.Column<bool>(type: "bit", nullable: false),
                    ErrorSanitized = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    RetryCount = table.Column<int>(type: "int", nullable: false),
                    LastAttemptAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComplianceJobSteps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ComplianceJobSteps_ComplianceJobs_ComplianceJobId",
                        column: x => x.ComplianceJobId,
                        principalTable: "ComplianceJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ComplianceJobSteps_DataSourceConfigs_DataSourceId",
                        column: x => x.DataSourceId,
                        principalTable: "DataSourceConfigs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PrincipalIdentityMaps",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataPrincipalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataSourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EncryptedExternalKey = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ExternalKeyHmacHash = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrincipalIdentityMaps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PrincipalIdentityMaps_DataSourceConfigs_DataSourceId",
                        column: x => x.DataSourceId,
                        principalTable: "DataSourceConfigs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SchemaFieldMappings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataSourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataInventoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SchemaName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    TableName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ColumnName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    DataType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    LookupKeyColumn = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ActionOnErase = table.Column<int>(type: "int", nullable: false),
                    MaskStrategy = table.Column<int>(type: "int", nullable: false),
                    StatutoryRetentionBasis = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    IsExemptFromErasure = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchemaFieldMappings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SchemaFieldMappings_DataSourceConfigs_DataSourceId",
                        column: x => x.DataSourceId,
                        principalTable: "DataSourceConfigs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ComplianceJobs_IdempotencyKey",
                table: "ComplianceJobs",
                column: "IdempotencyKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ComplianceJobs_Status_NextAttemptAtUtc_LockedUntilUtc",
                table: "ComplianceJobs",
                columns: new[] { "Status", "NextAttemptAtUtc", "LockedUntilUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ComplianceJobSteps_ComplianceJobId_DataSourceId",
                table: "ComplianceJobSteps",
                columns: new[] { "ComplianceJobId", "DataSourceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ComplianceJobSteps_DataSourceId",
                table: "ComplianceJobSteps",
                column: "DataSourceId");

            migrationBuilder.CreateIndex(
                name: "IX_DataSourceConfigs_OrganizationId_OrgUnitId",
                table: "DataSourceConfigs",
                columns: new[] { "OrganizationId", "OrgUnitId" });

            migrationBuilder.CreateIndex(
                name: "IX_DataSourceConfigs_OrganizationId_SourceName",
                table: "DataSourceConfigs",
                columns: new[] { "OrganizationId", "SourceName" });

            migrationBuilder.CreateIndex(
                name: "IX_LegalHoldRecords_OrganizationId_DataPrincipalId_IsActive",
                table: "LegalHoldRecords",
                columns: new[] { "OrganizationId", "DataPrincipalId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_PrincipalIdentityMaps_DataSourceId",
                table: "PrincipalIdentityMaps",
                column: "DataSourceId");

            migrationBuilder.CreateIndex(
                name: "IX_PrincipalIdentityMaps_OrganizationId_DataPrincipalId",
                table: "PrincipalIdentityMaps",
                columns: new[] { "OrganizationId", "DataPrincipalId" });

            migrationBuilder.CreateIndex(
                name: "IX_PrincipalIdentityMaps_OrganizationId_DataSourceId_ExternalKeyHmacHash",
                table: "PrincipalIdentityMaps",
                columns: new[] { "OrganizationId", "DataSourceId", "ExternalKeyHmacHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SchemaFieldMappings_DataSourceId_SchemaName_TableName_ColumnName",
                table: "SchemaFieldMappings",
                columns: new[] { "DataSourceId", "SchemaName", "TableName", "ColumnName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SchemaFieldMappings_OrganizationId_DataSourceId_IsActive",
                table: "SchemaFieldMappings",
                columns: new[] { "OrganizationId", "DataSourceId", "IsActive" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ComplianceJobSteps");

            migrationBuilder.DropTable(
                name: "LegalHoldRecords");

            migrationBuilder.DropTable(
                name: "PrincipalIdentityMaps");

            migrationBuilder.DropTable(
                name: "SchemaFieldMappings");

            migrationBuilder.DropTable(
                name: "ComplianceJobs");

            migrationBuilder.DropTable(
                name: "DataSourceConfigs");
        }
    }
}
