using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivacyGuard.Migrations
{
    /// <inheritdoc />
    public partial class addDirectDbWithdrawalChannel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "DataProcessorId",
                table: "ConsentWithdrawalDispatches",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AddColumn<string>(
                name: "Channel",
                table: "ConsentWithdrawalDispatches",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "DataSourceId",
                table: "ConsentWithdrawalDispatches",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ConsentWithdrawalDispatches_DataSourceId",
                table: "ConsentWithdrawalDispatches",
                column: "DataSourceId");

            migrationBuilder.AddForeignKey(
                name: "FK_ConsentWithdrawalDispatches_DataSourceConfigs_DataSourceId",
                table: "ConsentWithdrawalDispatches",
                column: "DataSourceId",
                principalTable: "DataSourceConfigs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ConsentWithdrawalDispatches_DataSourceConfigs_DataSourceId",
                table: "ConsentWithdrawalDispatches");

            migrationBuilder.DropIndex(
                name: "IX_ConsentWithdrawalDispatches_DataSourceId",
                table: "ConsentWithdrawalDispatches");

            migrationBuilder.DropColumn(
                name: "Channel",
                table: "ConsentWithdrawalDispatches");

            migrationBuilder.DropColumn(
                name: "DataSourceId",
                table: "ConsentWithdrawalDispatches");

            migrationBuilder.AlterColumn<Guid>(
                name: "DataProcessorId",
                table: "ConsentWithdrawalDispatches",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);
        }
    }
}
