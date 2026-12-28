using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shop.Infrastructure.Email;

namespace Shop.Tests.Api;

/// <summary>Sending through a real email server. EmailSenderTests covers one that is down.</summary>
public class EmailTests(ShopApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task ASavedEmail_Should_BeSent_AndDeleted()
    {
        var to = NewEmail();
        var link = $"http://localhost:3000/page#token={new string('x', 500)}"; // longer than a line of an email may be

        await AddAsync(new EmailMessage(to, "Größe", $"Hello,\n\n{link}\n\n.\nBye"));

        await WaitUntilAsync(async () => (await Factory.ReadEmailsAsync(to)).Count > 0);
        (await Factory.ReadEmailsAsync(to)).Should().Equal(
            new ReceivedEmail("shop@example.com", "Größe", $"Hello,\n\n{link}\n\n.\nBye"));
        await WaitUntilAsync(async () => !await IsWaitingAsync(to));
    }

    [Theory]
    [InlineData("not an address")]
    [InlineData("two@at@example.com")]
    public async Task AnEmailThatIsRefused_Should_WaitLongerEachTime_AndNotStopTheOthers(string unique)
    {
        var (refused, good) = ($"{Guid.NewGuid():N} {unique}", NewEmail());
        await AddAsync(new EmailMessage(refused, "Subject", "Text"), new EmailMessage(good, "Subject", "Text"));

        await WaitUntilAsync(async () => (await Factory.ReadEmailsAsync(good)).Count > 0);
        (await MinutesToNextTryAsync(refused)).Should().BeInRange(4, 5);

        await Factory.QueryAsync(db => db.Emails.Where(e => e.To == refused).ExecuteUpdateAsync(set => set
            .SetProperty(e => e.CreatedOn, DateTime.UtcNow.AddHours(-2))
            .SetProperty(e => e.NextTryOn, DateTime.UtcNow)));

        await WaitUntilAsync(async () => await MinutesToNextTryAsync(refused) > 1);
        (await MinutesToNextTryAsync(refused)).Should().BeInRange(118, 121);
        await Factory.QueryAsync(db => db.Emails.Where(e => e.To == refused).ExecuteDeleteAsync());
    }

    [Fact]
    public async Task SeveralSenders_Should_SendEachEmailOnce()
    {
        // Like several containers of the API. The app itself sends too.
        var to = Enumerable.Range(0, 10).Select(_ => NewEmail()).ToList();
        await AddAsync(to.Select(address => new EmailMessage(address, "Subject", "Text")).ToArray());

        await Task.WhenAll(Enumerable.Range(0, 5).Select(async _ =>
        {
            await using var scope = Factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<EmailSender>().SendWaitingAsync();
        }));

        await WaitUntilAsync(async () => !await Factory.QueryAsync(db => db.Emails.AnyAsync(e => to.Contains(e.To))));
        foreach (var address in to) (await Factory.ReadEmailsAsync(address)).Should().ContainSingle();
    }

    private Task AddAsync(params EmailMessage[] emails) => Factory.QueryAsync(db =>
    {
        db.Emails.AddRange(emails);
        return db.SaveChangesAsync();
    });

    private Task<bool> IsWaitingAsync(string to) => Factory.QueryAsync(db => db.Emails.AnyAsync(e => e.To == to));

    private async Task<double> MinutesToNextTryAsync(string to) =>
        (await Factory.QueryAsync(db => db.Emails.Where(e => e.To == to).Select(e => e.NextTryOn).SingleAsync()) - DateTime.UtcNow).TotalMinutes;
}
