using System.Net;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Contracts.Organization;
using BirraPoint.Contracts.Organization.IntegrationEvents;
using BirraPoint.Publication.Dispatch.Jobs;
using BuildingBlocks.EmailSender;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.Modules.Publication.Dispatch;

/// <summary>
/// The results pipeline runs as a chain of module-internal messages and consumers on the shared bus (FR-136, FR-137, SC-047,
/// ADR-0047): finalizing produces one score sheet per entry (unassigned entries included), the archive, one delivery per
/// participant that ends <c>Completed</c> and one email each; every step's message delivered twice changes nothing, and a
/// restart between steps continues without repeating a completed email. Each scenario runs on a host derived from the class
/// factory over the real transport.
/// </summary>
public sealed class ResultsPipelineFlowTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private static readonly TimeSpan Slow = EventualAssert.PipelineTimeout;

    private static FakeEmailSender EmailOf(MessagingHost host) =>
        (FakeEmailSender)host.Services.GetRequiredService<IEmailSender>();

    /// <summary>An in-evaluation competition with <paramref name="assignedEntries"/> evaluated entries and one more entry that
    /// no table holds (its own participant), so every participant owns exactly one entry.</summary>
    private static async Task<(ClosedCompetition Closed, Guid UnassignedEntryId, Guid UnassignedParticipantId, string UnassignedEmail)>
        SeedCompetitionWithUnassignedEntryAsync(MessagingHost host, HttpClient organizer, string prefix, int assignedEntries)
    {
        var closed = await SeedClosedCompetitionAsync(host.Factory, organizer, prefix, assignedEntries);
        var email = NewEmail("unassigned");
        var participantId = await SeedParticipantAsync(host.Services, closed.CompetitionId, "Unassigned Brewer", email);
        var entryId = await SeedEntryAsync(host.Services, closed.CompetitionId, participantId, "Unassigned Beer");
        return (closed, entryId, participantId, email);
    }

    private async Task AwaitPipelineCompletedAsync(Guid competitionId, int expectedDeliveries)
    {
        await EventualAssert.TrueAsync(async () =>
        {
            var pipeline = await DispatchDb.PipelineAsync(ConnectionString, competitionId);
            var deliveries = await DispatchDb.DeliveriesAsync(ConnectionString, competitionId);
            return pipeline is { SheetsStatus: "Completed", ArchiveStatus: "Completed" }
                && deliveries.Count == expectedDeliveries && deliveries.All(d => d.Status == "Completed");
        }, "pipeline and every delivery Completed", Slow);
        await EventualAssert.OutboxDrainedAsync(ConnectionString, Slow);
    }

    // FR-136, FR-137, SC-047: the whole chain from the finalize commit to the emails.
    [Fact]
    public async Task FinalizingProducesOneSheetPerEntryTheArchiveCompletedDeliveriesAndOneEmailPerParticipant()
    {
        await using var host = NewMessagingHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var (closed, unassignedEntryId, unassignedParticipantId, unassignedEmail) =
            await SeedCompetitionWithUnassignedEntryAsync(host, organizer, "PipelineFlow", assignedEntries: 2);
        var participants = closed.Entries.Select(e => (e.ParticipantId, e.ParticipantEmail))
            .Append((unassignedParticipantId, unassignedEmail)).ToList();

        Assert.Equal(HttpStatusCode.OK, (await TransitionAsync(organizer, closed.CompetitionId, "Finalized")).StatusCode);
        await AwaitPipelineCompletedAsync(closed.CompetitionId, participants.Count);

        Assert.Equal(participants.Count, await DispatchDb.SheetCountAsync(ConnectionString, closed.CompetitionId));
        Assert.NotNull(await DispatchDb.SheetAsync(ConnectionString, unassignedEntryId));
        var archive = Expect.NotNull(await DispatchDb.ArchiveAsync(ConnectionString, closed.CompetitionId));
        Assert.Equal(participants.Count, (await DispatchDb.ZipEntriesAsync(archive.Bytes)).Count);
        var pipeline = Expect.NotNull(await DispatchDb.PipelineAsync(ConnectionString, closed.CompetitionId));
        Assert.Empty(pipeline.PendingRefreshEntryIds);
        var deliveries = await DispatchDb.DeliveriesAsync(ConnectionString, closed.CompetitionId);
        Assert.All(deliveries, d =>
        {
            Assert.Equal(0, d.Attempts);
            Assert.Null(d.LastError);
            Assert.NotNull(d.SentAt);
        });
        foreach (var (participantId, email) in participants)
        {
            Assert.Equal(1, EmailOf(host).SentCount(email));
            Assert.Contains(deliveries, d => d.ParticipantId == participantId);
            var sent = Assert.Single(EmailOf(host).Sent, s => string.Equals(s.ToEmail, email, StringComparison.OrdinalIgnoreCase));
            Assert.All(sent.Attachments, a => Assert.Equal("application/pdf", a.ContentType));
            Assert.Single(sent.Attachments);
        }
    }

    // SC-047: every step message delivered again, with new message ids, leaves sheets, archive, deliveries and emails as they were.
    [Fact]
    public async Task EveryStepMessageDeliveredAgainChangesNothing()
    {
        await using var host = NewMessagingHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var (closed, unassignedEntryId, unassignedParticipantId, unassignedEmail) =
            await SeedCompetitionWithUnassignedEntryAsync(host, organizer, "PipelineReplay", assignedEntries: 1);
        var participantIds = closed.Entries.Select(e => e.ParticipantId).Append(unassignedParticipantId).ToList();
        var emails = closed.Entries.Select(e => e.ParticipantEmail).Append(unassignedEmail).ToList();
        Assert.Equal(HttpStatusCode.OK, (await TransitionAsync(organizer, closed.CompetitionId, "Finalized")).StatusCode);
        await AwaitPipelineCompletedAsync(closed.CompetitionId, participantIds.Count);
        var sheetBefore = Expect.NotNull(await DispatchDb.SheetAsync(ConnectionString, unassignedEntryId));
        var archiveBefore = Expect.NotNull(await DispatchDb.ArchiveAsync(ConnectionString, closed.CompetitionId));
        var deliveriesBefore = await DispatchDb.DeliveriesAsync(ConnectionString, closed.CompetitionId);

        var replayed = new List<Guid>();
        async Task ReplayAsync<T>(T message)
            where T : class
        {
            var id = Guid.NewGuid();
            replayed.Add(id);
            await PublishWithIdAsync(host.Services, message, id);
        }

        await ReplayAsync(new CompetitionFinalized(closed.CompetitionId));
        await ReplayAsync(new GeneratePdfs(closed.CompetitionId));
        await ReplayAsync(new BundleZip(closed.CompetitionId));
        foreach (var participantId in participantIds)
        {
            await ReplayAsync(new SendResultEmail(closed.CompetitionId, participantId));
        }

        foreach (var id in replayed)
        {
            await AwaitConsumedAsync(id);
        }

        await EventualAssert.OutboxDrainedAsync(ConnectionString, Slow);
        Assert.Equal(sheetBefore.GeneratedAt, (await DispatchDb.SheetAsync(ConnectionString, unassignedEntryId))!.GeneratedAt);
        Assert.Equal(archiveBefore.GeneratedAt, (await DispatchDb.ArchiveAsync(ConnectionString, closed.CompetitionId))!.GeneratedAt);
        Assert.Equal(participantIds.Count, await DispatchDb.SheetCountAsync(ConnectionString, closed.CompetitionId));
        Assert.Equal(1, await DispatchDb.PipelineCountAsync(ConnectionString, closed.CompetitionId));
        var deliveriesAfter = await DispatchDb.DeliveriesAsync(ConnectionString, closed.CompetitionId);
        Assert.Equal(deliveriesBefore, deliveriesAfter);
        Assert.All(emails, email => Assert.Equal(1, EmailOf(host).SentCount(email)));
    }

    // SC-047: a message delivered three times under the same id and a second finalize message with another id both leave one chain.
    [Fact]
    public async Task ARepeatedFinalizeMessageStartsOneChainWithOneEmailPerParticipant()
    {
        await using var host = NewMessagingHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var closed = await SeedClosedCompetitionAsync(host.Factory, organizer, "PipelineDouble", entryCount: 2);
        var sameId = Guid.NewGuid();

        for (var i = 0; i < 3; i++)
        {
            await PublishWithIdAsync(host.Services, new CompetitionFinalized(closed.CompetitionId), sameId);
        }

        await PublishWithIdAsync(host.Services, new CompetitionFinalized(closed.CompetitionId), Guid.NewGuid());
        await AwaitPipelineCompletedAsync(closed.CompetitionId, closed.Entries.Count);
        await AwaitConsumedAsync(sameId);

        Assert.Equal(1, await DispatchDb.PipelineCountAsync(ConnectionString, closed.CompetitionId));
        Assert.Equal(closed.Entries.Count, await DispatchDb.SheetCountAsync(ConnectionString, closed.CompetitionId));
        Assert.All(closed.Entries, e => Assert.Equal(1, EmailOf(host).SentCount(e.ParticipantEmail)));
    }

    // FR-136: the sheets step committed and the process stopped before the archive step (state seeded, so no consumer is in
    // flight): the next process runs the archive step, creates one delivery per participant and nobody is emailed twice.
    [Fact]
    public async Task AProcessContinuingAnInterruptedChainFinishesItWithOneEmailPerParticipant()
    {
        await using var host = NewMessagingHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var closed = await SeedClosedCompetitionAsync(host.Factory, organizer, "PipelineInterrupted", entryCount: 2);
        await SeedCompetitionStateAsync(host.Services, closed.CompetitionId, CompetitionState.Finalized);
        await DispatchDb.SeedPipelineAsync(ConnectionString, closed.CompetitionId, "Completed", "Pending");
        foreach (var entry in closed.Entries)
        {
            await DispatchDb.SeedSheetAsync(ConnectionString, entry.EntryId, "%PDF-1.4 sheet of an earlier run"u8.ToArray());
        }

        await PublishWithIdAsync(host.Services, new BundleZip(closed.CompetitionId), Guid.NewGuid());
        await AwaitPipelineCompletedAsync(closed.CompetitionId, closed.Entries.Count);

        Assert.All(closed.Entries, e => Assert.Equal(1, EmailOf(host).SentCount(e.ParticipantEmail)));
        var archive = Expect.NotNull(await DispatchDb.ArchiveAsync(ConnectionString, closed.CompetitionId));
        Assert.Equal(closed.Entries.Count, (await DispatchDb.ZipEntriesAsync(archive.Bytes)).Count);
        Assert.Equal(closed.Entries.Count, await DispatchDb.SheetCountAsync(ConnectionString, closed.CompetitionId));
    }

    // FR-136: the finalize commit is stored and the process stops before delivering it; the next process starts the chain.
    [Fact]
    public async Task ARestartBetweenTheFinalizeCommitAndItsDeliveryStillRunsTheWholeChainOnce()
    {
        Guid competitionId;
        IReadOnlyList<ClosedEntry> entries;
        await using (var first = NewMessagingHost(holdOutbox: true))
        {
            using var organizer = OrganizerClient(first.Factory, NewOrganizerSub());
            var closed = await SeedClosedCompetitionAsync(first.Factory, organizer, "PipelineRestart", entryCount: 2);
            competitionId = closed.CompetitionId;
            entries = closed.Entries;
            Assert.Equal(HttpStatusCode.OK, (await TransitionAsync(organizer, competitionId, "Finalized")).StatusCode);
            Assert.Equal(1, await MassTransitDb.OutboxRowCountAsync(ConnectionString, "organization.competition-finalized", competitionId));
            Assert.Equal(0, await DispatchDb.PipelineCountAsync(ConnectionString, competitionId));
        }

        await using var second = NewMessagingHost();
        _ = second.Services;
        await AwaitPipelineCompletedAsync(competitionId, entries.Count);

        Assert.All(entries, e => Assert.Equal(1, EmailOf(second).SentCount(e.ParticipantEmail)));
        Assert.Equal(entries.Count, await DispatchDb.SheetCountAsync(ConnectionString, competitionId));
    }

    // FR-137: a process that starts after the pipeline finished and receives every step message again sends nothing.
    [Fact]
    public async Task ARestartedProcessReceivingEveryStepAgainRepeatsNoCompletedEmail()
    {
        Guid competitionId;
        IReadOnlyList<ClosedEntry> entries;
        await using (var first = NewMessagingHost())
        {
            using var organizer = OrganizerClient(first.Factory, NewOrganizerSub());
            var closed = await SeedClosedCompetitionAsync(first.Factory, organizer, "PipelineRestartDone", entryCount: 2);
            competitionId = closed.CompetitionId;
            entries = closed.Entries;
            Assert.Equal(HttpStatusCode.OK, (await TransitionAsync(organizer, competitionId, "Finalized")).StatusCode);
            await AwaitPipelineCompletedAsync(competitionId, entries.Count);
            Assert.All(entries, e => Assert.Equal(1, EmailOf(first).SentCount(e.ParticipantEmail)));
        }

        await using var second = NewMessagingHost();
        var replayed = new List<Guid>();
        async Task ReplayAsync<T>(T message)
            where T : class
        {
            var id = Guid.NewGuid();
            replayed.Add(id);
            await PublishWithIdAsync(second.Services, message, id);
        }

        await ReplayAsync(new GeneratePdfs(competitionId));
        await ReplayAsync(new BundleZip(competitionId));
        foreach (var entry in entries)
        {
            await ReplayAsync(new SendResultEmail(competitionId, entry.ParticipantId));
        }

        foreach (var id in replayed)
        {
            await AwaitConsumedAsync(id);
        }

        await EventualAssert.OutboxDrainedAsync(ConnectionString, Slow);
        Assert.Empty(EmailOf(second).Sent);
        Assert.Equal(entries.Count, (await DispatchDb.DeliveriesAsync(ConnectionString, competitionId)).Count(d => d.Status == "Completed"));
    }
}
