using System.Net;
using System.Net.Http.Json;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using Npgsql;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.MyBeersApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Entries;

/// <summary>The organizer seats a beer while its brewer withdraws or edits it (FR-273, SC-094). The test holds the
/// beer's row lock and sends the two requests one after the other, so both have read the beer as free and they go on
/// in the order they queued: each order is run, not left to luck.</summary>
public sealed class SeatAndWithdrawConcurrencyApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task ABeerIsNeverBothWithdrawnAndAtATable(bool brewerFirst, bool intoExistingTable)
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var id = await RegisterOneAsync(brewer, competition.Slug, Beer(competition));
        var tableId = intoExistingTable ? await SeatOkAsync(organizer, competition.Id) : (Guid?)null;

        var (withdraw, seat) = await QueuedAsync(
            id,
            () => WithdrawAsync(brewer, id),
            () => tableId is { } table
                ? organizer.PutAsJsonAsync(
                    $"/api/v1/competitions/{competition.Id}/tables/{table}",
                    new { name = "Mesa existente", judgeIds = Array.Empty<Guid>(), beerEntryIds = new[] { id } },
                    TestContext.Current.CancellationToken)
                : SeatAsync(organizer, competition.Id, id),
            brewerFirst);
        using var _ = withdraw;
        using var __ = seat;

        var stored = await StoredAsync(factory, id);
        if (brewerFirst)
        {
            Assert.Equal(HttpStatusCode.NoContent, withdraw.StatusCode);
            Assert.Contains(seat.StatusCode, new[] { HttpStatusCode.BadRequest, HttpStatusCode.Conflict });
            Assert.Equal(("Withdrawn", false), (stored.Status, stored.Seated));
        }
        else
        {
            Assert.True(seat.IsSuccessStatusCode, $"seating answered {seat.StatusCode}");
            Assert.Equal("at-table", await AssertLockedAsync(withdraw));
            Assert.Equal(("Registered", true), (stored.Status, stored.Seated));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnEditThatMeetsTheSeatingIsSavedFirstOrRefused(bool brewerFirst)
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var brewer = ClientFor(factory, NewAccount());
        var id = await RegisterOneAsync(brewer, competition.Slug, Beer(competition));
        var change = Change(competition, await VersionAsync(brewer, id));

        var (edit, seat) = await QueuedAsync(
            id, () => PutAsync(brewer, id, change), () => SeatAsync(organizer, competition.Id, id), brewerFirst);
        using var _ = edit;
        using var __ = seat;

        Assert.Equal(HttpStatusCode.Created, seat.StatusCode);
        var stored = await StoredAsync(factory, id);
        if (brewerFirst)
        {
            Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
            Assert.Equal("Lupulo Manso", stored.BeerName);
        }
        else
        {
            Assert.Equal("at-table", await AssertLockedAsync(edit));
            Assert.Equal("Lupulo Feroz", stored.BeerName);
        }
    }

    private async Task<(HttpResponseMessage Brewer, HttpResponseMessage Organizer)> QueuedAsync(
        Guid entryId,
        Func<Task<HttpResponseMessage>> brewerRequest,
        Func<Task<HttpResponseMessage>> organizerRequest,
        bool brewerFirst)
    {
        var token = TestContext.Current.CancellationToken;
        Task<HttpResponseMessage> first;
        Task<HttpResponseMessage> second;
        await using (var connection = new NpgsqlConnection(factory.ConnectionString))
        {
            await connection.OpenAsync(token);
            await using var transaction = await connection.BeginTransactionAsync(token);
            await using (var command = new NpgsqlCommand(
                "SELECT 1 FROM organization.\"BeerEntries\" WHERE \"Id\" = @id FOR UPDATE", connection, transaction))
            {
                command.Parameters.AddWithValue("id", entryId);
                Assert.NotNull(await command.ExecuteScalarAsync(token));
            }

            first = brewerFirst ? brewerRequest() : organizerRequest();
            await WaitForWaitersAsync(1, first);
            second = brewerFirst ? organizerRequest() : brewerRequest();
            await WaitForWaitersAsync(2, second);

            // Both requests must be waiting for the beer: otherwise nothing overlapped.
            Assert.False(first.IsCompleted, "the first request did not wait for the beer's row");
            Assert.False(second.IsCompleted, "the second request did not wait for the beer's row");
            await transaction.CommitAsync(token);
        }

        await Task.WhenAll(first, second);
        return brewerFirst ? (await first, await second) : (await second, await first);
    }

    private async Task WaitForWaitersAsync(int waiters, Task request)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline && !request.IsCompleted
            && await MessagingDb.CountAsync(
                factory.ConnectionString,
                "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") < waiters)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken);
        }
    }
}
