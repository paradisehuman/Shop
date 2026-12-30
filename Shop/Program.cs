using ChilliCream.Nitro.App;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Rebus.Config;
using Shop.Application.Contracts;
using Shop.Application.Services;
using Shop.Domain.Contracts;
using Shop.GraphQL;
using Shop.Infrastructure;
using Shop.Infrastructure.Baskets;
using Shop.Infrastructure.Cleanup;
using Shop.Infrastructure.Contracts;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Email;
using Shop.Infrastructure.Health;
using Shop.Infrastructure.Identity;
using Shop.Infrastructure.Inbox;
using Shop.Infrastructure.Monitoring;
using Shop.Infrastructure.Options;
using Shop.Infrastructure.Outbox;
using Shop.Infrastructure.Payments;
using Shop.Infrastructure.Repositories;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.AddMonitoring();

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
    .AddErrorFilter<GraphQLErrorFilter>()
    .AddInstrumentation();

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
    .AddEntityFrameworkStores<ShopDbContext>()
    .AddTokenProvider<DataProtectorTokenProvider<Account>>(TokenOptions.DefaultProvider); // for the links in emails
builder.Services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromDays(1));
// A new password signs out other devices within this time. Each sign-in costs one query as often.
builder.Services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.FromMinutes(1));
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

builder.Services.AddOptions<RequestLimitsOptions>()
    .BindConfiguration("RequestLimits")
    .Validate(o => o.SignInsPerMinute > 0 && o.RequestsPerMinute > 0,
        "RequestLimits needs SignInsPerMinute and RequestsPerMinute above zero.")
    .ValidateOnStart();
builder.Services.AddRateLimiter(RequestLimits.Configure);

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
    .Validate(o => o.KeepBaskets > TimeSpan.Zero && o.KeepInbox > TimeSpan.Zero &&
                   o.KeepUnpaidPayments > TimeSpan.Zero && o.Interval > TimeSpan.Zero,
        "Cleanup needs KeepBaskets, KeepInbox, KeepUnpaidPayments and an Interval above zero.")
    .ValidateOnStart();
builder.Services.AddScoped<OldDataCleaner>()
    .AddHostedService<CleanupBackgroundService>();

builder.Services.AddOptions<EmailOptions>()
    .BindConfiguration("Email")
    .Validate(o => o.Host != "" && o.Port > 0 && o.From != "" && Uri.IsWellFormedUriString(o.ShopUrl, UriKind.Absolute),
        "Email needs a Host, a Port, a From address and a ShopUrl.")
    .ValidateOnStart();
builder.Services.AddScoped<EmailSender>()
    .AddHostedService<EmailBackgroundService>();

builder.Services.AddOptions<PaymentOptions>()
    .BindConfiguration("Payment")
    .Validate(o => Uri.IsWellFormedUriString(o.Url, UriKind.Absolute) && Uri.IsWellFormedUriString(o.NotifyUrl, UriKind.Absolute) &&
                   o.Key != "" && o.TimeLimit > TimeSpan.Zero && o.CheckInterval > TimeSpan.Zero && o.RetryInterval > TimeSpan.Zero,
        "Payment needs a Url, a NotifyUrl, a Key, and a TimeLimit, a CheckInterval and a RetryInterval above zero.")
    .ValidateOnStart();
builder.Services.AddHttpClient<IPaymentProvider, PaymentProvider>((services, client) =>
    PaymentProvider.Configure(client, services.GetRequiredService<IOptions<PaymentOptions>>().Value));
builder.Services.AddHostedService<PaymentBackgroundService>();

builder.Services.AddOptions<ReturnOptions>()
    .BindConfiguration("Returns")
    .Validate(o => !string.IsNullOrWhiteSpace(o.Address), "Returns needs an Address.")
    .ValidateOnStart();

builder.Services.AddScoped<IAccountService, AccountService>()
    .AddScoped<IAccountEmails, AccountEmails>()
    .AddScoped<IOrderEmails, OrderEmails>()
    .AddScoped<IPaymentEmails, PaymentEmails>()
    .AddScoped<IReturnEmails, ReturnEmails>()
    .AddScoped<IStockReminderEmails, StockReminderEmails>()
    .AddScoped<ICustomerRepository, CustomerRepository>()
    .AddScoped<IProductService, ProductService>()
    .AddScoped<IProductRepository, ProductRepository>()
    .AddScoped<IStockReminderService, StockReminderService>()
    .AddScoped<IStockReminderRepository, StockReminderRepository>()
    .AddScoped<IBasketService, BasketService>()
    .AddScoped<IBasketRepository, BasketRepository>()
    .AddScoped<IDiscountRepository, DiscountRepository>()
    .AddScoped<IDiscountService, DiscountService>()
    .AddScoped<ICheckoutService, CheckoutService>()
    .AddScoped<IPurchaseService, PurchaseService>()
    .AddScoped<IPaymentService, PaymentService>()
    .AddScoped<IPaymentRepository, PaymentRepository>()
    .AddScoped<IOrderService, OrderService>()
    .AddScoped<IReturnService, ReturnService>()
    .AddScoped<IOrderRepository, OrderRepository>();

var rabbitMq = builder.Configuration.GetSection("RabbitMqOptions").Get<RabbitMqOptions>()
               ?? throw new InvalidOperationException("RabbitMqOptions is not configured.");

builder.Services.AutoRegisterHandlersFromAssemblyOf<Program>();
builder.Services.AddSingleton(rabbitMq)
    .AddSingleton<EventBus>()
    .AddHostedService(services => services.GetRequiredService<EventBus>());

// The checks must answer well before Docker gives up on them.
var healthCheckTimeout = TimeSpan.FromSeconds(3);
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", timeout: healthCheckTimeout)
    .AddCheck<EventsHealthCheck>("events", timeout: healthCheckTimeout)
    .AddCheck<EmailHealthCheck>("email", timeout: healthCheckTimeout)
    .AddCheck<PaymentHealthCheck>("payment", failureStatus: HealthStatus.Degraded, timeout: healthCheckTimeout);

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
app.UseRateLimiter(); // after the sign-in is known, because customers have their own limit
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health", new HealthCheckOptions { ResponseWriter = HealthResponse.WriteAsync })
    .DisableRateLimiting();
app.MapGraphQL().WithOptions(options =>
{
    // Serve the query editor from the app itself instead of ChilliCream's CDN.
    options.Tool.ServeMode = ServeMode.Embedded;
    options.Tool.DisableTelemetry = true;
});

app.Run();