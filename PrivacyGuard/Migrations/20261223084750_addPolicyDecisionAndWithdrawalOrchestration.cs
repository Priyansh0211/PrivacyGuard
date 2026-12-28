using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivacyGuard.Migrations
{
    /// <inheritdoc />
    public partial class addPolicyDecisionAndWithdrawalOrchestration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                IF COL_LENGTH('DataProcessors', 'EncryptedWebhookSecret') IS NULL
                    ALTER TABLE [DataProcessors] ADD [EncryptedWebhookSecret] nvarchar(500) NULL;

                IF COL_LENGTH('DataProcessors', 'IsWebhookActive') IS NULL
                    ALTER TABLE [DataProcessors] ADD [IsWebhookActive] bit NOT NULL CONSTRAINT [DF_DataProcessors_IsWebhookActive] DEFAULT CAST(0 AS bit);

                IF COL_LENGTH('DataProcessors', 'TimeoutSeconds') IS NULL
                    ALTER TABLE [DataProcessors] ADD [TimeoutSeconds] int NOT NULL CONSTRAINT [DF_DataProcessors_TimeoutSeconds] DEFAULT 10;

                IF COL_LENGTH('DataProcessors', 'WebhookUrl') IS NULL
                    ALTER TABLE [DataProcessors] ADD [WebhookUrl] nvarchar(500) NULL;
            ");

            migrationBuilder.CreateTable(
                name: "ConsentWithdrawalDispatches",
                columns: table => new
                {
                    DispatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EventId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConsentRecordId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataPrincipalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataProcessorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WithdrawnPurposeIdsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    WithdrawnPurposeCodesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PayloadSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    AttemptCount = table.Column<int>(type: "int", nullable: false),
                    MaxAttempts = table.Column<int>(type: "int", nullable: false),
                    NextAttemptAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastAttemptAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastHttpStatusCode = table.Column<int>(type: "int", nullable: true),
                    LastErrorMessage = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    DeliveredAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    AcknowledgedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ProcessorAckReference = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    ProcessorAckNotes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConsentWithdrawalDispatches", x => x.DispatchId);
                    table.ForeignKey(
                        name: "FK_ConsentWithdrawalDispatches_DataProcessors_DataProcessorId",
                        column: x => x.DataProcessorId,
                        principalTable: "DataProcessors",
                        principalColumn: "DataProcessorId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PolicyEvaluationLogs",
                columns: table => new
                {
                    EvaluationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataPrincipalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConsentPurposeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PurposeCode = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Operation = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Decision = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ReasonCode = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    MatchedConsentRecordId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    MatchedReceiptId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    RequestedBySystem = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    EvidenceHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    EvaluatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PolicyEvaluationLogs", x => x.EvaluationId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ConsentWithdrawalDispatches_DataProcessorId",
                table: "ConsentWithdrawalDispatches",
                column: "DataProcessorId");

            migrationBuilder.CreateIndex(
                name: "IX_ConsentWithdrawalDispatches_EventId",
                table: "ConsentWithdrawalDispatches",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ConsentWithdrawalDispatches_OrganizationId_ConsentRecordId",
                table: "ConsentWithdrawalDispatches",
                columns: new[] { "OrganizationId", "ConsentRecordId" });

            migrationBuilder.CreateIndex(
                name: "IX_ConsentWithdrawalDispatches_Status_NextAttemptAtUtc",
                table: "ConsentWithdrawalDispatches",
                columns: new[] { "Status", "NextAttemptAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PolicyEvaluationLogs_OrganizationId_DataPrincipalId_EvaluatedAtUtc",
                table: "PolicyEvaluationLogs",
                columns: new[] { "OrganizationId", "DataPrincipalId", "EvaluatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ConsentWithdrawalDispatches");

            migrationBuilder.DropTable(
                name: "PolicyEvaluationLogs");

            migrationBuilder.DropColumn(
                name: "EncryptedWebhookSecret",
                table: "DataProcessors");

            migrationBuilder.DropColumn(
                name: "IsWebhookActive",
                table: "DataProcessors");

            migrationBuilder.DropColumn(
                name: "TimeoutSeconds",
                table: "DataProcessors");

            migrationBuilder.DropColumn(
                name: "WebhookUrl",
                table: "DataProcessors");
        }
    }
}