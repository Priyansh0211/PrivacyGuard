using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PrivacyGuard.Migrations
{
    /// <summary>
    /// DataPrincipal.ExternalReferenceId came in with the 23-Dec policy / withdrawal work, but no migration
    /// created the column. This adds it only when it is missing, so it is safe on every database
    /// (one that already has the column is left as it is).
    /// </summary>
    public partial class EnsureDataPrincipalExternalReferenceId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF COL_LENGTH('dbo.DataPrincipals', 'ExternalReferenceId') IS NULL
    ALTER TABLE [dbo].[DataPrincipals] ADD [ExternalReferenceId] nvarchar(100) NULL;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing: the column may have existed before this migration, and it can hold data.
        }
    }
}
