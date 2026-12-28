using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivacyGuard.Migrations
{
    /// <inheritdoc />
    public partial class addindexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BulkImportRows");

            migrationBuilder.DropTable(
                name: "ConsentNoticeTemplates");

            migrationBuilder.DropTable(
                name: "BulkImportBatches");

            migrationBuilder.AddColumn<DateTime>(
                name: "ManualTaskCreatedAtUtc",
                table: "ComplianceJobSteps",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ManualTaskDoneAtUtc",
                table: "ComplianceJobSteps",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ManualTaskDoneByUserId",
                table: "ComplianceJobSteps",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ManualTaskJson",
                table: "ComplianceJobSteps",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ManualTaskNote",
                table: "ComplianceJobSteps",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ComplianceJobs_Org_SourceRequest",
                table: "ComplianceJobs",
                columns: new[] { "OrganizationId", "SourceRequestId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ComplianceJobs_Org_SourceRequest",
                table: "ComplianceJobs");

            migrationBuilder.DropColumn(
                name: "ManualTaskCreatedAtUtc",
                table: "ComplianceJobSteps");

            migrationBuilder.DropColumn(
                name: "ManualTaskDoneAtUtc",
                table: "ComplianceJobSteps");

            migrationBuilder.DropColumn(
                name: "ManualTaskDoneByUserId",
                table: "ComplianceJobSteps");

            migrationBuilder.DropColumn(
                name: "ManualTaskJson",
                table: "ComplianceJobSteps");

            migrationBuilder.DropColumn(
                name: "ManualTaskNote",
                table: "ComplianceJobSteps");

            migrationBuilder.CreateTable(
                name: "BulkImportBatches",
                columns: table => new
                {
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FailedRows = table.Column<int>(type: "int", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    ImportType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProcessedRows = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    TotalRows = table.Column<int>(type: "int", nullable: false),
                    UploadedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BulkImportBatches", x => x.BatchId);
                });

            migrationBuilder.CreateTable(
                name: "ConsentNoticeTemplates",
                columns: table => new
                {
                    ConsentNoticeTemplateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Content = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConsentNoticeTemplates", x => x.ConsentNoticeTemplateId);
                });

            migrationBuilder.CreateTable(
                name: "BulkImportRows",
                columns: table => new
                {
                    RowId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ErrorMessage = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RawData = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RowNumber = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BulkImportRows", x => x.RowId);
                    table.ForeignKey(
                        name: "FK_BulkImportRows_BulkImportBatches_BatchId",
                        column: x => x.BatchId,
                        principalTable: "BulkImportBatches",
                        principalColumn: "BatchId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BulkImportRows_BatchId",
                table: "BulkImportRows",
                column: "BatchId");
        }
    }
}
