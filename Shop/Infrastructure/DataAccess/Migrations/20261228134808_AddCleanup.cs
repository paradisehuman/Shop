using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Infrastructure.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261228134808_AddCleanup : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_BasketItem_Baskets_BasketId",
            table: "BasketItem");

        // Items that were removed from their basket. Until now, their rows stayed behind.
        migrationBuilder.Sql("DELETE FROM BasketItem WHERE BasketId IS NULL");

        migrationBuilder.AlterColumn<Guid>(
            name: "BasketId",
            table: "BasketItem",
            type: "uniqueidentifier",
            nullable: false,
            oldClrType: typeof(Guid),
            oldType: "uniqueidentifier",
            oldNullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_InboxMessages_HandledOn",
            table: "InboxMessages",
            column: "HandledOn");

        migrationBuilder.AddForeignKey(
            name: "FK_BasketItem_Baskets_BasketId",
            table: "BasketItem",
            column: "BasketId",
            principalTable: "Baskets",
            principalColumn: "Id",
            onDelete: ReferentialAction.Cascade);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_BasketItem_Baskets_BasketId",
            table: "BasketItem");

        migrationBuilder.DropIndex(
            name: "IX_InboxMessages_HandledOn",
            table: "InboxMessages");

        migrationBuilder.AlterColumn<Guid>(
            name: "BasketId",
            table: "BasketItem",
            type: "uniqueidentifier",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uniqueidentifier");

        migrationBuilder.AddForeignKey(
            name: "FK_BasketItem_Baskets_BasketId",
            table: "BasketItem",
            column: "BasketId",
            principalTable: "Baskets",
            principalColumn: "Id");
    }
}
