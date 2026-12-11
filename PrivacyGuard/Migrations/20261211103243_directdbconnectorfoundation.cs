using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivacyGuard.Migrations
{
    /// <inheritdoc />
    public partial class directdbconnectorfoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Host",
                table: "DataSourceConfigs",
                type: "nvarchar(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Port",
                table: "DataSourceConfigs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DatabaseName",
                table: "DataSourceConfigs",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DiscoveryUsername",
                table: "DataSourceConfigs",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExecutionUsername",
                table: "DataSourceConfigs",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TrustServerCertificate",
                table: "DataSourceConfigs",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ServerVersion",
                table: "DataSourceConfigs",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DiscoveryLoginCanWrite",
                table: "DataSourceConfigs",
                type: "bit",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_DataPrincipals_OrganizationId",
                table: "DataPrincipals",
                column: "OrganizationId");

            migrationBuilder.AddForeignKey(
                name: "FK_DataPrincipals_Organizations_OrganizationId",
                table: "DataPrincipals",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "OrganizationId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DataPrincipals_Organizations_OrganizationId",
                table: "DataPrincipals");

            migrationBuilder.DropIndex(
                name: "IX_DataPrincipals_OrganizationId",
                table: "DataPrincipals");

            migrationBuilder.DropColumn(
                name: "Host",
                table: "DataSourceConfigs");

            migrationBuilder.DropColumn(
                name: "Port",
                table: "DataSourceConfigs");

            migrationBuilder.DropColumn(
                name: "DatabaseName",
                table: "DataSourceConfigs");

            migrationBuilder.DropColumn(
                name: "DiscoveryUsername",
                table: "DataSourceConfigs");

            migrationBuilder.DropColumn(
                name: "ExecutionUsername",
                table: "DataSourceConfigs");

            migrationBuilder.DropColumn(
                name: "TrustServerCertificate",
                table: "DataSourceConfigs");

            migrationBuilder.DropColumn(
                name: "ServerVersion",
                table: "DataSourceConfigs");

            migrationBuilder.DropColumn(
                name: "DiscoveryLoginCanWrite",
                table: "DataSourceConfigs");
        }
    }
}
