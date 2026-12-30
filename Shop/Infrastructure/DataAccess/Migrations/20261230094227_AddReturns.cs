using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Infrastructure.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261230094227_AddReturns : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "OrderReturns",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                ArrivedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                NextTryOn = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OrderReturns", x => x.Id);
                table.ForeignKey(
                    name: "FK_OrderReturns_Orders_OrderId",
                    column: x => x.OrderId,
                    principalTable: "Orders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "ReturnItem",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ProductTitle = table.Column<string>(type: "nvarchar(max)", nullable: false),
                UnitPrice = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                Quantity = table.Column<int>(type: "int", nullable: false),
                ReturnId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReturnItem", x => x.Id);
                table.ForeignKey(
                    name: "FK_ReturnItem_OrderReturns_ReturnId",
                    column: x => x.ReturnId,
                    principalTable: "OrderReturns",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_OrderReturns_OrderId",
            table: "OrderReturns",
            column: "OrderId");

        migrationBuilder.CreateIndex(
            name: "IX_OrderReturns_Status",
            table: "OrderReturns",
            column: "Status");

        migrationBuilder.CreateIndex(
            name: "IX_ReturnItem_ReturnId",
            table: "ReturnItem",
            column: "ReturnId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ReturnItem");

        migrationBuilder.DropTable(
            name: "OrderReturns");
    }
}
