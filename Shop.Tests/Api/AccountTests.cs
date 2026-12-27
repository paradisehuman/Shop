using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Shop.Controllers;

namespace Shop.Tests.Api;

public class AccountTests(ShopApiFactory factory) : ApiTestBase(factory)
{
    private const string WrongLogin = "Wrong email or password. After five wrong tries, signing in is blocked for five minutes.";

    [Fact]
    public async Task Register_Should_SignIn_With_ACookieThatScriptsCannotRead()
    {
        var email = NewEmail();

        var response = await RegisterAsync(Client, email, firstName: "Sara");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var cookie = response.Headers.GetValues("Set-Cookie").Should().ContainSingle().Subject.ToLowerInvariant();
        cookie.Should().StartWith("shop=").And.Contain("httponly").And.Contain("samesite=strict").And.Contain("expires=");
        var me = (await QueryAsync(Client, "{ me { firstName email } }")).GetProperty("me");
        me.GetProperty("firstName").GetString().Should().Be("Sara");
        me.GetProperty("email").GetString().Should().Be(email);
    }

    [Fact]
    public async Task Register_Should_RefuseATakenEmail_And_LeaveNoCustomerBehind()
    {
        var email = NewEmail();
        var name = Guid.NewGuid().ToString("N");
        await RegisterAsync(Client, email);

        var response = await RegisterAsync(Factory.CreateClient(), $" {email.ToUpperInvariant()} ", firstName: name);

        await ExpectErrorAsync(response, 400, "This email already has an account. Sign in instead.");
        (await Factory.QueryAsync(db => db.Customers.AnyAsync(c => c.FirstName == name))).Should().BeFalse();
    }

    [Fact]
    public async Task ParallelRegistrations_Should_CreateOneAccount()
    {
        var email = NewEmail();
        var name = Guid.NewGuid().ToString("N");

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ => RegisterAsync(Factory.CreateClient(), email, firstName: name)));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
        foreach (var response in responses.Where(r => r.StatusCode != HttpStatusCode.OK))
            await ExpectErrorAsync(response, 400, "This email already has an account. Sign in instead.");
        (await Factory.QueryAsync(db => db.Customers.CountAsync(c => c.FirstName == name))).Should().Be(1);
    }

    [Theory]
    [InlineData("Sara", "not-an-email", Password)]
    [InlineData(" ", "blank-name@example.com", Password)]
    [InlineData("Sara", "short-password@example.com", "short")]
    public async Task Register_Should_RefuseInvalidValues(string firstName, string email, string password)
    {
        var response = await RegisterAsync(Client, email, password, firstName);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Factory.QueryAsync(db => db.Users.AnyAsync(a => a.Email == email))).Should().BeFalse();
    }

    [Fact]
    public async Task Login_Should_FindTheOpenBasketOnAnotherDevice()
    {
        var email = NewEmail();
        await RegisterAsync(Client, email);
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var basket = await CreateBasketAsync(Client);
        await AddItemAsync(Client, basket, product, 2);

        var phone = Factory.CreateClient();
        (await LoginAsync(phone, email, Password)).StatusCode.Should().Be(HttpStatusCode.OK);

        var open = (await QueryAsync(phone, "{ openBasket { id items { quantity } } }")).GetProperty("openBasket");
        open.GetProperty("id").GetGuid().Should().Be(basket);
        open.GetProperty("items")[0].GetProperty("quantity").GetInt32().Should().Be(2);
        (await CheckoutAsync(phone, basket)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await QueryAsync(Client, "{ openBasket { id } }")).GetProperty("openBasket").ValueKind
            .Should().Be(System.Text.Json.JsonValueKind.Null);
    }

    [Fact]
    public async Task Login_Should_AnswerTheSame_For_AWrongPasswordAndAnUnknownEmail()
    {
        var email = NewEmail();
        await RegisterAsync(Client, email);

        await ExpectErrorAsync(await LoginAsync(Factory.CreateClient(), email, "wrong password"), 400, WrongLogin);
        await ExpectErrorAsync(await LoginAsync(Factory.CreateClient(), NewEmail(), Password), 400, WrongLogin);
    }

    [Fact]
    public async Task FiveWrongPasswords_Should_BlockTheRightOneToo()
    {
        var email = NewEmail();
        await RegisterAsync(Client, email);
        var guesser = Factory.CreateClient();

        for (var i = 0; i < 4; i++) await LoginAsync(guesser, email, "wrong password");
        (await LoginAsync(guesser, email, Password)).StatusCode.Should().Be(HttpStatusCode.OK, "four tries are allowed");

        for (var i = 0; i < 5; i++) await LoginAsync(guesser, email, "wrong password");
        await ExpectErrorAsync(await LoginAsync(guesser, email, Password), 400, WrongLogin);
    }

    [Fact]
    public async Task Logout_Should_EndTheSignIn()
    {
        var customer = await CreateCustomerAsync();
        (await customer.GetAsync("/api/Order")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await customer.PostAsync("/api/Account/logout", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await customer.GetAsync("/api/Order")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await QueryAsync(customer, "{ me { email } }")).GetProperty("me").ValueKind
            .Should().Be(System.Text.Json.JsonValueKind.Null);
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password) =>
        client.PostAsJsonAsync("/api/Account/login", new LoginRequest(email, password));
}
