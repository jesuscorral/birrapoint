using System.Net;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Contracts.Judging.IntegrationEvents;
using BirraPoint.Contracts.Organization;
using BirraPoint.Contracts.Organization.IntegrationEvents;
using BirraPoint.Publication.Dispatch.Jobs;
using BuildingBlocks.EmailSender;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.Modules.Publication.Dispatch;

/// <summary>
/// A correction of a finalized competition's evaluation refreshes the generated results (FR-083, FR-139, ADR-0047). While
/// the archive is not built the refresh only records the entry in the pipeline's pending list; the archive step applies it
/// right after the archive, so the stored sheet and the ZIP both show the corrected total whatever the order in which the
/// steps were delivered. After the archive the sheet and the ZIP are refreshed at once and nobody is emailed again. A
/// competition that is not finalized, or has no pipeline, is left alone.
/// </summary>
public sealed class RefreshAfterCorrectionTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private static readonly TimeSpan Slow = EventualAssert.PipelineTimeout;

    private static FakeEmailSender EmailOf(MessagingHost host) =>
        (FakeEmailSender)host.Services.GetRequiredService<IEmailSender>();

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

    // FR-139: the sheets exist but the archive step has not run (the state a stopped chain leaves, seeded so that no consumer is
    // in flight). The correction's refresh is only recorded in the pending list; the archive step then builds the archive and
    // republishes it, so the final sheet is the regenerated one and the final ZIP contains it.
    [Fact]
    public async Task ARefreshArrivingBeforeTheArchiveIsBuiltWaitsInThePendingListAndIsAppliedAfterTheArchive()
    {
        await using var host = NewMessagingHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var closed = await SeedClosedCompetitionAsync(host.Factory, organizer, "RefreshPending");
        var competitionId = closed.CompetitionId;
        var entry = closed.Entries[0];
        await SeedCompetitionStateAsync(host.Services, competitionId, CompetitionState.Finalized);
        await DispatchDb.SeedPipelineAsync(ConnectionString, competitionId, "Completed", "Pending");
        byte[] staleSheet = "%PDF-1.4 sheet generated before the correction"u8.ToArray();
        await DispatchDb.SeedSheetAsync(ConnectionString, entry.EntryId, staleSheet);
        var sheetBefore = Expect.NotNull(await DispatchDb.SheetAsync(ConnectionString, entry.EntryId));

        // The correction changes the stored evaluation; its refresh reaches Publication while the archive is not built.
        Assert.Equal(HttpStatusCode.OK, (await CorrectEvaluationAsync(organizer, competitionId, entry.EvaluationId)).StatusCode);
        var waiting = await EventualAssert.ValueAsync(
            async () => Expect.NotNull(await DispatchDb.PipelineAsync(ConnectionString, competitionId)),
            row => row.PendingRefreshEntryIds.Count > 0, "the refresh was recorded in the pending list", Slow);
        await EventualAssert.OutboxDrainedAsync(ConnectionString, Slow);
        Assert.Equal(entry.EntryId, Assert.Single(waiting.PendingRefreshEntryIds));
        Assert.Equal("Pending", waiting.ArchiveStatus);
        Assert.Equal(sheetBefore.GeneratedAt, (await DispatchDb.SheetAsync(ConnectionString, entry.EntryId))!.GeneratedAt);
        Assert.Null(await DispatchDb.ArchiveAsync(ConnectionString, competitionId));

        // The archive step runs: archive built from the sheets as stored, then the waiting refresh is applied.
        await PublishWithIdAsync(host.Services, new BundleZip(competitionId), Guid.NewGuid());
        await AwaitPipelineCompletedAsync(competitionId, expectedDeliveries: 1);

        await EventualAssert.TrueAsync(async () =>
        {
            var sheet = await DispatchDb.SheetAsync(ConnectionString, entry.EntryId);
            var archive = await DispatchDb.ArchiveAsync(ConnectionString, competitionId);
            if (sheet is null || archive is null || sheet.GeneratedAt <= sheetBefore.GeneratedAt)
            {
                return false;
            }

            var files = await DispatchDb.ZipEntriesAsync(archive.Bytes);
            return files.Count == 1 && files.Values.Single().AsSpan().SequenceEqual(sheet.Bytes);
        }, "the stored sheet was regenerated and the ZIP holds it", Slow);
        var after = Expect.NotNull(await DispatchDb.SheetAsync(ConnectionString, entry.EntryId));
        Assert.NotEqual(staleSheet, after.Bytes);
        var pipelineAfter = Expect.NotNull(await DispatchDb.PipelineAsync(ConnectionString, competitionId));
        Assert.Empty(pipelineAfter.PendingRefreshEntryIds);
        Assert.Equal(1, EmailOf(host).SentCount(entry.ParticipantEmail));
    }

    // FR-083, FR-139: after the archive exists a correction refreshes the sheet and the ZIP and sends no email.
    [Fact]
    public async Task ACorrectionAfterTheArchiveRefreshesTheSheetAndTheZipWithoutEmailingAgain()
    {
        await using var host = NewMessagingHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var closed = await SeedClosedCompetitionAsync(host.Factory, organizer, "RefreshAfter");
        var entry = closed.Entries[0];
        Assert.Equal(HttpStatusCode.OK, (await TransitionAsync(organizer, closed.CompetitionId, "Finalized")).StatusCode);
        await AwaitPipelineCompletedAsync(closed.CompetitionId, expectedDeliveries: 1);
        var sheetBefore = Expect.NotNull(await DispatchDb.SheetAsync(ConnectionString, entry.EntryId));
        var archiveBefore = Expect.NotNull(await DispatchDb.ArchiveAsync(ConnectionString, closed.CompetitionId));
        var deliveriesBefore = await DispatchDb.DeliveriesAsync(ConnectionString, closed.CompetitionId);
        var emailsBefore = EmailOf(host).Sent.Count;

        Assert.Equal(HttpStatusCode.OK, (await CorrectEvaluationAsync(organizer, closed.CompetitionId, entry.EvaluationId)).StatusCode);

        await EventualAssert.TrueAsync(async () =>
        {
            var sheet = await DispatchDb.SheetAsync(ConnectionString, entry.EntryId);
            var archive = await DispatchDb.ArchiveAsync(ConnectionString, closed.CompetitionId);
            return sheet is not null && archive is not null
                && sheet.GeneratedAt > sheetBefore.GeneratedAt && archive.GeneratedAt > archiveBefore.GeneratedAt;
        }, "sheet and ZIP refreshed", Slow);
        await EventualAssert.OutboxDrainedAsync(ConnectionString, Slow);

        var sheetAfter = Expect.NotNull(await DispatchDb.SheetAsync(ConnectionString, entry.EntryId));
        Assert.NotEqual(sheetBefore.Bytes, sheetAfter.Bytes);
        var files = await DispatchDb.ZipEntriesAsync((await DispatchDb.ArchiveAsync(ConnectionString, closed.CompetitionId))!.Bytes);
        Assert.True(
            files.Values.Any(f => f.AsSpan().SequenceEqual(sheetAfter.Bytes)),
            "The rebuilt ZIP does not hold the regenerated PDF with the corrected total.");
        Assert.Equal(emailsBefore, EmailOf(host).Sent.Count);
        Assert.Equal(deliveriesBefore, await DispatchDb.DeliveriesAsync(ConnectionString, closed.CompetitionId));
        var pipeline = Expect.NotNull(await DispatchDb.PipelineAsync(ConnectionString, closed.CompetitionId));
        Assert.Equal("Completed", pipeline.ArchiveStatus);
        Assert.Empty(pipeline.PendingRefreshEntryIds);
    }

    private async Task AssertSheetAndZipRefreshedAsync(Guid competitionId, Guid entryId, StoredFile sheetBefore, StoredFile archiveBefore)
    {
        await EventualAssert.TrueAsync(async () =>
        {
            var sheet = await DispatchDb.SheetAsync(ConnectionString, entryId);
            var archive = await DispatchDb.ArchiveAsync(ConnectionString, competitionId);
            return sheet is not null && archive is not null
                && sheet.GeneratedAt > sheetBefore.GeneratedAt && archive.GeneratedAt > archiveBefore.GeneratedAt;
        }, "sheet and ZIP refreshed", Slow);
        await EventualAssert.OutboxDrainedAsync(ConnectionString, Slow);

        var sheetAfter = Expect.NotNull(await DispatchDb.SheetAsync(ConnectionString, entryId));
        Assert.NotEqual(sheetBefore.Bytes, sheetAfter.Bytes);
        var files = await DispatchDb.ZipEntriesAsync(Expect.NotNull(await DispatchDb.ArchiveAsync(ConnectionString, competitionId)).Bytes);
        Assert.Contains(files.Values, f => f.AsSpan().SequenceEqual(sheetAfter.Bytes));
    }

    // FR-139, rolling deploy: a previous application version finished the legacy chain after the backfill, so the archive exists
    // while the pipeline row still says the archive is Pending. The archive that exists decides: the refresh is applied now and
    // nothing is left waiting in the pending list.
    [Fact]
    public async Task ARefreshIsAppliedWhenTheArchiveExistsEvenThoughThePipelineStillSaysPending()
    {
        await using var host = NewMessagingHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var closed = await SeedClosedCompetitionAsync(host.Factory, organizer, "RefreshStaleStatus");
        var competitionId = closed.CompetitionId;
        var entry = closed.Entries[0];
        await SeedCompetitionStateAsync(host.Services, competitionId, CompetitionState.Finalized);
        await DispatchDb.SeedPipelineAsync(ConnectionString, competitionId, "Completed", "Pending");
        await DispatchDb.SeedSheetAsync(ConnectionString, entry.EntryId, "%PDF-1.4 sheet generated before the correction"u8.ToArray());
        await DispatchDb.SeedArchiveAsync(ConnectionString, competitionId, "PK stale archive"u8.ToArray());
        var sheetBefore = Expect.NotNull(await DispatchDb.SheetAsync(ConnectionString, entry.EntryId));
        var archiveBefore = Expect.NotNull(await DispatchDb.ArchiveAsync(ConnectionString, competitionId));

        Assert.Equal(HttpStatusCode.OK, (await CorrectEvaluationAsync(organizer, competitionId, entry.EvaluationId)).StatusCode);

        await AssertSheetAndZipRefreshedAsync(competitionId, entry.EntryId, sheetBefore, archiveBefore);
        var pipeline = Expect.NotNull(await DispatchDb.PipelineAsync(ConnectionString, competitionId));
        Assert.Empty(pipeline.PendingRefreshEntryIds);
        Assert.Equal(0, EmailOf(host).SentCount(entry.ParticipantEmail));
    }

    // FR-139, rolling deploy: the archive exists but no pipeline row was ever written for the competition; the stored results are
    // still stale, so the refresh is applied.
    [Fact]
    public async Task ARefreshIsAppliedWhenTheArchiveExistsEvenThoughThereIsNoPipelineRow()
    {
        await using var host = NewMessagingHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var closed = await SeedClosedCompetitionAsync(host.Factory, organizer, "RefreshNoPipelineRow");
        var competitionId = closed.CompetitionId;
        var entry = closed.Entries[0];
        await SeedCompetitionStateAsync(host.Services, competitionId, CompetitionState.Finalized);
        await DispatchDb.SeedSheetAsync(ConnectionString, entry.EntryId, "%PDF-1.4 sheet generated before the correction"u8.ToArray());
        await DispatchDb.SeedArchiveAsync(ConnectionString, competitionId, "PK stale archive"u8.ToArray());
        var sheetBefore = Expect.NotNull(await DispatchDb.SheetAsync(ConnectionString, entry.EntryId));
        var archiveBefore = Expect.NotNull(await DispatchDb.ArchiveAsync(ConnectionString, competitionId));

        Assert.Equal(HttpStatusCode.OK, (await CorrectEvaluationAsync(organizer, competitionId, entry.EvaluationId)).StatusCode);

        await AssertSheetAndZipRefreshedAsync(competitionId, entry.EntryId, sheetBefore, archiveBefore);
        Assert.Equal(0, EmailOf(host).SentCount(entry.ParticipantEmail));
    }

    // FR-139: a competition that is not finalized has nothing to refresh, even when a stray pipeline row exists.
    [Fact]
    public async Task ARefreshForACompetitionThatIsNotFinalizedChangesNothing()
    {
        await using var host = NewMessagingHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var closed = await SeedClosedCompetitionAsync(host.Factory, organizer, "RefreshNotFinal");
        var entry = closed.Entries[0];
        await DispatchDb.SeedPipelineAsync(ConnectionString, closed.CompetitionId, "Completed", "Pending");
        var corrected = Guid.NewGuid();
        var refresh = Guid.NewGuid();

        await PublishWithIdAsync(host.Services, new EvaluationCorrected(closed.CompetitionId, entry.EntryId, entry.EvaluationId), corrected);
        await PublishWithIdAsync(host.Services, new RefreshResults(closed.CompetitionId, entry.EntryId), refresh);
        await AwaitConsumedAsync(corrected);
        await AwaitConsumedAsync(refresh);
        await EventualAssert.OutboxDrainedAsync(ConnectionString, Slow);

        var pipeline = Expect.NotNull(await DispatchDb.PipelineAsync(ConnectionString, closed.CompetitionId));
        Assert.Empty(pipeline.PendingRefreshEntryIds);
        Assert.Equal("Pending", pipeline.ArchiveStatus);
        Assert.Null(await DispatchDb.SheetAsync(ConnectionString, entry.EntryId));
        Assert.Null(await DispatchDb.ArchiveAsync(ConnectionString, closed.CompetitionId));
    }

    // FR-139: a finalized competition whose pipeline never started has nothing stale; the refresh creates nothing.
    [Fact]
    public async Task ARefreshForAFinalizedCompetitionWithoutAPipelineCreatesNothing()
    {
        await using var host = NewMessagingHost();
        using var organizer = OrganizerClient(host.Factory, NewOrganizerSub());
        var closed = await SeedClosedCompetitionAsync(host.Factory, organizer, "RefreshNoPipeline");
        var entry = closed.Entries[0];
        await SeedCompetitionStateAsync(host.Services, closed.CompetitionId, CompetitionState.Finalized);
        var corrected = Guid.NewGuid();
        var refresh = Guid.NewGuid();

        await PublishWithIdAsync(host.Services, new EvaluationCorrected(closed.CompetitionId, entry.EntryId, entry.EvaluationId), corrected);
        await PublishWithIdAsync(host.Services, new RefreshResults(closed.CompetitionId, entry.EntryId), refresh);
        await AwaitConsumedAsync(corrected);
        await AwaitConsumedAsync(refresh);
        await EventualAssert.OutboxDrainedAsync(ConnectionString, Slow);

        Assert.Equal(0, await DispatchDb.PipelineCountAsync(ConnectionString, closed.CompetitionId));
        Assert.Null(await DispatchDb.SheetAsync(ConnectionString, entry.EntryId));
        Assert.Null(await DispatchDb.ArchiveAsync(ConnectionString, closed.CompetitionId));
        Assert.Empty(EmailOf(host).Sent);
    }
}
