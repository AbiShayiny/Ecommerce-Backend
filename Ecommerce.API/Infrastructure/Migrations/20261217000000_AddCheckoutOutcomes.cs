using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations;

public partial class AddCheckoutOutcomes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "CheckoutOutcomes", schema: "dbo",
            columns: table => new
            {
                BuyerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CheckoutKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RequestFingerprint = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                ResponseJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CheckoutOutcomes", row => new { row.BuyerUserId, row.CheckoutKey });
                table.ForeignKey("FK_CheckoutOutcomes_AspNetUsers_BuyerUserId", row => row.BuyerUserId,
                    "AspNetUsers", "Id", onDelete: ReferentialAction.Restrict);
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Checkout outcome records must not be discarded by rollback.");
}
