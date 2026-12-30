using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivacyGuard.Migrations
{
    /// <inheritdoc />
    public partial class AddDataSharingModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DataSharingRequests",
                columns: table => new
                {
                    DataSharingRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReferenceNumber = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    SharingType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    RequestedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceDepartment = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    RecipientDataProcessorId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RecipientName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    RecipientContactEmail = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ConsentPurposeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataPrincipalId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PurposeDescription = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    ProposedUse = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    DataCategoriesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RequestedFieldsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    MinimizedFieldsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RelevantSystemsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PolicyEvaluationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PolicyDecision = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    PolicyReasonCode = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    PolicyReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    CurrentApprovalStage = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ValidUntilUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataSharingRequests", x => x.DataSharingRequestId);
                    table.ForeignKey(
                        name: "FK_DataSharingRequests_DataProcessors_RecipientDataProcessorId",
                        column: x => x.RecipientDataProcessorId,
                        principalTable: "DataProcessors",
                        principalColumn: "DataProcessorId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DataSharingRequests_Users_RequestedByUserId",
                        column: x => x.RequestedByUserId,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DisclosureRecords",
                columns: table => new
                {
                    DisclosureRecordId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataSharingRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DisclosureReference = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    SharingType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    SourceDepartment = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    RecipientDataProcessorId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RecipientName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    FieldsDisclosedJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EstimatedRecordCount = table.Column<int>(type: "int", nullable: false),
                    TransmissionChannel = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DisclosedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DisclosedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DisclosureRecords", x => x.DisclosureRecordId);
                    table.ForeignKey(
                        name: "FK_DisclosureRecords_DataSharingRequests_DataSharingRequestId",
                        column: x => x.DataSharingRequestId,
                        principalTable: "DataSharingRequests",
                        principalColumn: "DataSharingRequestId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SharingApprovals",
                columns: table => new
                {
                    SharingApprovalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataSharingRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApprovalStage = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    StageOrder = table.Column<int>(type: "int", nullable: false),
                    AssignedApproverUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Decision = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Remarks = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    EscalatedToUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SharingApprovals", x => x.SharingApprovalId);
                    table.ForeignKey(
                        name: "FK_SharingApprovals_DataSharingRequests_DataSharingRequestId",
                        column: x => x.DataSharingRequestId,
                        principalTable: "DataSharingRequests",
                        principalColumn: "DataSharingRequestId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DisclosureEvidences",
                columns: table => new
                {
                    DisclosureEvidenceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataSharingRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DisclosureRecordId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PolicyEvaluationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    FinalDecision = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ApprovalChainSnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    FieldsSharedSnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DisclosedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsAcknowledgedByRecipient = table.Column<bool>(type: "bit", nullable: false),
                    RecipientAckReference = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    RecipientAckNotes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RecipientAcknowledgedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EvidenceSha256Hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DisclosureEvidences", x => x.DisclosureEvidenceId);
                    table.ForeignKey(
                        name: "FK_DisclosureEvidences_DisclosureRecords_DisclosureRecordId",
                        column: x => x.DisclosureRecordId,
                        principalTable: "DisclosureRecords",
                        principalColumn: "DisclosureRecordId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DataSharingRequests_OrganizationId_ReferenceNumber",
                table: "DataSharingRequests",
                columns: new[] { "OrganizationId", "ReferenceNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DataSharingRequests_OrganizationId_Status_CreatedAtUtc",
                table: "DataSharingRequests",
                columns: new[] { "OrganizationId", "Status", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_DataSharingRequests_RecipientDataProcessorId",
                table: "DataSharingRequests",
                column: "RecipientDataProcessorId");

            migrationBuilder.CreateIndex(
                name: "IX_DataSharingRequests_RequestedByUserId",
                table: "DataSharingRequests",
                column: "RequestedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_DisclosureEvidences_DisclosureRecordId",
                table: "DisclosureEvidences",
                column: "DisclosureRecordId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DisclosureEvidences_OrganizationId_DataSharingRequestId",
                table: "DisclosureEvidences",
                columns: new[] { "OrganizationId", "DataSharingRequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_DisclosureRecords_DataSharingRequestId",
                table: "DisclosureRecords",
                column: "DataSharingRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_DisclosureRecords_OrganizationId_DisclosureReference",
                table: "DisclosureRecords",
                columns: new[] { "OrganizationId", "DisclosureReference" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DisclosureRecords_OrganizationId_SharingType_DisclosedAtUtc",
                table: "DisclosureRecords",
                columns: new[] { "OrganizationId", "SharingType", "DisclosedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SharingApprovals_DataSharingRequestId",
                table: "SharingApprovals",
                column: "DataSharingRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_SharingApprovals_OrganizationId_DataSharingRequestId_StageOrder",
                table: "SharingApprovals",
                columns: new[] { "OrganizationId", "DataSharingRequestId", "StageOrder" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DisclosureEvidences");

            migrationBuilder.DropTable(
                name: "SharingApprovals");

            migrationBuilder.DropTable(
                name: "DisclosureRecords");

            migrationBuilder.DropTable(
                name: "DataSharingRequests");
        }
    }
}
