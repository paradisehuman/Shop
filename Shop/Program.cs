using ChilliCream.Nitro.App;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rebus.Config;
using Rebus.Serialization.Json;
using Shop.Application.Contracts;
using Shop.Application.Services;
using Shop.Domain.Contracts;
using Shop.Domain.Events.Basket;
using Shop.Domain.Events.Customer;
using Shop.Domain.Events.Discount;
using Shop.Domain.Events.Product;
using Shop.Domain.Events.Stock;
using Shop.GraphQL;
using Shop.Infrastructure;
using Shop.Infrastructure.Baskets;
using Shop.Infrastructure.Cleanup;
using Shop.Infrastructure.Contracts;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Identity;
using Shop.Infrastructure.Inbox;
using Shop.Infrastructure.Options;
using Shop.Infrastructure.Outbox;
using Shop.Infrastructure.Repositories;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddGraphQLServer()
    .AddQueryType<Query>()
    .ModifyPagingOptions(options => options.MaxPageSize = 50)
    .AddApplicationService<ILogger<GraphQLErrorFilter>>() // GraphQL has its own service container
    .AddErrorFilter<GraphQLErrorFilter>();

builder.Services.AddDbContext<ShopDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddIdentityCore<Account>(options =>
    {
        // Length matters more than a mix of characters. The user name is the email, which may contain any character.
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;
        options.User.AllowedUserNameCharacters = "";
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    })
    .AddSignInManager()
    .AddClaimsPrincipalFactory<AccountClaimsFactory>()
    .AddEntityFrameworkStores<ShopDbContext>();
builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme)
    .AddApplicationCookie()
    .Configure(options =>
    {
        options.Cookie.Name = "shop";
        // Other sites can't send this cookie, so they can't act for a signed-in customer.
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.ExpireTimeSpan = TimeSpan.FromDays(14);
    });
builder.Services.AddAuthorization();
builder.Services.AddOptions<AdminOptions>().BindConfiguration("Admin");
builder.Services.AddScoped<AdminSetup>();
builder.Services.AddDataProtection().SetApplicationName("Shop").PersistKeysToDbContext<ShopDbContext>();

builder.Services.AddScoped<IDomainEventDispatcher, RabbitMqDomainEventDispatcher>()
    .AddScoped<OutboxProcessor>()
    .AddScoped<IInbox, EventInbox>()
    .AddHostedService<OutboxBackgroundService>();

builder.Services.AddOptions<BasketReservationOptions>()
    .BindConfiguration("BasketReservation")
    .Validate(o => o.Duration > TimeSpan.Zero && o.CheckInterval > TimeSpan.Zero,
        "BasketReservation needs a Duration and a CheckInterval above zero.")
    .ValidateOnStart();
builder.Services.AddHostedService<BasketReleaseBackgroundService>();

builder.Services.AddOptions<CleanupOptions>()
    .BindConfiguration("Cleanup")
    .Validate(o => o.KeepBaskets > TimeSpan.Zero && o.KeepInbox > TimeSpan.Zero && o.Interval > TimeSpan.Zero,
        "Cleanup needs KeepBaskets, KeepInbox and an Interval above zero.")
    .ValidateOnStart();
builder.Services.AddScoped<OldDataCleaner>()
    .AddHostedService<CleanupBackgroundService>();

builder.Services.AddScoped<IAccountService, AccountService>()
    .AddScoped<ICustomerRepository, CustomerRepository>()
    .AddScoped<IProductService, ProductService>()
    .AddScoped<IProductRepository, ProductRepository>()
    .AddScoped<IBasketService, BasketService>()
    .AddScoped<IBasketRepository, BasketRepository>()
    .AddScoped<IDiscountRepository, DiscountRepository>()
    .AddScoped<IDiscountService, DiscountService>()
    .AddScoped<ICheckoutService, CheckoutService>()
    .AddScoped<IOrderService, OrderService>()
    .AddScoped<IOrderRepository, OrderRepository>();

var rabbitMq = builder.Configuration.GetSection("RabbitMqOptions").Get<RabbitMqOptions>()
               ?? throw new InvalidOperationException("RabbitMqOptions is not configured.");

builder.Services.AutoRegisterHandlersFromAssemblyOf<Program>();
builder.Services.AddRebus(
    configure => configure
        .Transport(t => t.UseRabbitMq(rabbitMq.ConnectionString, "shop-events"))
        .Serialization(s => s.UseSystemTextJson(EventJson.Options)),
    onCreated: async bus =>
    {
        await bus.Subscribe<CustomerCreatedEvent>();
        await bus.Subscribe<ProductCreatedEvent>();
        await bus.Subscribe<ProductStockUpdatedEvent>();
        await bus.Subscribe<BasketCreatedEvent>();
        await bus.Subscribe<BasketItemAddedEvent>();
        await bus.Subscribe<BasketItemRemovedEvent>();
        await bus.Subscribe<BasketItemsReleasedEvent>();
        await bus.Subscribe<DiscountAppliedEvent>();
        await bus.Subscribe<DiscountCreatedEvent>();
        await bus.Subscribe<BasketCompletedEvent>();
    });

var app = builder.Build();

// Off by default; compose.yaml turns it on so a fresh database is ready to use.
if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<ShopDbContext>().Database.MigrateAsync();
}

await using (var scope = app.Services.CreateAsyncScope())
{
    await scope.ServiceProvider.GetRequiredService<AdminSetup>().RunAsync();
}

// Configure the HTTP request pipeline.
app.UseExceptionHandler();
app.UseSwagger();
app.UseSwaggerUI();

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapGraphQL().WithOptions(options =>
{
    // Serve the query editor from the app itself instead of ChilliCream's CDN.
    options.Tool.ServeMode = ServeMode.Embedded;
    options.Tool.DisableTelemetry = true;
});

app.Run();