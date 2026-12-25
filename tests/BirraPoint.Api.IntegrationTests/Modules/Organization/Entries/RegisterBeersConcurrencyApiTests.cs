using System.Net;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using Npgsql;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Entries;

/// <summary>Simultaneous forms never exceed the entry limit (FR-241, SC-086). The test holds the competition's row lock
/// until the forms are queued behind it, so they really compete for the last places.</summary>
public sealed class RegisterBeersConcurrencyApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const int Forms = 20;
    private const int Places = 5;

    [Fact]
    public async Task TwentyFormsForFivePlacesRegisterExactlyFive()
    {
        var token = TestContext.Current.CancellationToken;
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer, entryLimit: Places);
        var brewers = Enumerable.Range(0, Forms).Select(_ => ClientFor(factory, NewAccount())).ToList();
        var bodies = new List<object>();
        foreach (var brewer in brewers)
        {
            bodies.Add(await FormBodyAsync(brewer, competition.Slug, [Beer(competition)]));
        }

        var sent = new List<Task<HttpResponseMessage>>();
        await using (var connection = new NpgsqlConnection(factory.ConnectionString))
        {
            await connection.OpenAsync(token);
            await using var transaction = await connection.BeginTransactionAsync(token);
            await using (var command = new NpgsqlCommand(
                "SELECT 1 FROM organization.\"Competitions\" WHERE \"Id\" = @id FOR UPDATE", connection, transaction))
            {
                command.Parameters.AddWithValue("id", competition.Id);
                Assert.NotNull(await command.ExecuteScalarAsync(token));
            }

            sent.AddRange(brewers.Zip(bodies, (brewer, body) => PostAsync(brewer, competition.Slug, body)));
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < deadline && await QueuedAsync() + sent.Count(t => t.IsCompleted) < Forms)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), token);
            }

            await transaction.CommitAsync(token);
        }

        var responses = await Task.WhenAll(sent);

        Assert.Equal(Places, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(Forms - Places, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        foreach (var refused in responses.Where(r => r.StatusCode == HttpStatusCode.Conflict))
        {
            var problem = await AssertProblemAsync(refused, HttpStatusCode.Conflict, "entry-limit-reached");
            Assert.Equal("competition", problem.GetProperty("scope").GetString());
            Assert.Equal(0, problem.GetProperty("available").GetInt32());
        }

        var entries = await EntriesAsync(factory, competition.Id);
        Assert.Equal(Places, entries.Count);
        Assert.Equal(Places, entries.Select(e => e.BlindCode).Distinct(StringComparer.Ordinal).Count());
        brewers.ForEach(b => b.Dispose());
    }

    private Task<long> QueuedAsync() => MessagingDb.CountAsync(
        factory.ConnectionString,
        "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'");
}
