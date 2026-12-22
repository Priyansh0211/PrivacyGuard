using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivacyGuard.Migrations
{
    /// <inheritdoc />
    public partial class addingestionandapibridge : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ApiBridgeEndpointUrl",
                table: "DataSourceConfigs",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EncryptedApiBridgeSecret",
                table: "DataSourceConfigs",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ApiBridgeRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataSourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ComplianceJobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ComplianceJobStepId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestType = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    SentAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    AnsweredAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    AffectedRecords = table.Column<int>(type: "int", nullable: false),
                    ResultMessage = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    EncryptedResultData = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApiBridgeRequests", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ApiBridgeRequests_ComplianceJobStepId_SentAtUtc",
                table: "ApiBridgeRequests",
                columns: new[] { "ComplianceJobStepId", "SentAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ApiBridgeRequests");

            migrationBuilder.DropColumn(
                name: "ApiBridgeEndpointUrl",
                table: "DataSourceConfigs");

            migrationBuilder.DropColumn(
                name: "EncryptedApiBridgeSecret",
                table: "DataSourceConfigs");
        }
    }
}
