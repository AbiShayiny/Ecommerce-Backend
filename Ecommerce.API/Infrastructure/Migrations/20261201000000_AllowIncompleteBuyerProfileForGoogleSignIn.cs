using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AllowIncompleteBuyerProfileForGoogleSignIn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var column in new[] { "FullName", "Phone", "Address", "District" })
            {
                migrationBuilder.AlterColumn<string>(
                    name: column,
                    table: "Buyers",
                    type: "nvarchar(max)",
                    nullable: true,
                    oldClrType: typeof(string),
                    oldType: "nvarchar(max)");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // A lossless rollback requires real values in all four columns for every
            // Buyer. Hold the table lock through the rollback transaction so a new
            // incomplete profile cannot be written after this check.
            migrationBuilder.Sql("""
                IF EXISTS (
                    SELECT 1 FROM [Buyers] WITH (TABLOCKX, HOLDLOCK)
                    WHERE [FullName] IS NULL OR [Phone] IS NULL
                       OR [Address] IS NULL OR [District] IS NULL
                )
                BEGIN
                    THROW 51000, 'Buyer profile rollback requires real values for FullName, Phone, Address, and District on every Buyer.', 1;
                END;
                """);

            foreach (var column in new[] { "FullName", "Phone", "Address", "District" })
            {
                migrationBuilder.AlterColumn<string>(
                    name: column,
                    table: "Buyers",
                    type: "nvarchar(max)",
                    nullable: false,
                    oldClrType: typeof(string),
                    oldType: "nvarchar(max)",
                    oldNullable: true);
            }
        }
    }
}
