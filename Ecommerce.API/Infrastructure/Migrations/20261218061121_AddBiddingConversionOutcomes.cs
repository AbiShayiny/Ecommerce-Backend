using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations;

public sealed partial class AddBiddingConversionOutcomes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "BiddingConversionOutcomes", schema: "dbo",
            columns: table => new
            {
                BuyerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                IdempotencyKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RequestId = table.Column<long>(type: "bigint", nullable: false),
                RequestFingerprint = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false),
                ResponseJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BiddingConversionOutcomes", row => new { row.BuyerUserId, row.IdempotencyKey });
                table.ForeignKey("FK_BiddingConversionOutcomes_AspNetUsers_BuyerUserId", row => row.BuyerUserId,
                    "AspNetUsers", "Id", onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex("IX_BiddingConversionOutcomes_BuyerUserId_RequestId",
            "BiddingConversionOutcomes", new[] { "BuyerUserId", "RequestId" }, schema: "dbo");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Bidding conversion outcomes must not be discarded by rollback.");
}
