using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivacyGuard.Migrations
{
    /// <inheritdoc />
    public partial class AddVendorGovernanceModule : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Extend existing DataProcessors table for Vendor Registry
            migrationBuilder.AddColumn<string>(
                name: "ServiceDescription",
                table: "DataProcessors",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProcessingPurposeSummary",
                table: "DataProcessors",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SharedDataCategoriesJson",
                table: "DataProcessors",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ConnectedSystemsJson",
                table: "DataProcessors",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PrimaryContactName",
                table: "DataProcessors",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PrimaryContactEmail",
                table: "DataProcessors",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "BusinessOwnerUserId",
                table: "DataProcessors",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LifecycleStatus",
                table: "DataProcessors",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "Active");

            migrationBuilder.AddColumn<string>(
                name: "CurrentRiskLevel",
                table: "DataProcessors",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "Unassessed");

            migrationBuilder.AddColumn<int>(
                name: "LatestRiskScore",
                table: "DataProcessors",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextPeriodicReviewDateUtc",
                table: "DataProcessors",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAtUtc",
                table: "DataProcessors",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "GETUTCDATE()");

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAtUtc",
                table: "DataProcessors",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "GETUTCDATE()");

            migrationBuilder.CreateIndex(
                name: "IX_DataProcessors_BusinessOwnerUserId",
                table: "DataProcessors",
                column: "BusinessOwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_DataProcessors_OrganizationId_LifecycleStatus",
                table: "DataProcessors",
                columns: new[] { "OrganizationId", "LifecycleStatus" });

            migrationBuilder.AddForeignKey(
                name: "FK_DataProcessors_Users_BusinessOwnerUserId",
                table: "DataProcessors",
                column: "BusinessOwnerUserId",
                principalTable: "Users",
                principalColumn: "UserId",
                onDelete: ReferentialAction.Restrict);

            // 2. VendorRiskAssessments
            migrationBuilder.CreateTable(
                name: "VendorRiskAssessments",
                columns: table => new
                {
                    VendorRiskAssessmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataProcessorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssessmentTitle = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    QuestionnaireJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RiskScore = table.Column<int>(type: "int", nullable: false),
                    RiskLevel = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    SupportingEvidenceJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    SubmittedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssignedReviewerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReviewerComments = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    ReviewedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VendorRiskAssessments", x => x.VendorRiskAssessmentId);
                    table.ForeignKey(
                        name: "FK_VendorRiskAssessments_DataProcessors_DataProcessorId",
                        column: x => x.DataProcessorId,
                        principalTable: "DataProcessors",
                        principalColumn: "DataProcessorId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VendorRiskAssessments_Users_AssignedReviewerUserId",
                        column: x => x.AssignedReviewerUserId,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VendorRiskAssessments_Users_SubmittedByUserId",
                        column: x => x.SubmittedByUserId,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VendorRiskAssessments_AssignedReviewerUserId",
                table: "VendorRiskAssessments",
                column: "AssignedReviewerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_VendorRiskAssessments_DataProcessorId",
                table: "VendorRiskAssessments",
                column: "DataProcessorId");

            migrationBuilder.CreateIndex(
                name: "IX_VendorRiskAssessments_OrganizationId_DataProcessorId_Status",
                table: "VendorRiskAssessments",
                columns: new[] { "OrganizationId", "DataProcessorId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_VendorRiskAssessments_SubmittedByUserId",
                table: "VendorRiskAssessments",
                column: "SubmittedByUserId");

            // 3. SubProcessors
            migrationBuilder.CreateTable(
                name: "SubProcessors",
                columns: table => new
                {
                    SubProcessorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ParentDataProcessorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    LegalName = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    Country = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    DataLeavesIndia = table.Column<bool>(type: "bit", nullable: false),
                    ServiceProvided = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    DataAccessDetails = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    ApprovalStatus = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    ReviewHistoryJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    LastReviewedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubProcessors", x => x.SubProcessorId);
                    table.ForeignKey(
                        name: "FK_SubProcessors_DataProcessors_ParentDataProcessorId",
                        column: x => x.ParentDataProcessorId,
                        principalTable: "DataProcessors",
                        principalColumn: "DataProcessorId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SubProcessors_OrganizationId_ParentDataProcessorId",
                table: "SubProcessors",
                columns: new[] { "OrganizationId", "ParentDataProcessorId" });

            migrationBuilder.CreateIndex(
                name: "IX_SubProcessors_ParentDataProcessorId",
                table: "SubProcessors",
                column: "ParentDataProcessorId");

            // 4. VendorContracts
            migrationBuilder.CreateTable(
                name: "VendorContracts",
                columns: table => new
                {
                    VendorContractId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataProcessorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ContractNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ContractType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    HasDpaExecuted = table.Column<bool>(type: "bit", nullable: false),
                    EffectiveDateUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpiryDateUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    AutoRenew = table.Column<bool>(type: "bit", nullable: false),
                    RenewalNoticeDays = table.Column<int>(type: "int", nullable: false),
                    ObligationsJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DocumentReferenceUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    LastRenewalAlertSentAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VendorContracts", x => x.VendorContractId);
                    table.ForeignKey(
                        name: "FK_VendorContracts_DataProcessors_DataProcessorId",
                        column: x => x.DataProcessorId,
                        principalTable: "DataProcessors",
                        principalColumn: "DataProcessorId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VendorContracts_DataProcessorId",
                table: "VendorContracts",
                column: "DataProcessorId");

            migrationBuilder.CreateIndex(
                name: "IX_VendorContracts_OrganizationId_Status_ExpiryDateUtc",
                table: "VendorContracts",
                columns: new[] { "OrganizationId", "Status", "ExpiryDateUtc" });

            // 5. VendorReviews
            migrationBuilder.CreateTable(
                name: "VendorReviews",
                columns: table => new
                {
                    VendorReviewId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataProcessorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReviewType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ScheduledDateUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedDateUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Outcome = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    TrackedIssuesJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SummaryNotes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VendorReviews", x => x.VendorReviewId);
                    table.ForeignKey(
                        name: "FK_VendorReviews_DataProcessors_DataProcessorId",
                        column: x => x.DataProcessorId,
                        principalTable: "DataProcessors",
                        principalColumn: "DataProcessorId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VendorReviews_Users_ReviewerUserId",
                        column: x => x.ReviewerUserId,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VendorReviews_DataProcessorId",
                table: "VendorReviews",
                column: "DataProcessorId");

            migrationBuilder.CreateIndex(
                name: "IX_VendorReviews_OrganizationId_Status_ScheduledDateUtc",
                table: "VendorReviews",
                columns: new[] { "OrganizationId", "Status", "ScheduledDateUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_VendorReviews_ReviewerUserId",
                table: "VendorReviews",
                column: "ReviewerUserId");

            // 6. VendorOffboardings
            migrationBuilder.CreateTable(
                name: "VendorOffboardings",
                columns: table => new
                {
                    VendorOffboardingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DataProcessorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    InitiatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    ApiKeysAndWebhooksRevoked = table.Column<bool>(type: "bit", nullable: false),
                    SystemAccessClosed = table.Column<bool>(type: "bit", nullable: false),
                    AccessClosedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DataDispositionAction = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    DeletionEvidenceUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    DeletionCertificateSha256 = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    DataDeletionVerifiedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    VerifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ClosureNotes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VendorOffboardings", x => x.VendorOffboardingId);
                    table.ForeignKey(
                        name: "FK_VendorOffboardings_DataProcessors_DataProcessorId",
                        column: x => x.DataProcessorId,
                        principalTable: "DataProcessors",
                        principalColumn: "DataProcessorId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VendorOffboardings_Users_InitiatedByUserId",
                        column: x => x.InitiatedByUserId,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VendorOffboardings_Users_VerifiedByUserId",
                        column: x => x.VerifiedByUserId,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VendorOffboardings_DataProcessorId",
                table: "VendorOffboardings",
                column: "DataProcessorId");

            migrationBuilder.CreateIndex(
                name: "IX_VendorOffboardings_InitiatedByUserId",
                table: "VendorOffboardings",
                column: "InitiatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_VendorOffboardings_OrganizationId_DataProcessorId_Status",
                table: "VendorOffboardings",
                columns: new[] { "OrganizationId", "DataProcessorId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_VendorOffboardings_VerifiedByUserId",
                table: "VendorOffboardings",
                column: "VerifiedByUserId");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "VendorOffboardings");
            migrationBuilder.DropTable(name: "VendorReviews");
            migrationBuilder.DropTable(name: "VendorContracts");
            migrationBuilder.DropTable(name: "SubProcessors");
            migrationBuilder.DropTable(name: "VendorRiskAssessments");

            migrationBuilder.DropForeignKey(name: "FK_DataProcessors_Users_BusinessOwnerUserId", table: "DataProcessors");
            migrationBuilder.DropIndex(name: "IX_DataProcessors_BusinessOwnerUserId", table: "DataProcessors");
            migrationBuilder.DropIndex(name: "IX_DataProcessors_OrganizationId_LifecycleStatus", table: "DataProcessors");

            migrationBuilder.DropColumn(name: "ServiceDescription", table: "DataProcessors");
            migrationBuilder.DropColumn(name: "ProcessingPurposeSummary", table: "DataProcessors");
            migrationBuilder.DropColumn(name: "SharedDataCategoriesJson", table: "DataProcessors");
            migrationBuilder.DropColumn(name: "ConnectedSystemsJson", table: "DataProcessors");
            migrationBuilder.DropColumn(name: "PrimaryContactName", table: "DataProcessors");
            migrationBuilder.DropColumn(name: "PrimaryContactEmail", table: "DataProcessors");
            migrationBuilder.DropColumn(name: "BusinessOwnerUserId", table: "DataProcessors");
            migrationBuilder.DropColumn(name: "LifecycleStatus", table: "DataProcessors");
            migrationBuilder.DropColumn(name: "CurrentRiskLevel", table: "DataProcessors");
            migrationBuilder.DropColumn(name: "LatestRiskScore", table: "DataProcessors");
            migrationBuilder.DropColumn(name: "NextPeriodicReviewDateUtc", table: "DataProcessors");
            migrationBuilder.DropColumn(name: "CreatedAtUtc", table: "DataProcessors");
            migrationBuilder.DropColumn(name: "UpdatedAtUtc", table: "DataProcessors");
        }
    }
}
