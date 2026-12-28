using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Infrastructure.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261228174526_AddShipping : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Address_City",
            table: "Orders",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Address_Country",
            table: "Orders",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Address_Name",
            table: "Orders",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Address_PostalCode",
            table: "Orders",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Address_Street",
            table: "Orders",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<byte[]>(
            name: "RowVersion",
            table: "Orders",
            type: "rowversion",
            rowVersion: true,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ShippedAt",
            table: "Orders",
            type: "datetimeoffset",
            nullable: true);

        // Older orders have no address, so nobody can send them. They must not fill the admin's list.
        migrationBuilder.Sql("UPDATE [Orders] SET [ShippedAt] = [CreatedAt]");

        migrationBuilder.CreateIndex(
            name: "IX_Orders_CreatedAt",
            table: "Orders",
            column: "CreatedAt",
            filter: "[ShippedAt] IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Orders_CreatedAt",
            table: "Orders");

        migrationBuilder.DropColumn(
            name: "Address_City",
            table: "Orders");

        migrationBuilder.DropColumn(
            name: "Address_Country",
            table: "Orders");

        migrationBuilder.DropColumn(
            name: "Address_Name",
            table: "Orders");

        migrationBuilder.DropColumn(
            name: "Address_PostalCode",
            table: "Orders");

        migrationBuilder.DropColumn(
            name: "Address_Street",
            table: "Orders");

        migrationBuilder.DropColumn(
            name: "RowVersion",
            table: "Orders");

        migrationBuilder.DropColumn(
            name: "ShippedAt",
            table: "Orders");
    }
}
