using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddBasketReservations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Nothing recorded when existing baskets were last changed, so their time starts at this upgrade.
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastChangedAt",
                table: "Baskets",
                type: "datetimeoffset",
                nullable: false,
                defaultValueSql: "TODATETIMEOFFSET(SYSUTCDATETIME(), 0)");

            // Until now, every item in a basket was taken out of stock.
            migrationBuilder.AddColumn<bool>(
                name: "IsReserved",
                table: "BasketItem",
                type: "bit",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastChangedAt",
                table: "Baskets");

            migrationBuilder.DropColumn(
                name: "IsReserved",
                table: "BasketItem");
        }
    }
}
