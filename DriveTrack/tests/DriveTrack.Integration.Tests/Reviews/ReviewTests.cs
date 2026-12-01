using System.Net;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Reviews;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Reviews;
using DriveTrack.Integration.Tests.Deliveries;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Reviews;

public class ReviewTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_client_reviews_their_own_finished_delivery_and_it_is_stored_against_it()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        // Truncated to the microsecond, which is what timestamptz stores.
        var now = DateTimeOffset.UtcNow;
        var clock = new FixedTimeProvider(new DateTimeOffset(now.Ticks - (now.Ticks % 10), TimeSpan.Zero));

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, clock: clock);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);

        using var written = await ReviewApi.WriteAsync(
            client, carried.Client.Token, carried.DeliveryId, 4, "водій був чемний", cancellationToken);

        Assert.Equal(HttpStatusCode.OK, written.StatusCode);

        var created = await FleetApi.DataAsync(written, cancellationToken);

        Assert.Equal(carried.DeliveryId, created.GetProperty("deliveryId").GetInt32());
        Assert.Equal(4, created.GetProperty("rating").GetInt32());

        Assert.Equal(nameof(RatingBand.Favourable), created.GetProperty("band").GetString());

        var mine = await ReviewApi.RowsAsync(
            await ReviewApi.ListMineAsync(client, carried.Client.Token, cancellationToken),
            cancellationToken);

        var row = Assert.Single(mine);

        Assert.Equal(carried.DeliveryId, row.GetProperty("deliveryId").GetInt32());
        Assert.Equal("водій був чемний", row.GetProperty("text").GetString());
        Assert.Equal(clock.Now, row.GetProperty("createdAt").GetDateTimeOffset());

        var all = await ReviewApi.RowsAsync(
            await ReviewApi.ListAsync(client, dispatcher, cancellationToken),
            cancellationToken);

        var moderated = Assert.Single(all);

        Assert.Equal(carried.Client.ClientId, moderated.GetProperty("client").GetProperty("id").GetInt32());
        Assert.Equal(carried.Driver.DriverId, moderated.GetProperty("driver").GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task A_failed_delivery_can_be_reviewed_too()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(
            client, dispatcher, cancellationToken, DeliveryStatus.Failed);

        using var written = await ReviewApi.WriteAsync(
            client, carried.Client.Token, carried.DeliveryId, 1, "нічого не привезли", cancellationToken);

        Assert.Equal(HttpStatusCode.OK, written.StatusCode);

        var created = await FleetApi.DataAsync(written, cancellationToken);

        Assert.Equal(nameof(RatingBand.Unfavourable), created.GetProperty("band").GetString());
    }

    [Fact]
    public async Task Two_authors_racing_for_one_delivery_leave_exactly_one_row_and_one_409()
    {
        // Both requests are in flight before either commits, so only the unique index can keep it to one row.
        // Assert the pair, not which one won.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);

        var first = ReviewApi.WriteAsync(
            client, carried.Client.Token, carried.DeliveryId, 5, "перший", cancellationToken);
        var second = ReviewApi.WriteAsync(
            client, carried.Client.Token, carried.DeliveryId, 1, "другий", cancellationToken);

        var responses = await Task.WhenAll(first, second);

        try
        {
            var statuses = responses.Select(response => response.StatusCode).Order().ToArray();

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], statuses);

            var loser = responses.Single(response => response.StatusCode == HttpStatusCode.Conflict);

            await FleetApi.AssertFailureAsync(
                loser,
                HttpStatusCode.Conflict,
                ErrorCode.PERSISTENCE_UNIQUE_VIOLATION,
                cancellationToken);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }

        // A 409 beside a second stored row would satisfy the status assertions above.
        var all = await ReviewApi.RowsAsync(
            await ReviewApi.ListAsync(client, dispatcher, cancellationToken),
            cancellationToken);

        Assert.Single(all);
    }

    [Theory]
    [InlineData(DeliveryStatus.Pending)]
    [InlineData(DeliveryStatus.InTransit)]
    public async Task A_delivery_that_has_not_been_carried_cannot_be_reviewed(DeliveryStatus status)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken, status);

        using var refused = await ReviewApi.WriteAsync(
            client, carried.Client.Token, carried.DeliveryId, 5, "зарано", cancellationToken);

        await FleetApi.AssertFailureAsync(
            refused,
            HttpStatusCode.UnprocessableEntity,
            ErrorCode.REVIEW_DELIVERY_NOT_COMPLETED,
            cancellationToken);

        var all = await ReviewApi.RowsAsync(
            await ReviewApi.ListAsync(client, dispatcher, cancellationToken),
            cancellationToken);

        Assert.Empty(all);
    }

    [Fact]
    public async Task A_client_reviewing_somebody_elses_delivery_is_told_it_does_not_exist()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);
        var stranger = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        using var refused = await ReviewApi.WriteAsync(
            client, stranger.Token, carried.DeliveryId, 1, "не моє", cancellationToken);

        await FleetApi.AssertFailureAsync(
            refused,
            HttpStatusCode.NotFound,
            ErrorCode.COMMON_NOT_FOUND,
            cancellationToken);

        using var missing = await ReviewApi.WriteAsync(
            client, stranger.Token, 999_999, 1, "не існує", cancellationToken);

        await FleetApi.AssertFailureAsync(
            missing,
            HttpStatusCode.NotFound,
            ErrorCode.COMMON_NOT_FOUND,
            cancellationToken);
    }

    [Fact]
    public async Task Neither_an_administrator_nor_a_dispatcher_may_author_a_review()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var admin = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);

        foreach (var token in new[] { admin, dispatcher })
        {
            using var refused = await ReviewApi.WriteAsync(
                client, token, carried.DeliveryId, 5, "не мій відгук", cancellationToken);

            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.Forbidden,
                ErrorCode.AUTH_FORBIDDEN,
                cancellationToken);
        }
    }

    [Fact]
    public async Task A_driver_is_refused_on_every_review_route()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);
        var reviewId = await ReviewApi.WrittenAsync(
            client, carried.Client.Token, carried.DeliveryId, 4, cancellationToken);

        var driver = carried.Driver.Token;

        var attempts = new[]
        {
            await ReviewApi.ListAsync(client, driver, cancellationToken),
            await ReviewApi.ListMineAsync(client, driver, cancellationToken),
            await ReviewApi.WriteAsync(client, driver, carried.DeliveryId, 5, "я був чемний", cancellationToken),
            await ReviewApi.EditAsync(client, driver, reviewId, 5, "виправлено", cancellationToken),
            await ReviewApi.DeleteAsync(client, driver, reviewId, cancellationToken),
        };

        try
        {
            foreach (var attempt in attempts)
            {
                await FleetApi.AssertFailureAsync(
                    attempt, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
            }
        }
        finally
        {
            foreach (var attempt in attempts)
            {
                attempt.Dispose();
            }
        }
    }

    [Fact]
    public async Task A_client_is_refused_the_moderation_list_rather_than_shown_their_own_rows()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);

        await ReviewApi.WrittenAsync(
            client, carried.Client.Token, carried.DeliveryId, 5, cancellationToken);

        using var refused = await ReviewApi.ListAsync(client, carried.Client.Token, cancellationToken);

        await FleetApi.AssertFailureAsync(
            refused, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);

        var body = await refused.Content.ReadAsStringAsync(cancellationToken);

        Assert.DoesNotContain("deliveryId", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task An_anonymous_caller_is_refused_before_anything_is_read()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using var listed = await ReviewApi.ListAsync(client, token: null, cancellationToken);
        using var written = await ReviewApi.WriteAsync(
            client, token: null, 1, 5, "анонім", cancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, listed.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, written.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public async Task A_rating_off_the_scale_is_refused_as_a_field_error(int rating)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);

        using var refused = await ReviewApi.WriteAsync(
            client, carried.Client.Token, carried.DeliveryId, rating, "текст", cancellationToken);

        await FleetApi.AssertFailureAsync(
            refused,
            HttpStatusCode.UnprocessableEntity,
            ErrorCode.COMMON_VALIDATION_FAILED,
            cancellationToken);

        Assert.Equal(
            Localized(factory, nameof(ErrorCode.REVIEW_RATING_OUT_OF_RANGE)),
            await FieldMessageAsync(refused, "rating", cancellationToken));
    }

    [Fact]
    public async Task An_empty_or_oversized_comment_is_refused_before_the_column_sees_it()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);

        using var empty = await ReviewApi.WriteAsync(
            client, carried.Client.Token, carried.DeliveryId, 5, string.Empty, cancellationToken);

        using var oversized = await ReviewApi.WriteAsync(
            client,
            carried.Client.Token,
            carried.DeliveryId,
            5,
            new string('я', 2_001),
            cancellationToken);

        await FleetApi.AssertFailureAsync(
            empty, HttpStatusCode.UnprocessableEntity, ErrorCode.COMMON_VALIDATION_FAILED, cancellationToken);
        await FleetApi.AssertFailureAsync(
            oversized, HttpStatusCode.UnprocessableEntity, ErrorCode.COMMON_VALIDATION_FAILED, cancellationToken);

        Assert.Equal(
            Localized(factory, nameof(ErrorCode.REVIEW_TEXT_REQUIRED)),
            await FieldMessageAsync(empty, "text", cancellationToken));
        Assert.Equal(
            Localized(factory, nameof(ErrorCode.REVIEW_TEXT_TOO_LONG)),
            await FieldMessageAsync(oversized, "text", cancellationToken));

        var all = await ReviewApi.RowsAsync(
            await ReviewApi.ListAsync(client, dispatcher, cancellationToken),
            cancellationToken);

        Assert.Empty(all);
    }

    [Fact]
    public async Task A_full_length_comment_with_trailing_whitespace_is_accepted_and_stored_trimmed()
    {
        // The create path judges the trimmed text, so " \r\n" does not push 2000 characters over.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);

        var full = new string('я', CreateReviewCommandValidator.TextMaximumLength);

        using var written = await ReviewApi.WriteAsync(
            client, carried.Client.Token, carried.DeliveryId, 5, full + " \r\n", cancellationToken);

        Assert.Equal(HttpStatusCode.OK, written.StatusCode);

        var row = Assert.Single(await ReviewApi.RowsAsync(
            await ReviewApi.ListMineAsync(client, carried.Client.Token, cancellationToken),
            cancellationToken));

        Assert.Equal(full, row.GetProperty("text").GetString());
    }

    [Fact]
    public async Task An_edit_is_judged_by_the_rules_that_judged_the_write()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);

        var reviewId = await ReviewApi.WrittenAsync(
            client, carried.Client.Token, carried.DeliveryId, 5, cancellationToken);

        using var offScale = await ReviewApi.EditAsync(
            client, carried.Client.Token, reviewId, 6, "текст", cancellationToken);

        using var empty = await ReviewApi.EditAsync(
            client, carried.Client.Token, reviewId, 4, string.Empty, cancellationToken);

        using var oversized = await ReviewApi.EditAsync(
            client, carried.Client.Token, reviewId, 4, new string('я', 2_001), cancellationToken);

        foreach (var refused in new[] { offScale, empty, oversized })
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.UnprocessableEntity,
                ErrorCode.COMMON_VALIDATION_FAILED,
                cancellationToken);
        }

        Assert.Equal(
            Localized(factory, nameof(ErrorCode.REVIEW_RATING_OUT_OF_RANGE)),
            await FieldMessageAsync(offScale, "rating", cancellationToken));
        Assert.Equal(
            Localized(factory, nameof(ErrorCode.REVIEW_TEXT_REQUIRED)),
            await FieldMessageAsync(empty, "text", cancellationToken));
        Assert.Equal(
            Localized(factory, nameof(ErrorCode.REVIEW_TEXT_TOO_LONG)),
            await FieldMessageAsync(oversized, "text", cancellationToken));

        var row = Assert.Single(await ReviewApi.RowsAsync(
            await ReviewApi.ListMineAsync(client, carried.Client.Token, cancellationToken),
            cancellationToken));

        Assert.Equal(5, row.GetProperty("rating").GetInt32());
        Assert.Equal("усе добре", row.GetProperty("text").GetString());
    }

    [Theory]
    [InlineData("?limit=0")]
    [InlineData("?limit=101")]
    [InlineData("?offset=-1")]
    public async Task A_page_outside_the_bounds_is_refused_before_any_query(string query)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var author = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        using (var refused = await ReviewApi.ListAsync(client, dispatcher, cancellationToken, query))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.UnprocessableEntity,
                ErrorCode.COMMON_VALIDATION_FAILED,
                cancellationToken);
        }

        using (var refused = await ReviewApi.ListMineAsync(client, author.Token, cancellationToken, query))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.UnprocessableEntity,
                ErrorCode.COMMON_VALIDATION_FAILED,
                cancellationToken);
        }
    }

    [Fact]
    public async Task An_author_edits_and_deletes_their_own_review_and_nobody_elses()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);
        var stranger = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        var reviewId = await ReviewApi.WrittenAsync(
            client, carried.Client.Token, carried.DeliveryId, 2, cancellationToken);

        using (var refused = await ReviewApi.EditAsync(
                   client, stranger.Token, reviewId, 5, "не мій", cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                refused, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        using (var edited = await ReviewApi.EditAsync(
                   client, carried.Client.Token, reviewId, 5, "передумав", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, edited.StatusCode);

            var updated = await FleetApi.DataAsync(edited, cancellationToken);

            Assert.Equal(5, updated.GetProperty("rating").GetInt32());
            Assert.Equal("передумав", updated.GetProperty("text").GetString());
            Assert.Equal(nameof(RatingBand.Favourable), updated.GetProperty("band").GetString());
        }

        using (var refused = await ReviewApi.DeleteAsync(
                   client, stranger.Token, reviewId, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                refused, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        using (var deleted = await ReviewApi.DeleteAsync(
                   client, carried.Client.Token, reviewId, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        var all = await ReviewApi.RowsAsync(
            await ReviewApi.ListAsync(client, dispatcher, cancellationToken),
            cancellationToken);

        Assert.Empty(all);
    }

    [Fact]
    public async Task A_review_that_is_not_there_refuses_a_client_before_it_answers_an_administrator()
    {
        // Load-then-guard: swapped, a client would get 403 for someone else's review and could probe which exist.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var admin = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);
        var stranger = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        const int Missing = 999_999;

        using (var edit = await ReviewApi.EditAsync(
                   client, stranger.Token, Missing, 5, "нема такого", cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                edit, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        using (var delete = await ReviewApi.DeleteAsync(
                   client, stranger.Token, Missing, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                delete, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        }

        using (var edit = await ReviewApi.EditAsync(
                   client, admin, Missing, 5, "нема такого", cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                edit, HttpStatusCode.NotFound, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
        }

        using (var delete = await ReviewApi.DeleteAsync(client, admin, Missing, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                delete, HttpStatusCode.NotFound, ErrorCode.COMMON_NOT_FOUND, cancellationToken);
        }
    }

    [Fact]
    public async Task A_dispatcher_reads_every_review_and_may_change_none_of_them()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);

        var reviewId = await ReviewApi.WrittenAsync(
            client, carried.Client.Token, carried.DeliveryId, 3, cancellationToken);

        var all = await ReviewApi.RowsAsync(
            await ReviewApi.ListAsync(client, dispatcher, cancellationToken),
            cancellationToken);

        Assert.Single(all);

        using var edit = await ReviewApi.EditAsync(
            client, dispatcher, reviewId, 5, "виправлено", cancellationToken);
        using var delete = await ReviewApi.DeleteAsync(client, dispatcher, reviewId, cancellationToken);

        await FleetApi.AssertFailureAsync(
            edit, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
        await FleetApi.AssertFailureAsync(
            delete, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);

        using var mine = await ReviewApi.ListMineAsync(client, dispatcher, cancellationToken);

        await FleetApi.AssertFailureAsync(
            mine, HttpStatusCode.Forbidden, ErrorCode.AUTH_FORBIDDEN, cancellationToken);
    }

    [Fact]
    public async Task An_administrator_moderates_any_review_they_did_not_write()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var admin = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);
        var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);

        var reviewId = await ReviewApi.WrittenAsync(
            client, carried.Client.Token, carried.DeliveryId, 1, cancellationToken);

        using (var edited = await ReviewApi.EditAsync(
                   client, admin, reviewId, 3, "відредаговано модератором", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, edited.StatusCode);

            var updated = await FleetApi.DataAsync(edited, cancellationToken);

            Assert.Equal(3, updated.GetProperty("rating").GetInt32());
            Assert.Equal(nameof(RatingBand.Neutral), updated.GetProperty("band").GetString());
        }

        using (var deleted = await ReviewApi.DeleteAsync(client, admin, reviewId, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        var all = await ReviewApi.RowsAsync(
            await ReviewApi.ListAsync(client, admin, cancellationToken),
            cancellationToken);

        Assert.Empty(all);
    }

    [Fact]
    public async Task An_author_reads_only_the_reviews_they_wrote()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var ours = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);
        var theirs = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);

        await ReviewApi.WrittenAsync(client, ours.Client.Token, ours.DeliveryId, 5, cancellationToken);
        await ReviewApi.WrittenAsync(client, theirs.Client.Token, theirs.DeliveryId, 1, cancellationToken);

        var mine = await ReviewApi.RowsAsync(
            await ReviewApi.ListMineAsync(client, ours.Client.Token, cancellationToken),
            cancellationToken);

        var row = Assert.Single(mine);

        Assert.Equal(ours.DeliveryId, row.GetProperty("deliveryId").GetInt32());

        var all = await ReviewApi.RowsAsync(
            await ReviewApi.ListAsync(client, dispatcher, cancellationToken),
            cancellationToken);

        Assert.Equal(2, all.Length);
    }

    [Fact]
    public async Task The_list_answers_every_review_newest_first()
    {
        // PostgreSQL writes a new row version on UPDATE, so without ORDER BY the edited row comes back last.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var admin = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);

        var written = new List<int>();

        for (var index = 0; index < 3; index++)
        {
            var carried = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);

            written.Add(await ReviewApi.WrittenAsync(
                client, carried.Client.Token, carried.DeliveryId, 4, cancellationToken));
        }

        using (var edited = await ReviewApi.EditAsync(
                   client, admin, written[1], 2, "переглянуто", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        }

        var ids = (await ReviewApi.RowsAsync(
                await ReviewApi.ListAsync(client, dispatcher, cancellationToken),
                cancellationToken))
            .Select(row => row.GetProperty("id").GetInt32())
            .ToArray();

        Assert.Equal(Enumerable.Reverse(written), ids);

        var carriedAgain = await ReviewApi.DeliveryAsync(client, dispatcher, cancellationToken);
        var second = await ReviewApi.DeliveryAsync(
            client, dispatcher, cancellationToken, existing: carriedAgain.Client);

        var mine = new[]
        {
            await ReviewApi.WrittenAsync(
                client, carriedAgain.Client.Token, carriedAgain.DeliveryId, 5, cancellationToken),
            await ReviewApi.WrittenAsync(
                client, second.Client.Token, second.DeliveryId, 3, cancellationToken),
        };

        using (var edited = await ReviewApi.EditAsync(
                   client, carriedAgain.Client.Token, mine[0], 1, "передумав", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        }

        var ownIds = (await ReviewApi.RowsAsync(
                await ReviewApi.ListMineAsync(client, carriedAgain.Client.Token, cancellationToken),
                cancellationToken))
            .Select(row => row.GetProperty("id").GetInt32())
            .ToArray();

        Assert.Equal(Enumerable.Reverse(mine), ownIds);
    }

    [Fact]
    public async Task A_review_written_past_the_first_page_is_still_the_first_row_a_moderator_sees()
    {
        // Crosses the default page boundary; one more than a full page is the smallest seed that tells the orders apart.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await FleetApi.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var written = new List<int>();

        // Seeded through the context: a page of reviews over HTTP would mean a page of end-to-end deliveries.
        await using (var context = await factory.Database.ContextFactory
                         .CreateDbContextAsync(cancellationToken))
        {
            var author = (await Seed.ClientAsync(context, cancellationToken)).Id;

            written.AddRange(await ReviewDisclosureTests.SeedReviewsAsync(
                context, author, ListReviewsQueryValidator.MaximumLimit + 1, cancellationToken));
        }

        var ids = (await ReviewApi.RowsAsync(
                await ReviewApi.ListAsync(client, dispatcher, cancellationToken),
                cancellationToken))
            .Select(row => row.GetProperty("id").GetInt32())
            .ToArray();

        Assert.Equal(ListReviewsQueryValidator.MaximumLimit, ids.Length);
        Assert.Equal(written[^1], ids[0]);
        Assert.DoesNotContain(written[0], ids);
    }

    private static async Task<string> FieldMessageAsync(
        HttpResponseMessage response,
        string field,
        CancellationToken cancellationToken)
    {
        var envelope = await FleetApi.ReadAsync(response, cancellationToken);
        var fields = envelope.GetProperty("error").GetProperty("fields");

        Assert.True(
            fields.TryGetProperty(field, out var messages),
            "The envelope named no field '" + field + "': " + fields.ToString());

        return Assert.Single(messages.EnumerateArray()).GetString()!;
    }

    private static string Localized(ApiFactory factory, string key)
    {
        using var scope = factory.Services.CreateScope();

        return scope.ServiceProvider
            .GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizer<Web.Resources.ErrorMessages>>()[key];
    }
}
