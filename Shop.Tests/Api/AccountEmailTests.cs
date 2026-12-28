using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using System.Web;
using AwesomeAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shop.Controllers;
using Shop.Infrastructure.Identity;

namespace Shop.Tests.Api;

/// <summary>Confirming an email and choosing a new password, with the links from the emails that really arrive.</summary>
public class AccountEmailTests(ShopApiFactory factory) : ApiTestBase(factory)
{
    private const string Confirm = "Confirm your email for Shop";
    private const string Reset = "Choose a new password for Shop";
    private const string NewPassword = "a new password";
    private const string InvalidLink = "This link is not valid any more. Please ask for a new one.";
    private const string TooSoon = "The last link is less than five minutes old. Please look for it in your inbox and your spam folder.";

    // Confirming

    [Fact]
    public async Task ANewCustomer_Should_GetALink_ThatConfirmsTheirEmail()
    {
        var (customer, email) = await RegisterAsync();
        (await IsConfirmedAsync(customer)).Should().BeFalse();

        var link = await ReadLinkAsync(email, Confirm);

        link.Page.Should().Be("http://localhost:3000/confirm-email");
        (await ConfirmAsync(Client, link)).StatusCode.Should().Be(HttpStatusCode.OK, "it may be opened on a device without a sign-in");
        (await IsConfirmedAsync(customer)).Should().BeTrue();
        (await ConfirmAsync(Client, link)).StatusCode.Should().Be(HttpStatusCode.OK, "a second click is no problem");
    }

    [Fact]
    public async Task Emails_Should_NotContainTheFirstName()
    {
        // Someone could register a stranger's email with an advert as their name, and the shop would send it.
        var email = NewEmail();
        await RegisterAsync(Client, email, firstName: "Visit example.net");

        (await WaitForEmailAsync(email, Confirm)).Text.Should().NotContain("Visit");
    }

