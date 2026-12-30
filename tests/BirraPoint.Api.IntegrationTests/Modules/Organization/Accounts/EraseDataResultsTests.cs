using System.Net;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.Modules.Publication.Dispatch;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Contracts.Organization;
using BuildingBlocks.EmailSender;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Accounts.ErasureApi;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Accounts;

/// <summary>A finished competition keeps its results without the erased person (US83).</summary>
public sealed class EraseDataResultsTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private static readonly TimeSpan Slow = EventualAssert.PipelineTimeout;

    private static HttpClient PersonClient(WebApplicationFactory<Program> host, string sub) =>
        ClientFor(host, new Person(sub, $"{sub}@brew.example", sub));

    private static FakeEmailSender EmailOf(MessagingHost host) => (FakeEmailSender)host.Services.GetRequiredService<IEmailSender>();

    private async Task<ClosedCompetition> FinishedAsync(MessagingHost host, HttpClient organizer, int entries)
    {
        var closed = await SeedClosedCompetitionAsync(host.Factory, organizer, "Borrado", entries);
        Assert.Equal(HttpStatusCode.OK, (await TransitionAsync(organizer, closed.CompetitionId, "Finalized")).StatusCode);
        await EventualAssert.TrueAsync(async () =>
        {
            var deliveries = await DispatchDb.DeliveriesAsync(ConnectionString, closed.CompetitionId);
            return deliveries.Count == entries && deliveries.All(d => d.Status == "Completed");
        }, "the results are sent", Slow);
        await EventualAssert.OutboxDrainedAsync(ConnectionString, Slow);
        return closed;
    }

    private async Task<string> ResultsAsync()
    {
        var snapshot = await WholeDatabase.SnapshotAsync(ConnectionString);
        return string.Join('\n', snapshot.Where(t => t.Key.StartsWith("judging.", StringComparison.Ordinal)).Select(t => $"{t.Key} {t.Value}"));
    }

    private static Task<HttpResponseMessage> ArchiveAsync(HttpClient organizer, Guid competitionId) =>
        organizer.GetAsync(Urls.Rel($"/api/v1/competitions/{competitionId}/results/archive"), TestContext.Current.CancellationToken);

    // FR-357, FR-359, SC-123.
    [Fact]
    public async Task TheResultsAreMadeAgainWithoutTheJudgesNameAndWithoutEmail()
    {
        ClosedCompetition closed;
        var organizerSub = NewOrganizerSub();
        await using (var host = NewMessagingHost())
        {
            using var organizer = OrganizerClient(host.Factory, organizerSub);
            closed = await FinishedAsync(host, organizer, entries: 2);
        }

        var before = await ResultsAsync();
        var oldSheet = Expect.NotNull(await DispatchDb.SheetAsync(ConnectionString, closed.Entries[0].EntryId));

        // Stopped between the commit and the delivery: the old results are already out of reach.
        await using (var stopped = NewMessagingHost(holdOutbox: true))
        {
            using var organizer = OrganizerClient(stopped.Factory, organizerSub);
            using var judge = PersonClient(stopped.Factory, closed.JudgeSub);
            await EraseOkAsync(judge);

            using var waiting = await ArchiveAsync(organizer, closed.CompetitionId);
            Assert.Equal(HttpStatusCode.Accepted, waiting.StatusCode);
            Assert.DoesNotContain("Completed", await waiting.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
            Assert.Equal(0, await DispatchDb.SheetCountAsync(ConnectionString, closed.CompetitionId));
        }

        await using var resumed = NewMessagingHost();
        using var client = OrganizerClient(resumed.Factory, organizerSub);
        var archive = await EventualAssert.ValueAsync(
            () => DispatchDb.ArchiveAsync(ConnectionString, closed.CompetitionId), a => a is not null, "the archive is made again", Slow);
        await EventualAssert.OutboxDrainedAsync(ConnectionString, Slow);

        var files = await DispatchDb.ZipEntriesAsync(archive!.Bytes);
        Assert.Equal(2, files.Count);
        var newSheet = Expect.NotNull(await DispatchDb.SheetAsync(ConnectionString, closed.Entries[0].EntryId));
        Assert.NotEqual(oldSheet.Bytes, newSheet.Bytes);
        Assert.Contains(files.Values, f => f.AsSpan().SequenceEqual(newSheet.Bytes));
        Assert.Equal(before, await ResultsAsync());
        Assert.Empty(EmailOf(resumed).Sent);
        var evaluations = await GetJsonAsync(client, $"/api/v1/competitions/{closed.CompetitionId}/entries/{closed.Entries[0].EntryId}/evaluations");
        Assert.Contains("Juez anónimo", JsonSerializer.Serialize(evaluations, Readable), StringComparison.Ordinal);
        var judgeRow = Assert.Single((await GetJsonAsync(client, $"/api/v1/competitions/{closed.CompetitionId}/judges")).EnumerateArray());
        Assert.Equal(("Juez anónimo", ""), (Text(judgeRow, "displayName"), Text(judgeRow, "email")));
        var table = Assert.Single((await GetJsonAsync(client, $"/api/v1/competitions/{closed.CompetitionId}/tables")).EnumerateArray());
        Assert.DoesNotContain("erased.invalid", table.ToString(), StringComparison.Ordinal);
    }

    private static readonly JsonSerializerOptions Readable = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // FR-357.
    [Fact]
    public async Task ABrewersBeersKeepTheirResults()
    {
        await using var host = NewMessagingHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var closed = await FinishedAsync(host, organizer, entries: 2);
        var (erased, other) = (closed.Entries[0], closed.Entries[1]);
        var before = await ResultsAsync();
        var emails = EmailOf(host).Sent.Count;
        using var brewer = PersonClient(host.Factory, erased.ParticipantEmail.Split('@')[0]);

        await EraseOkAsync(brewer);
        await EventualAssert.OutboxDrainedAsync(ConnectionString, Slow);

        Assert.Equal(before, await ResultsAsync());
        var rows = (await GetJsonAsync(organizer, $"/api/v1/competitions/{closed.CompetitionId}/registrations")).EnumerateArray()
            .ToDictionary(r => r.GetProperty("id").GetGuid());
        var row = rows[erased.EntryId];
        Assert.Equal(
            ("Participante eliminado", "", null, "Registered"),
            (Text(row, "brewerName"), Text(row, "brewerEmail"), Text(row, "beerName"), Text(row, "status")));
        Assert.Equal(other.ParticipantEmail, Text(rows[other.EntryId], "brewerEmail"));
        Assert.NotNull(await DispatchDb.SheetAsync(ConnectionString, erased.EntryId));
        var delivery = Assert.Single((await GetJsonAsync(organizer, $"/api/v1/competitions/{closed.CompetitionId}/dispatch")).EnumerateArray());
        Assert.Equal(other.ParticipantId, delivery.GetProperty("participantId").GetGuid());
        Assert.Equal(emails, EmailOf(host).Sent.Count);
    }

    // FR-355.
    [Theory]
    [InlineData(null, null, null, true)]
    [InlineData("Running", "Pending", null, true)]
    [InlineData("Completed", "Pending", null, true)]
    [InlineData("Completed", "Completed", "Pending", true)]
    [InlineData("Completed", "Completed", "Running", true)]
    [InlineData("Completed", "Completed", "Failed", false)]
    [InlineData("Completed", "Completed", "Completed", false)]
    [InlineData("Failed", "Pending", null, false)]
    [InlineData("Completed", "Failed", null, false)]
    public async Task ItWaitsWhileTheResultsAreBeingMadeOrSent(string? sheets, string? archive, string? delivery, bool refused)
    {
        await using var host = NewMessagingHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var closed = await SeedClosedCompetitionAsync(host.Factory, organizer, "Envio");
        await SeedCompetitionStateAsync(host.Services, closed.CompetitionId, CompetitionState.Finalized);
        if (sheets is not null)
        {
            await DispatchDb.SeedPipelineAsync(ConnectionString, closed.CompetitionId, sheets, archive!);
        }

        var entry = closed.Entries[0];
        if (delivery is not null)
        {
            await DispatchDb.SeedDeliveryAsync(ConnectionString, closed.CompetitionId, entry.ParticipantId, delivery, 1, entry.ParticipantEmail);
        }

        using var judge = PersonClient(host.Factory, closed.JudgeSub);
        using var brewer = PersonClient(host.Factory, entry.ParticipantEmail.Split('@')[0]);
        if (refused)
        {
            await AssertBlockedAsync(ConnectionString, judge, closed.CompetitionId, "SendingResults");
            await AssertBlockedAsync(ConnectionString, brewer, closed.CompetitionId, "SendingResults");
            return;
        }

        await EraseOkAsync(judge);
        await EraseOkAsync(brewer);
        await EventualAssert.OutboxDrainedAsync(ConnectionString, Slow);

        Assert.Empty(await DispatchDb.DeliveriesAsync(ConnectionString, closed.CompetitionId));
        Assert.Empty(EmailOf(host).Sent);
        var pipeline = Expect.NotNull(await DispatchDb.PipelineAsync(ConnectionString, closed.CompetitionId));
        Assert.Equal((sheets, archive), (pipeline.SheetsStatus, pipeline.ArchiveStatus));
    }
}
