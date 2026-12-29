using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Infrastructure.DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261229173017_RefundCancelledOrders : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Cancelling a paid order didn't return the money until now. The background job sends it back after the start.
        migrationBuilder.Sql("""
            DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();
            UPDATE [Payments] SET [Status] = N'Returning', [ReturningSince] = @now, [NextTryOn] = @now
            WHERE [Status] = N'Completed' AND [Id] IN (SELECT [PaymentId] FROM [Orders] WHERE [CancelledAt] IS NOT NULL)
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Money that went back stays there.
    }
}
