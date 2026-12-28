using System.Net;
using System.Net.Sockets;
using AwesomeAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Email;
using Shop.Infrastructure.Options;

namespace Shop.Tests;

/// <summary>What happens when the email server is down or refuses an email. Api/EmailTests has the rest.</summary>
public sealed class EmailSenderTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly ShopDbContext _db;
    private readonly CollectedLog _log = new();

    public EmailSenderTests()
    {
        _connection.Open();
        _db = new ShopDbContext(new DbContextOptionsBuilder<ShopDbContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();
    }

    [Fact]
    public async Task Emails_Should_StayDue_When_TheServerDoesNotAnswer()
    {
        await AddAsync(createdHoursAgo: 23);

        await SendAsync().Awaiting(sending => sending).Should().ThrowAsync<Exception>();

        var email = await _db.Emails.AsNoTracking().SingleAsync();
        email.NextTryOn.Should().BeBefore(DateTime.UtcNow, "it goes out as soon as the server answers again");
    }

    [Fact]
    public async Task Emails_Should_BeDropped_After_ADay()
    {
        await AddAsync(createdHoursAgo: 25);

        await SendAsync();

        (await _db.Emails.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task ARefusal_Should_BeLogged_WithoutTheAddress()
    {
        await AddAsync(createdHoursAgo: 0);
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var refusing = AnswerAsync(server);

        await SendAsync(((IPEndPoint)server.LocalEndpoint).Port);

        await refusing;
        (await _db.Emails.AsNoTracking().SingleAsync()).NextTryOn.Should().BeAfter(DateTime.UtcNow);
        _log.Lines.Should().ContainSingle().Which.Should().Contain("MailboxUnavailable").And.NotContain("sara");
    }

    [Fact]
    public async Task ThePassword_Should_NotBeSent_WithoutEncryption()
    {
        await AddAsync(createdHoursAgo: 0);
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var answering = AnswerAsync(server);

        await SendAsync(((IPEndPoint)server.LocalEndpoint).Port, userName: "shop").Awaiting(sending => sending)
            .Should().ThrowAsync<NotSupportedException>();

        (await answering).Should().NotContain(line => line.StartsWith("AUTH") || line.StartsWith("MAIL"));
        (await _db.Emails.AnyAsync()).Should().BeTrue();
    }

    /// <summary>
    /// An email server without encryption that knows nobody. Like real ones, it repeats the address. Returns what it was told.
    /// </summary>
    private static async Task<List<string>> AnswerAsync(TcpListener server)
    {
        var lines = new List<string>();
        using var client = await server.AcceptTcpClientAsync();
        using var reader = new StreamReader(client.GetStream());
        await using var writer = new StreamWriter(client.GetStream()) { AutoFlush = true, NewLine = "\r\n" };
        await writer.WriteLineAsync("220 test");
        while (await reader.ReadLineAsync() is { } line)
        {
            lines.Add(line);
            await writer.WriteLineAsync(line switch
            {
                _ when line.StartsWith("EHLO") => "250-test\r\n250 AUTH PLAIN",
                _ when line.StartsWith("AUTH") => "235 ok",
                _ when line.StartsWith("RCPT") => "550 <sara@example.com> is unknown",
                "QUIT" => "221 bye",
                _ => "250 ok"
            });
        }

        return lines;
    }

    private async Task AddAsync(int createdHoursAgo)
    {
        var email = _db.Emails.Add(new EmailMessage("sara@example.com", "Subject", "Text"));
        email.Property(e => e.CreatedOn).CurrentValue = DateTime.UtcNow.AddHours(-createdHoursAgo);
        await _db.SaveChangesAsync();
    }

    // Nothing listens on port 1.
    private Task SendAsync(int port = 1, string? userName = null) => new EmailSender(_db,
        Options.Create(new EmailOptions { Host = "127.0.0.1", Port = port, From = "shop@example.com", UserName = userName, Password = "secret" }),
        _log).SendWaitingAsync();

    private class CollectedLog : ILogger<EmailSender>
    {
        public List<string> Lines { get; } = [];

        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> format) =>
            Lines.Add($"{format(state, exception)} {exception}");

        public bool IsEnabled(LogLevel level) => true;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }
}
