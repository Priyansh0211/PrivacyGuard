using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivacyGuard.Migrations
{
    /// <inheritdoc />
    public partial class tableinventoryscope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CanonicalField",
                table: "SchemaFieldMappings",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Classification",
                table: "SchemaFieldMappings",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CreatedFromSuggestionId",
                table: "SchemaFieldMappings",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SuggestionConfidence",
                table: "SchemaFieldMappings",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastInventoryScanAtUtc",
                table: "DataSourceConfigs",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TableScopes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataSourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchemaName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    TableName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ObjectType = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    ApproxRowCount = table.Column<long>(type: "bigint", nullable: true),
                    ColumnCount = table.Column<int>(type: "int", nullable: false),
                    SuggestedCategory = table.Column<int>(type: "int", nullable: false),
                    Sensitivity = table.Column<int>(type: "int", nullable: false),
                    IsPossibleBackup = table.Column<bool>(type: "bit", nullable: false),
                    ReasonsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PersonalColumnsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Decision = table.Column<int>(type: "int", nullable: false),
                    ExclusionReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    DecidedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DecidedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    NeedsReReview = table.Column<bool>(type: "bit", nullable: false),
                    LookupKeyColumn = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    LookupKeyConfirmed = table.Column<bool>(type: "bit", nullable: false),
                    FirstSeenAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastScannedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsMissingInLatestScan = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TableScopes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TableScopes_DataSourceConfigs_DataSourceId",
                        column: x => x.DataSourceId,
                        principalTable: "DataSourceConfigs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ColumnSuggestions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataSourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TableScopeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchemaName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    TableName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ColumnName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    DataType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    IsNullable = table.Column<bool>(type: "bit", nullable: false),
                    SuggestedField = table.Column<int>(type: "int", nullable: false),
                    Classification = table.Column<int>(type: "int", nullable: false),
                    Confidence = table.Column<int>(type: "int", nullable: false),
                    Tier = table.Column<int>(type: "int", nullable: false),
                    SuggestedAction = table.Column<int>(type: "int", nullable: true),
                    SuggestedMaskStrategy = table.Column<int>(type: "int", nullable: false),
                    PatternMatchRatio = table.Column<double>(type: "float", nullable: true),
                    ReasonsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    RejectionReason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    AcceptedMappingId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DecidedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DecidedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsMissing = table.Column<bool>(type: "bit", nullable: false),
                    LastGeneratedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ColumnSuggestions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ColumnSuggestions_TableScopes_TableScopeId",
                        column: x => x.TableScopeId,
                        principalTable: "TableScopes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ColumnSuggestions_DataSourceId_SchemaName_TableName_ColumnName",
                table: "ColumnSuggestions",
                columns: new[] { "DataSourceId", "SchemaName", "TableName", "ColumnName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ColumnSuggestions_OrganizationId_DataSourceId_Status_Tier",
                table: "ColumnSuggestions",
                columns: new[] { "OrganizationId", "DataSourceId", "Status", "Tier" });

            migrationBuilder.CreateIndex(
                name: "IX_ColumnSuggestions_TableScopeId",
                table: "ColumnSuggestions",
                column: "TableScopeId");

            migrationBuilder.CreateIndex(
                name: "IX_TableScopes_DataSourceId_SchemaName_TableName",
                table: "TableScopes",
                columns: new[] { "DataSourceId", "SchemaName", "TableName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TableScopes_OrganizationId_DataSourceId_Decision",
                table: "TableScopes",
                columns: new[] { "OrganizationId", "DataSourceId", "Decision" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ColumnSuggestions");

            migrationBuilder.DropTable(
                name: "TableScopes");

            migrationBuilder.DropColumn(
                name: "CanonicalField",
                table: "SchemaFieldMappings");

            migrationBuilder.DropColumn(
                name: "Classification",
                table: "SchemaFieldMappings");

            migrationBuilder.DropColumn(
                name: "CreatedFromSuggestionId",
                table: "SchemaFieldMappings");

            migrationBuilder.DropColumn(
                name: "SuggestionConfidence",
                table: "SchemaFieldMappings");

            migrationBuilder.DropColumn(
                name: "LastInventoryScanAtUtc",
                table: "DataSourceConfigs");
        }
    }
}
