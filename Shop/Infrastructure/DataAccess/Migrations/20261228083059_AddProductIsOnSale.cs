using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Infrastructure.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261228083059_AddProductIsOnSale : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsOnSale",
            table: "Products",
            type: "bit",
            nullable: false,
            defaultValue: true); // what is in the shop today stays on sale
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "IsOnSale",
            table: "Products");
    }
}
