using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Infrastructure.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261228181007_AddCancelling : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Orders_CreatedAt",
            table: "Orders");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "CancelledAt",
            table: "Orders",
            type: "datetimeoffset",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "UsedDiscount",
            table: "Orders",
            type: "bit",
            nullable: false,
            defaultValue: false);

        // Orders bought before this can only be judged by their prices.
        migrationBuilder.Sql("""
            UPDATE [Orders] SET [UsedDiscount] = 1
            WHERE [TotalPrice] < (SELECT SUM([UnitPrice] * [Quantity]) FROM [OrderItem] WHERE [OrderId] = [Orders].[Id])
            """);

        migrationBuilder.CreateIndex(
            name: "IX_Orders_CreatedAt",
            table: "Orders",
            column: "CreatedAt",
            filter: "[ShippedAt] IS NULL AND [CancelledAt] IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Orders_CreatedAt",
            table: "Orders");

        migrationBuilder.DropColumn(
            name: "CancelledAt",
            table: "Orders");

        migrationBuilder.DropColumn(
            name: "UsedDiscount",
            table: "Orders");

        migrationBuilder.CreateIndex(
            name: "IX_Orders_CreatedAt",
            table: "Orders",
            column: "CreatedAt",
            filter: "[ShippedAt] IS NULL");
    }
}
