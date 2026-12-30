using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace FakePayments;

/// <summary>
/// Stands in for a payment provider, so that nobody needs an account and no real money moves. It has a page for
/// customers, a few requests for the shop, and sends the shop a message after each payment.
/// </summary>
public static class PaymentsApp
{
    public static void Main(string[] args) => Build(args).Run();

    /// <param name="shop">For tests: receives the messages to the shop.</param>
    public static WebApplication Build(string[] args, HttpMessageHandler? shop = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning).AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
        builder.Services.AddSingleton(new PaymentStore(builder.Configuration["DataFolder"] ?? "data"));
        builder.Services.AddSingleton<ShopNotifier>().AddHostedService(services => services.GetRequiredService<ShopNotifier>());
        var client = builder.Services.AddHttpClient(ShopNotifier.Client, c => c.Timeout = TimeSpan.FromSeconds(5));
        if (shop is not null) client.ConfigurePrimaryHttpMessageHandler(() => shop).SetHandlerLifetime(Timeout.InfiniteTimeSpan);

        var app = builder.Build();
        app.MapGet("/health", () => "ok");
        MapRequestsOfTheShop(app);
        MapPage(app);
        return app;
    }

    private static void MapRequestsOfTheShop(WebApplication app)
    {
        var key = Encoding.UTF8.GetBytes($"Bearer {app.Configuration["Key"] ?? "local-payments"}");
        var payments = app.MapGroup("/payments");
        // Before the body is read, so that a stranger learns nothing about it.
        app.Use((context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments("/payments") ||
                CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(context.Request.Headers.Authorization.ToString()), key))
            {
                return next(context);
            }

            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        });

        payments.MapPost("", (NewPayment request, PaymentStore store) =>
        {
            if (request.Amount <= 0 || !IsWebAddress(request.ReturnUrl) || !IsWebAddress(request.NotifyUrl)) return Results.BadRequest();
            return Results.Ok(Describe(store.Add(new Payment(request.Id, request.Amount, request.EndsAt, request.ReturnUrl, request.NotifyUrl))));
        });
        payments.MapGet("{id:guid}", (Guid id, PaymentStore store) => Answer(store.Find(id)));
        payments.MapPost("{id:guid}/close", (Guid id, PaymentStore store) => Answer(store.Change(id, Close)));
        payments.MapPost("{id:guid}/refund", (Guid id, PaymentStore store) =>
            store.Change(id, p => p is { State: PaymentState.Paid, Refunds: null } ? p with { IsRefunded = true } : p) is { IsRefunded: false }
                ? Results.Conflict()
                : Answer(store.Find(id)));
        payments.MapPost("{id:guid}/refunds/{refundId:guid}", (Guid id, Guid refundId, PartialRefund request, PaymentStore store) =>
        {
            if (request.Amount <= 0) return Results.BadRequest();
            var payment = store.Change(id, p => p.RefundPart(refundId, request.Amount));
            return payment is null || payment.Refunds?.GetValueOrDefault(refundId) == request.Amount ? Answer(payment) : Results.Conflict();
        });

        IResult Answer(Payment? payment) => payment is null ? Results.NotFound() : Results.Ok(Describe(payment));

        // The address of the page is the one that browsers use, which this app can't know by itself.
        object Describe(Payment payment) => new
        {
            Url = $"{(app.Configuration["PublicUrl"] ?? "http://localhost:8090").TrimEnd('/')}/pay/{payment.Id}",
            State = payment.State.ToString().ToLowerInvariant(),
            payment.Amount,
            payment.IsRefunded,
            payment.RefundedAmount
        };
    }

    private static void MapPage(WebApplication app)
    {
        app.MapGet("/pay/{id:guid}", (Guid id, HttpContext context, PaymentStore store) =>
            store.Find(id) is { } payment ? Show(context, payment) : Results.NotFound());

        app.MapPost("/pay/{id:guid}", async (Guid id, HttpContext context, PaymentStore store, ShopNotifier notifier) =>
        {
            var action = context.Request.HasFormContentType ? (await context.Request.ReadFormAsync())["action"].ToString() : "";
            var payment = store.Change(id, p => action switch
            {
                "pay" => p.State == PaymentState.Open ? p with { PaidAt = DateTimeOffset.UtcNow } : p,
                "leave" => Close(p),
                _ => p
            });
            if (payment is null) return Results.NotFound();
            if (payment.State == PaymentState.Paid) notifier.Wake();

            var isDone = action == "leave" || (action == "pay" && payment.State == PaymentState.Paid);
            if (!isDone) return Show(context, payment, wasDeclined: action == "decline");

            // 303, so that the browser opens the shop's page with an ordinary request.
            context.Response.Headers.Location = payment.ReturnUrl;
            return Results.StatusCode(StatusCodes.Status303SeeOther);
        });
    }

    private static IResult Show(HttpContext context, Payment payment, bool wasDeclined = false)
    {
        context.Response.Headers.CacheControl = "no-store"; // the Back button must not bring back an old state
        return Results.Content(PaymentPage.Write(payment, wasDeclined), "text/html", Encoding.UTF8);
    }

    private static Payment Close(Payment payment) => payment.State == PaymentState.Open ? payment with { IsClosed = true } : payment;

    private static bool IsWebAddress(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

    private record PartialRefund([property: JsonRequired] decimal Amount);

    private record NewPayment(
        [property: JsonRequired] Guid Id,
        [property: JsonRequired] decimal Amount,
        [property: JsonRequired] DateTimeOffset EndsAt,
        [property: JsonRequired] string ReturnUrl,
        [property: JsonRequired] string NotifyUrl);
}
