using DriveTrack.Application.Abstractions.Outbound;
using DriveTrack.Infrastructure;
using DriveTrack.Infrastructure.Email;
using DriveTrack.Integration.Tests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Configuration;

// No database: AddInfrastructure needs a connection string to be present, not reachable.
public class EmailAdapterTests
{
    private const string ValidConnectionString =
        "Host=localhost;Port=5432;Database=drivetrack;Username=drivetrack;Password=irrelevant";

    private const string FromAddress = "no-reply@drivetrack.test";

    [Fact]
    public async Task A_configured_relay_receives_the_message_addressed_to_its_recipient()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var relay = LoopbackSmtpServer.Start();

        using var provider = Resolve(relay);

        var sender = provider.GetRequiredService<IEmailSender>();

        await sender.SendAsync(
            new EmailMessage("olena@drivetrack.test", "Статус доставки змінено", "Ваша доставка у дорозі."),
            cancellationToken);

        var message = Assert.Single(relay.Messages);

        Assert.Equal(FromAddress, message.From);
        Assert.Equal("olena@drivetrack.test", Assert.Single(message.Recipients));

        Assert.Equal("Ваша доставка у дорозі.", message.Text.Trim());

        // Both are encoded on the wire, so the check is that a Subject header exists and the body is not in it.
        Assert.Contains("Subject:", message.Headers, StringComparison.Ordinal);
        Assert.DoesNotContain("Ваша доставка", message.Headers, StringComparison.Ordinal);

        Assert.Contains("text/plain", message.Headers, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Configured_credentials_reach_a_relay_that_asks_for_them()
    {
        // SmtpClient sends credentials only to a relay that advertises AUTH.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var relay = LoopbackSmtpServer.Start(advertiseAuth: true);

        using var provider = Resolve(relay, user: "relay-user", password: "relay-пароль-1");

        await provider.GetRequiredService<IEmailSender>().SendAsync(
            new EmailMessage("olena@drivetrack.test", "Тема", "Текст"),
            cancellationToken);

        var credential = Assert.Single(relay.Credentials);

        Assert.Equal("relay-user", credential.User);
        Assert.Equal("relay-пароль-1", credential.Password);

        Assert.Single(relay.Messages);
    }

    [Fact]
    public async Task A_blank_user_attempts_no_authentication_even_when_the_relay_offers_it()
    {
        // Empty credentials would be a failed AUTH rather than no AUTH.
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var relay = LoopbackSmtpServer.Start(advertiseAuth: true);

        using var provider = Resolve(relay, user: string.Empty, password: "ignored-without-a-user");

        await provider.GetRequiredService<IEmailSender>().SendAsync(
            new EmailMessage("olena@drivetrack.test", "Тема", "Текст"),
            cancellationToken);

        Assert.Empty(relay.Credentials);
        Assert.Single(relay.Messages);
    }

    private static ServiceProvider Resolve(
        LoopbackSmtpServer relay,
        string? user = null,
        string? password = null)
    {
        var values = TestConfiguration.Defaults();
        values["ConnectionStrings:Default"] = ValidConnectionString;
        values["Smtp:Host"] = "127.0.0.1";
        values[SmtpOptions.PortConfigurationKey] = relay.PortSetting;
        values[SmtpOptions.UseStartTlsConfigurationKey] = "false";
        values["Smtp:FromAddress"] = FromAddress;
        values["Smtp:FromName"] = "DriveTrack";

        if (user is not null)
        {
            values["Smtp:User"] = user;
        }

        if (password is not null)
        {
            values["Smtp:Password"] = password;
        }

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(
            new ConfigurationBuilder().AddInMemoryCollection(values).Build(),
            new TestHostEnvironment());

        return services.BuildServiceProvider();
    }
}
