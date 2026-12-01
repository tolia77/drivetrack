using System.Net.Http;
using System.Text.Json;
using DriveTrack.Application.Reviews;
using DriveTrack.Domain.Clients;
using DriveTrack.Infrastructure.Persistence;
using DriveTrack.Integration.Tests.Deliveries;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Reviews;

public class ReviewDisclosureTests(PostgresFixture postgres)
{
    [Fact]
    public async Task An_author_reading_their_own_reviews_learns_nothing_about_either_party()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);

        await ReviewApi.WrittenAsync(
            client, carried.Client.Token, carried.DeliveryId, 5, cancellationToken);

        using var response = await ReviewApi.ListMineAsync(
            client, carried.Client.Token, cancellationToken);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        Assert.DoesNotContain("Шевченко", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Тарас", body, StringComparison.Ordinal);

        Assert.DoesNotContain("Петренко", body, StringComparison.Ordinal);

        var row = Assert.Single(await ReviewApi.RowsAsync(response, cancellationToken));

        foreach (var forbidden in new[] { "driver", "driverId", "client", "clientId" })
        {
            Assert.False(
                row.TryGetProperty(forbidden, out _),
                "The author's own review carried a '" + forbidden + "' property: " + row.ToString());
        }

        Assert.True(row.TryGetProperty("id", out _));
        Assert.True(row.TryGetProperty("deliveryId", out _));
        Assert.True(row.TryGetProperty("rating", out _));
        Assert.True(row.TryGetProperty("band", out _));
        Assert.True(row.TryGetProperty("text", out _));
        Assert.True(row.TryGetProperty("createdAt", out _));
    }

    [Fact]
    public async Task The_payload_an_author_gets_back_from_a_write_carries_no_party_either()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);

        using var written = await ReviewApi.WriteAsync(
            client, carried.Client.Token, carried.DeliveryId, 4, "добре", cancellationToken);

        await AssertNoPartyAsync(written, cancellationToken);

        var reviewId = (await FleetApi.DataAsync(written, cancellationToken))
            .GetProperty("id")
            .GetInt32();

        using var edited = await ReviewApi.EditAsync(
            client, carried.Client.Token, reviewId, 5, "ще краще", cancellationToken);

        await AssertNoPartyAsync(edited, cancellationToken);
    }

    [Fact]
    public async Task The_moderation_list_does_name_both_parties()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);

        await ReviewApi.WrittenAsync(
            client, carried.Client.Token, carried.DeliveryId, 5, cancellationToken);

        var row = Assert.Single(await ReviewApi.RowsAsync(
            await ReviewApi.ListAsync(client, dispatcher, cancellationToken),
            cancellationToken));

        Assert.Equal("Тарас Шевченко", row.GetProperty("driver").GetProperty("name").GetString());
        Assert.Equal("Олена Петренко", row.GetProperty("client").GetProperty("name").GetString());
    }

    [Fact]
    public async Task An_authors_page_is_scoped_in_the_query_rather_than_filtered_after_it()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var author = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        var mine = new List<int>();

        // Seeded through the context: 120 reviews over HTTP would mean 120 end-to-end deliveries.
        await using (var context = await factory.Database.ContextFactory
                         .CreateDbContextAsync(cancellationToken))
        {
            var stranger = (await Seed.ClientAsync(context, cancellationToken)).Id;

            // Seeded first so they are the oldest rows; seeded last they would sit on the unscoped first page and
            // a post-filter would pass.
            mine.AddRange(await SeedReviewsAsync(
                context, new ClientId(author.ClientId), 3, cancellationToken));

            await SeedReviewsAsync(context, stranger, 120, cancellationToken);
        }

        var first = await IdsAsync(
            await ReviewApi.ListMineAsync(client, author.Token, cancellationToken, "?offset=0&limit=2"),
            cancellationToken);

        Assert.Equal(Enumerable.Reverse(mine).Take(2), first);

        var second = await IdsAsync(
            await ReviewApi.ListMineAsync(client, author.Token, cancellationToken, "?offset=2&limit=2"),
            cancellationToken);

        Assert.Equal(Enumerable.Reverse(mine).Skip(2), second);

        var moderated = await IdsAsync(
            await ReviewApi.ListAsync(client, dispatcher, cancellationToken, "?offset=120&limit=100"),
            cancellationToken);

        Assert.Equal(Enumerable.Reverse(mine), moderated);
    }

    // Ids in write order; the review lists read newest first.
    internal static async Task<IReadOnlyList<int>> SeedReviewsAsync(
        AppDbContext context,
        ClientId clientId,
        int count,
        CancellationToken cancellationToken)
    {
        var deliveries = Enumerable
            .Range(0, count)
            .Select(_ => Seed.NewDelivery(clientId: clientId))
            .ToArray();

        context.Deliveries.AddRange(deliveries);

        await context.SaveChangesAsync(cancellationToken);

        var reviews = deliveries
            .Select(delivery => Seed.NewReview(delivery.Id, clientId))
            .ToArray();

        context.Reviews.AddRange(reviews);
        await context.SaveChangesAsync(cancellationToken);

        return [.. reviews.Select(review => review.Id)];
    }

    private static async Task<int[]> IdsAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        using (response)
        {
            return
            [
                .. (await ReviewApi.RowsAsync(response, cancellationToken))
                    .Select(row => row.GetProperty("id").GetInt32()),
            ];
        }
    }

    private static async Task AssertNoPartyAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var payload = await FleetApi.DataAsync(response, cancellationToken);

        Assert.Equal(JsonValueKind.Object, payload.ValueKind);

        foreach (var forbidden in new[] { "driver", "driverId", "client", "clientId" })
        {
            Assert.False(
                payload.TryGetProperty(forbidden, out _),
                "A review answered to its author carried a '" + forbidden + "' property: "
                    + payload.ToString());
        }
    }
}
