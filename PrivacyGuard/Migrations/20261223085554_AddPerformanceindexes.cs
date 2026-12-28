using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivacyGuard.Migrations
{
    /// <inheritdoc />
    public partial class AddPerformanceindexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_PrivacyRequests_Org_CreatedAt",
                table: "PrivacyRequests",
                columns: new[] { "OrganizationId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PrincipalIdentifiers_Kind_Value",
                table: "PrincipalIdentifiers",
                columns: new[] { "Kind", "Value" })
                .Annotation("SqlServer:Include", new[] { "DataPrincipalId" });

            migrationBuilder.CreateIndex(
                name: "IX_Grievances_Org_CreatedAt",
                table: "Grievances",
                columns: new[] { "OrganizationId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DataPrincipals_Org_CreatedAt",
                table: "DataPrincipals",
                columns: new[] { "OrganizationId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DataPrincipals_Org_ReferenceId",
                table: "DataPrincipals",
                columns: new[] { "OrganizationId", "ReferenceId" });

            migrationBuilder.CreateIndex(
                name: "IX_DataBreachIncidents_Org_CreatedAt",
                table: "DataBreachIncidents",
                columns: new[] { "OrganizationId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ConsentRecords_Org_CreatedAt",
                table: "ConsentRecords",
                columns: new[] { "OrganizationId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ComplianceJobs_Org_CreatedAt",
                table: "ComplianceJobs",
                columns: new[] { "OrganizationId", "CreatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PrivacyRequests_Org_CreatedAt",
                table: "PrivacyRequests");

            migrationBuilder.DropIndex(
                name: "IX_PrincipalIdentifiers_Kind_Value",
                table: "PrincipalIdentifiers");

            migrationBuilder.DropIndex(
                name: "IX_Grievances_Org_CreatedAt",
                table: "Grievances");

            migrationBuilder.DropIndex(
                name: "IX_DataPrincipals_Org_CreatedAt",
                table: "DataPrincipals");

            migrationBuilder.DropIndex(
                name: "IX_DataPrincipals_Org_ReferenceId",
                table: "DataPrincipals");

            migrationBuilder.DropIndex(
                name: "IX_DataBreachIncidents_Org_CreatedAt",
                table: "DataBreachIncidents");

            migrationBuilder.DropIndex(
                name: "IX_ConsentRecords_Org_CreatedAt",
                table: "ConsentRecords");

            migrationBuilder.DropIndex(
                name: "IX_ComplianceJobs_Org_CreatedAt",
                table: "ComplianceJobs");
        }
    }
}
