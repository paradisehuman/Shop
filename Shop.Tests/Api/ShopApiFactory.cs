using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Shop.Controllers;
using Shop.Infrastructure.DataAccess;
using Testcontainers.MsSql;
using Testcontainers.RabbitMq;

namespace Shop.Tests.Api;

/// <summary>Starts the real app against SQL Server and RabbitMQ in containers. Needs Docker.</summary>
public class ShopApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string AdminEmail = "admin@example.com";
    private const string AdminPassword = "only for these tests";
    private HttpClient? _admin;

    private readonly MsSqlContainer _sqlServer =
        new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    private readonly RabbitMqContainer _rabbitMq =
        new RabbitMqBuilder("rabbitmq:3-management").WithUsername("guest").WithPassword("guest").Build();

    public Task InitializeAsync() => Task.WhenAll(_sqlServer.StartAsync(), _rabbitMq.StartAsync());

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // The container's own connection string uses the master database. EF Core creates this one, with the same settings
        // as the shop's real database.
        var database = new SqlConnectionStringBuilder(_sqlServer.GetConnectionString()) { InitialCatalog = "ShopDb" };
        builder.UseSetting("ConnectionStrings:DefaultConnection", database.ConnectionString);
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("BasketReservation:CheckInterval", "00:00:01");
        builder.UseSetting("Cleanup:Interval", "00:00:01");
        builder.UseSetting("Admin:Email", AdminEmail);
        builder.UseSetting("Admin:Password", AdminPassword);
        builder.UseSetting("RabbitMqOptions:Host", _rabbitMq.Hostname);
        builder.UseSetting("RabbitMqOptions:Port", _rabbitMq.GetMappedPublicPort(5672).ToString());
    }

    /// <summary>The admin that the app creates at startup, signed in once for all tests.</summary>
    public async Task<HttpClient> GetAdminAsync()
    {
        if (_admin is not null) return _admin;

        var admin = CreateClient();
        (await admin.PostAsJsonAsync("/api/Account/login", new LoginRequest(AdminEmail, AdminPassword))).EnsureSuccessStatusCode();
        return _admin = admin;
    }

    public async Task<T> QueryAsync<T>(Func<ShopDbContext, Task<T>> query)
    {
        await using var scope = Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<ShopDbContext>());
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _rabbitMq.DisposeAsync();
        await _sqlServer.DisposeAsync();
    }
}
