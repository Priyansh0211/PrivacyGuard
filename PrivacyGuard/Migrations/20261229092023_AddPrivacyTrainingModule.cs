using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivacyGuard.Migrations
{
    /// <inheritdoc />
    public partial class AddPrivacyTrainingModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "ExternalReferenceId",
                table: "DataPrincipals",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.CreateTable(
                name: "TrainingCourses",
                columns: table => new
                {
                    TrainingCourseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Topic = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ContentBody = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ContentUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Version = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    TargetAudience = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    TargetRoleId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TargetDepartment = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    IsMandatory = table.Column<bool>(type: "bit", nullable: false),
                    DefaultDueDays = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PublishedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TrainingCourses", x => x.TrainingCourseId);
                    table.ForeignKey(
                        name: "FK_TrainingCourses_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "OrganizationId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TrainingCourses_Roles_TargetRoleId",
                        column: x => x.TargetRoleId,
                        principalTable: "Roles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TrainingCourses_Users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TrainingAssignments",
                columns: table => new
                {
                    TrainingAssignmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TrainingCourseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssignedUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssignedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssignedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DueDateUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TrainingAssignments", x => x.TrainingAssignmentId);
                    table.ForeignKey(
                        name: "FK_TrainingAssignments_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "OrganizationId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TrainingAssignments_TrainingCourses_TrainingCourseId",
                        column: x => x.TrainingCourseId,
                        principalTable: "TrainingCourses",
                        principalColumn: "TrainingCourseId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TrainingAssignments_Users_AssignedByUserId",
                        column: x => x.AssignedByUserId,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TrainingAssignments_Users_AssignedUserId",
                        column: x => x.AssignedUserId,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TrainingQuizzes",
                columns: table => new
                {
                    TrainingQuizId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TrainingCourseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    QuestionsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PassingScore = table.Column<int>(type: "int", nullable: false),
                    MaxAttempts = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TrainingQuizzes", x => x.TrainingQuizId);
                    table.ForeignKey(
                        name: "FK_TrainingQuizzes_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "OrganizationId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TrainingQuizzes_TrainingCourses_TrainingCourseId",
                        column: x => x.TrainingCourseId,
                        principalTable: "TrainingCourses",
                        principalColumn: "TrainingCourseId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TrainingCertificates",
                columns: table => new
                {
                    TrainingCertificateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TrainingAssignmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TrainingCourseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CertificateNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    VerificationCode = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IssuedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    CertificateUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TrainingCertificates", x => x.TrainingCertificateId);
                    table.ForeignKey(
                        name: "FK_TrainingCertificates_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "OrganizationId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TrainingCertificates_TrainingAssignments_TrainingAssignmentId",
                        column: x => x.TrainingAssignmentId,
                        principalTable: "TrainingAssignments",
                        principalColumn: "TrainingAssignmentId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TrainingCertificates_TrainingCourses_TrainingCourseId",
                        column: x => x.TrainingCourseId,
                        principalTable: "TrainingCourses",
                        principalColumn: "TrainingCourseId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TrainingCertificates_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TrainingProgresses",
                columns: table => new
                {
                    TrainingProgressId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TrainingAssignmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProgressPercentage = table.Column<int>(type: "int", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastActivityAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TrainingProgresses", x => x.TrainingProgressId);
                    table.ForeignKey(
                        name: "FK_TrainingProgresses_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "OrganizationId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TrainingProgresses_TrainingAssignments_TrainingAssignmentId",
                        column: x => x.TrainingAssignmentId,
                        principalTable: "TrainingAssignments",
                        principalColumn: "TrainingAssignmentId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TrainingAttempts",
                columns: table => new
                {
                    TrainingAttemptId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TrainingQuizId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TrainingAssignmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AttemptNumber = table.Column<int>(type: "int", nullable: false),
                    AnswersJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Score = table.Column<int>(type: "int", nullable: false),
                    IsPassed = table.Column<bool>(type: "bit", nullable: false),
                    AttemptedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TrainingAttempts", x => x.TrainingAttemptId);
                    table.ForeignKey(
                        name: "FK_TrainingAttempts_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "OrganizationId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TrainingAttempts_TrainingAssignments_TrainingAssignmentId",
                        column: x => x.TrainingAssignmentId,
                        principalTable: "TrainingAssignments",
                        principalColumn: "TrainingAssignmentId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TrainingAttempts_TrainingQuizzes_TrainingQuizId",
                        column: x => x.TrainingQuizId,
                        principalTable: "TrainingQuizzes",
                        principalColumn: "TrainingQuizId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TrainingAttempts_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TrainingAssignments_AssignedByUserId",
                table: "TrainingAssignments",
                column: "AssignedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TrainingAssignments_AssignedUserId",
                table: "TrainingAssignments",
                column: "AssignedUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TrainingAssignments_OrganizationId_AssignedUserId_Status_DueDateUtc",
                table: "TrainingAssignments",
                columns: new[] { "OrganizationId", "AssignedUserId", "Status", "DueDateUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_TrainingAssignments_OrganizationId_TrainingCourseId_AssignedUserId",
                table: "TrainingAssignments",
                columns: new[] { "OrganizationId", "TrainingCourseId", "AssignedUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TrainingAssignments_TrainingCourseId",
                table: "TrainingAssignments",
                column: "TrainingCourseId");

            migrationBuilder.CreateIndex(
                name: "IX_TrainingAttempts_OrganizationId_TrainingQuizId_TrainingAssignmentId_AttemptNumber",
                table: "TrainingAttempts",
                columns: new[] { "OrganizationId", "TrainingQuizId", "TrainingAssignmentId", "AttemptNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TrainingAttempts_TrainingAssignmentId",
                table: "TrainingAttempts",
                column: "TrainingAssignmentId");

            migrationBuilder.CreateIndex(
                name: "IX_TrainingAttempts_TrainingQuizId",
                table: "TrainingAttempts",
                column: "TrainingQuizId");

            migrationBuilder.CreateIndex(
                name: "IX_TrainingAttempts_UserId",
                table: "TrainingAttempts",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_TrainingCertificates_OrganizationId_CertificateNumber",
                table: "TrainingCertificates",
                columns: new[] { "OrganizationId", "CertificateNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TrainingCertificates_OrganizationId_VerificationCode",
                table: "TrainingCertificates",
                columns: new[] { "OrganizationId", "VerificationCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TrainingCertificates_TrainingAssignmentId",
                table: "TrainingCertificates",
                column: "TrainingAssignmentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TrainingCertificates_TrainingCourseId",
                table: "TrainingCertificates",
                column: "TrainingCourseId");

            migrationBuilder.CreateIndex(
                name: "IX_TrainingCertificates_UserId",
                table: "TrainingCertificates",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_TrainingCourses_CreatedByUserId",
                table: "TrainingCourses",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TrainingCourses_OrganizationId_Status_IsMandatory",
                table: "TrainingCourses",
                columns: new[] { "OrganizationId", "Status", "IsMandatory" });

            migrationBuilder.CreateIndex(
                name: "IX_TrainingCourses_OrganizationId_Title_Version",
                table: "TrainingCourses",
                columns: new[] { "OrganizationId", "Title", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TrainingCourses_TargetRoleId",
                table: "TrainingCourses",
                column: "TargetRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_TrainingProgresses_OrganizationId_TrainingAssignmentId",
                table: "TrainingProgresses",
                columns: new[] { "OrganizationId", "TrainingAssignmentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TrainingProgresses_TrainingAssignmentId",
                table: "TrainingProgresses",
                column: "TrainingAssignmentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TrainingQuizzes_OrganizationId_TrainingCourseId_IsActive",
                table: "TrainingQuizzes",
                columns: new[] { "OrganizationId", "TrainingCourseId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_TrainingQuizzes_TrainingCourseId",
                table: "TrainingQuizzes",
                column: "TrainingCourseId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TrainingAttempts");

            migrationBuilder.DropTable(
                name: "TrainingCertificates");

            migrationBuilder.DropTable(
                name: "TrainingProgresses");

            migrationBuilder.DropTable(
                name: "TrainingQuizzes");

            migrationBuilder.DropTable(
                name: "TrainingAssignments");

            migrationBuilder.DropTable(
                name: "TrainingCourses");

            migrationBuilder.AlterColumn<string>(
                name: "ExternalReferenceId",
                table: "DataPrincipals",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100,
                oldNullable: true);
        }
    }
}