    [Fact]
    public async Task TheConfirmation_Should_BeSentAgain_ButNotWithinFiveMinutes()
    {
        var (customer, email) = await RegisterAsync();
        var first = await ReadLinkAsync(email, Confirm);

        await ExpectErrorAsync(await customer.PostAsync("/api/Account/send-confirmation", null), 400, TooSoon);
        await PassFiveMinutesAsync(email);
        (await customer.PostAsync("/api/Account/send-confirmation", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        await WaitUntilAsync(async () => await CountAsync(email, Confirm) == 2);
        (await ReadLinkAsync(email, Confirm)).Should().NotBe(first);

        await ConfirmAsync(Client, first);
        await PassFiveMinutesAsync(email);
        (await customer.PostAsync("/api/Account/send-confirmation", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await ExpectNoMoreAsync(email, Confirm, 2); // it is confirmed already
    }

    [Fact]
    public async Task SendingTheConfirmationAgain_Should_NeedASignIn() =>
        (await Client.PostAsync("/api/Account/send-confirmation", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

    [Fact]
    public async Task TheAdmin_Should_CountAsConfirmed()
    {
        (await IsConfirmedAsync(await Factory.GetAdminAsync())).Should().BeTrue();
        (await Factory.ReadEmailsAsync("admin@example.com")).Should().BeEmpty();
    }

    // Choosing a new password

    [Fact]
    public async Task ALink_Should_ChangeThePassword_Once()
    {
        var (_, email) = await RegisterAsync();
        await ForgetAsync(email);
        var link = await ReadLinkAsync(email, Reset);
        link.Page.Should().Be("http://localhost:3000/reset-password");

        (await ResetAsync(link, NewPassword)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await LoginAsync(Client, email, Password)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await LoginAsync(Client, email, NewPassword)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await IsConfirmedAsync(Client)).Should().BeTrue("the link came through this email");
        await ExpectErrorAsync(await ResetAsync(link, "another password"), 400, InvalidLink);
        (await LoginAsync(Client, email, NewPassword)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task AnOlderLinkForConfirming_Should_BeFine_After_ANewPassword()
    {
        // The new password has confirmed the email already, and made the older link invalid.
        var (_, email) = await RegisterAsync();
        var confirm = await ReadLinkAsync(email, Confirm);
        await ForgetAsync(email);
        await ResetAsync(await ReadLinkAsync(email, Reset), NewPassword);

        (await ConfirmAsync(Client, confirm)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ANewPassword_Should_UnblockTheAccount()
    {
        var (_, email) = await RegisterAsync();
        for (var i = 0; i < 5; i++) await LoginAsync(Client, email, "wrong password");
        await ForgetAsync(email);

        await ResetAsync(await ReadLinkAsync(email, Reset), NewPassword);

        (await LoginAsync(Client, email, NewPassword)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ANewPassword_Should_SignOutOtherDevices()
    {
        Factory.Services.GetRequiredService<IOptions<SecurityStampValidatorOptions>>().Value.ValidationInterval
            .Should().Be(TimeSpan.FromMinutes(1), "a sign-in is checked this often");
        // The same without the wait.
        await using var shop = Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.PostConfigure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.Zero)));
        var (phone, email) = (shop.CreateClient(), NewEmail());
        await RegisterAsync(phone, email);
        (await phone.GetAsync("/api/Order")).StatusCode.Should().Be(HttpStatusCode.OK);
        await ForgetAsync(email);

        await ResetAsync(await ReadLinkAsync(email, Reset), NewPassword);

        (await phone.GetAsync("/api/Order")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ANewPassword_Should_SignOutThisBrowserAtOnce()
    {
        // Otherwise, its page for signing in would lead back to the shop.
        var email = NewEmail();
        await RegisterAsync(Client, email);
        await ForgetAsync(email);

        await ResetAsync(await ReadLinkAsync(email, Reset), NewPassword);

        (await Client.GetAsync("/api/Order")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ATooShortPassword_Should_LeaveTheLinkUsable()
    {
        var (_, email) = await RegisterAsync();
        await ForgetAsync(email);
        var link = await ReadLinkAsync(email, Reset);

        await ExpectErrorAsync(await ResetAsync(link, "short"), 400, "Passwords must be at least 8 characters.");

        (await LoginAsync(Client, email, Password)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ResetAsync(link, NewPassword)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ALink_Should_NotWorkForAnythingElse()
    {
        var (_, email) = await RegisterAsync();
        var (other, otherEmail) = await RegisterAsync();
        await ForgetAsync(email);
        var reset = await ReadLinkAsync(email, Reset);
        var confirm = await ReadLinkAsync(email, Confirm);
        var otherAccount = (await ReadLinkAsync(otherEmail, Confirm)).Account;

        await ExpectErrorAsync(await ResetAsync(reset with { Account = otherAccount }, NewPassword), 400, InvalidLink);
        await ExpectErrorAsync(await ResetAsync(reset with { Account = Guid.NewGuid() }, NewPassword), 400, InvalidLink);
        await ExpectErrorAsync(await ResetAsync(confirm, NewPassword), 400, InvalidLink);
        await ExpectErrorAsync(await ConfirmAsync(Client, confirm with { Account = otherAccount }), 400, InvalidLink);
        await ExpectErrorAsync(await ConfirmAsync(Client, confirm with { Account = Guid.NewGuid() }), 400, InvalidLink);
        await ExpectErrorAsync(await ConfirmAsync(Client, reset), 400, InvalidLink);
        (await IsConfirmedAsync(other)).Should().BeFalse();
    }

    [Fact]
    public async Task ForgettingAPassword_Should_LookTheSame_ForAnUnknownEmail()
    {
        var (_, email) = await RegisterAsync();
        var unknown = NewEmail();

        var answers = new[] { await ForgetAsync(email), await ForgetAsync(unknown), await ForgetAsync(email), await ForgetAsync("no email") };

        foreach (var answer in answers)
        {
            answer.StatusCode.Should().Be(HttpStatusCode.OK);
            (await answer.Content.ReadAsStringAsync()).Should().BeEmpty();
        }
        await ReadLinkAsync(email, Reset);
        await ExpectNoMoreAsync(email, Reset, 1);
        (await Factory.ReadEmailsAsync(unknown)).Should().BeEmpty();
    }

    [Fact]
    public async Task ManyRequestsAtOnce_Should_SendOneLink()
    {
        var (_, email) = await RegisterAsync();

        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => ForgetAsync($" {email.ToUpperInvariant()} ")));

        await ReadLinkAsync(email, Reset);
        await ExpectNoMoreAsync(email, Reset, 1);
        await PassFiveMinutesAsync(email);
        await ForgetAsync(email);
        await WaitUntilAsync(async () => await CountAsync(email, Reset) == 2);
    }

    [Fact]
    public async Task SavingTheAccount_Should_NotUndoTheLimit()
    {
        // A wrong password saves the whole account, which may have been read just before the link was written.
        var (_, email) = await RegisterAsync();
        await WaitForEmailAsync(email, Confirm);
        await using var scope = Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<Account>>();
        var account = (await users.FindByNameAsync(email))!;
        await ForgetAsync(email);

        (await users.AccessFailedAsync(account)).Succeeded.Should().BeTrue();

        await ForgetAsync(email);
        await ReadLinkAsync(email, Reset);
        await ExpectNoMoreAsync(email, Reset, 1);
    }

    [Fact]
    public async Task Links_Should_NotFollowTheHostOfTheRequest()
    {
        var (_, email) = await RegisterAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/Account/forgot-password")
        {
            Content = JsonContent.Create(new ForgotPasswordRequest(email)),
            Headers = { Host = "stranger.example.net" }
        };

        await Client.SendAsync(request);

        (await ReadLinkAsync(email, Reset)).Page.Should().StartWith("http://localhost:3000/");
    }

    private async Task<(HttpClient Customer, string Email)> RegisterAsync()
    {
        var (customer, email) = (Factory.CreateClient(), NewEmail());
        (await RegisterAsync(customer, email)).StatusCode.Should().Be(HttpStatusCode.OK);
        return (customer, email);
    }

    private Task<HttpResponseMessage> ForgetAsync(string email) =>
        Client.PostAsJsonAsync("/api/Account/forgot-password", new ForgotPasswordRequest(email));

    private Task<HttpResponseMessage> ResetAsync(Link link, string password) =>
        Client.PostAsJsonAsync("/api/Account/reset-password", new ResetPasswordRequest(link.Account, link.Token, password));

    private static Task<HttpResponseMessage> ConfirmAsync(HttpClient client, Link link) =>
        client.PostAsJsonAsync("/api/Account/confirm-email", new ConfirmEmailRequest(link.Account, link.Token));

    private static async Task<bool> IsConfirmedAsync(HttpClient customer) =>
        (await QueryAsync(customer, "{ me { emailConfirmed } }")).GetProperty("me").GetProperty("emailConfirmed").GetBoolean();

    private Task PassFiveMinutesAsync(string email)
    {
        var earlier = DateTimeOffset.UtcNow.AddMinutes(-5);
        return Factory.QueryAsync(db => db.Users.Where(a => a.Email == email).ExecuteUpdateAsync(set => set
            .SetProperty(a => a.ConfirmationWrittenAt, earlier).SetProperty(a => a.PasswordResetWrittenAt, earlier)));
    }

    private async Task<int> CountAsync(string email, string subject) =>
        (await Factory.ReadEmailsAsync(email)).Count(e => e.Subject == subject);

    private async Task<ReceivedEmail> WaitForEmailAsync(string email, string subject)
    {
        await WaitUntilAsync(async () => await CountAsync(email, subject) > 0);
        return (await Factory.ReadEmailsAsync(email)).First(e => e.Subject == subject);
    }

    /// <summary>Checks after nothing waits any more, neither events nor emails.</summary>
    private async Task ExpectNoMoreAsync(string email, string subject, int count)
    {
        await WaitUntilAsync(async () => !await Factory.QueryAsync(db => db.Emails.AnyAsync(e => e.To == email)));
        (await CountAsync(email, subject)).Should().Be(count);
    }

    /// <summary>The newest link of this kind, taken apart like the page behind it does.</summary>
    private async Task<Link> ReadLinkAsync(string email, string subject)
    {
        var url = new Uri(Regex.Match((await WaitForEmailAsync(email, subject)).Text, @"http\S+").Value);
        var values = HttpUtility.ParseQueryString(url.Fragment.TrimStart('#'));
        return new Link(url.GetLeftPart(UriPartial.Path), Guid.Parse(values["account"]!), values["token"]!);
    }

    private record Link(string Page, Guid Account, string Token);
}
