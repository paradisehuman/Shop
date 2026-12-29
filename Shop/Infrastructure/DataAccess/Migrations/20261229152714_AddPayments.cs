using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Infrastructure.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261229152714_AddPayments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "PaymentId",
            table: "Orders",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "Payments",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CustomerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                BasketId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                Address_Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Address_Street = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Address_PostalCode = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Address_City = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Address_Country = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                EndsAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ReturningSince = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                NextTryOn = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Payments", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Orders_PaymentId",
            table: "Orders",
            column: "PaymentId",
            unique: true,
            filter: "[PaymentId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Payments_CustomerId",
            table: "Payments",
            column: "CustomerId",
            unique: true,
            filter: "[Status] = 'Open'");

        migrationBuilder.CreateIndex(
            name: "IX_Payments_Status",
            table: "Payments",
            column: "Status");

        migrationBuilder.AddForeignKey(
            name: "FK_Orders_Payments_PaymentId",
            table: "Orders",
            column: "PaymentId",
            principalTable: "Payments",
            principalColumn: "Id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_Orders_Payments_PaymentId",
            table: "Orders");

        migrationBuilder.DropTable(
            name: "Payments");

        migrationBuilder.DropIndex(
            name: "IX_Orders_PaymentId",
            table: "Orders");

        migrationBuilder.DropColumn(
            name: "PaymentId",
            table: "Orders");
    }
}
