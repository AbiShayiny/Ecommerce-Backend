using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations;

public partial class AddProductBrand : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "Brand", table: "Product", type: "nvarchar(500)", maxLength: 500, nullable: true);
        migrationBuilder.Sql("""
            UPDATE p SET Brand = b.Brand
            FROM dbo.Product AS p
            JOIN (
                SELECT ProductId, MIN(LTRIM(RTRIM([Value]))) AS Brand
                FROM dbo.ProductSpecification
                WHERE LOWER(LTRIM(RTRIM([Key]))) = N'brand'
                  AND NULLIF(LTRIM(RTRIM([Value])), N'') IS NOT NULL
                GROUP BY ProductId
                HAVING COUNT(DISTINCT LOWER(LTRIM(RTRIM([Value])))) = 1
            ) AS b ON b.ProductId = p.Id
            WHERE p.Brand IS NULL;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
        => migrationBuilder.DropColumn(name: "Brand", table: "Product");
}
