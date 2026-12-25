using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Errors;
using BirraPoint.Judging.Persistence;
using BirraPoint.Judging.Tables.Shared;
using BirraPoint.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.Modules.Judging.Tables.CommonComponents;

/// <summary>
/// Drives <see cref="TableAssignmentApplier.ApplyAsync"/> directly against a real PostgreSQL
/// Testcontainer (no EF InMemory): conflict-of-interest detection (FR-017) and the entries the response warns about
/// (FR-018). The Best of Show flag itself does not depend on seats (FR-226). Each test seeds its own competition, so
/// tests are independent.
/// </summary>
public sealed class TableAssignmentApplierTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string StyleCode = "21A";

    private TestDb NewDb() => TestDb.Connect(factory.ConnectionString);

    private async Task<Guid> SeedCompetitionAsync()
    {
        await using var db = NewDb();
        var competition = OrganizationSeed.Competition($"Applier {Guid.NewGuid():N}", "Test venue", new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 3), $"org-{Guid.NewGuid():N}");
        db.Competitions.Add(competition);
        await db.SaveChangesAsync();
        return competition.Id;
    }

    private async Task<Guid> SeedEntryAsync(Guid competitionId, string ownerEmail, params string[] collaboratorEmails)
    {
        await using var db = NewDb();
        // (CompetitionId, Email) is unique: one participant may own several entries.
        var participant = await db.Participants.SingleOrDefaultAsync(p => p.CompetitionId == competitionId && p.Email == ownerEmail);
        if (participant is null)
        {
            participant = new Participant { CompetitionId = competitionId, Name = "Owner", Email = ownerEmail };
            db.Participants.Add(participant);
            await db.SaveChangesAsync();
        }

        var entry = new BeerEntry
        {
            CompetitionId = competitionId,
            ParticipantId = participant.Id,
            BeerName = $"Beer {Guid.NewGuid():N}"[..12],
            StyleCode = StyleCode,
            BlindCode = $"B{Guid.NewGuid():N}"[..8],
        };
        db.BeerEntries.Add(entry);
        await db.SaveChangesAsync();

        foreach (var email in collaboratorEmails)
        {
            db.EntryCollaborators.Add(new EntryCollaborator { BeerEntryId = entry.Id, Email = email });
        }

        await db.SaveChangesAsync();
        return entry.Id;
    }

    private async Task<Guid> SeedJudgeAsync(Guid competitionId, string email)
    {
        await using var db = NewDb();
        var judge = new Judge
        {
            CompetitionId = competitionId,
            Email = email,
            DisplayName = email.Split('@')[0],
            KeycloakUserId = $"kc-{Guid.NewGuid():N}",
        };
        db.Judges.Add(judge);
        await db.SaveChangesAsync();
        return judge.Id;
    }

    private async Task<Guid> SeedTableAsync(Guid competitionId)
    {
        await using var db = NewDb();
        var table = new TastingTable(competitionId, $"T {Guid.NewGuid():N}"[..10]);
        db.TastingTables.Add(table);
        await db.SaveChangesAsync();
        return table.Id;
    }

    /// <summary>Loads the table fresh (judges + samples), applies the desired end state and saves —
    /// the Applier only stages changes; persisting them is the caller's job (as in the handlers).</summary>
    private async Task<IReadOnlyList<Guid>> ApplyAsync(Guid tableId, Guid[] judgeIds, Guid[] beerEntryIds)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var judging = scope.ServiceProvider.GetRequiredService<JudgingDbContext>();
        var table = await judging.TastingTables
            .Include(t => t.Judges)
            .Include(t => t.Samples)
            .SingleAsync(t => t.Id == tableId);
        var flaggedEntryIds = await TableAssignmentApplier.ApplyAsync(
            judging, scope.ServiceProvider.GetRequiredService<IConflictOfInterestChecker>(),
            table, judgeIds, beerEntryIds, CancellationToken.None);
        await judging.SaveChangesAsync();
        return flaggedEntryIds;
    }

    private async Task<bool> IsNotValidForBosAsync(Guid entryId)
    {
        await using var db = NewDb();
        return await db.BeerEntries.Where(e => e.Id == entryId).Select(e => e.NotValidForBos).SingleAsync();
    }

    private static string Email(string prefix) => $"{prefix}-{Guid.NewGuid():N}@brew.example";

    private static List<Dictionary<string, object?>> ConflictsOf(JudgingException ex) =>
        Assert.IsType<List<Dictionary<string, object?>>>(ex.Extensions["conflicts"]);

    private async Task AssertNothingPersistedAsync(Guid tableId, params Guid[] entryIds)
    {
        await using var db = NewDb();
        Assert.False(await db.TableJudges.AnyAsync(tj => tj.TastingTableId == tableId));
        Assert.False(await db.TableSamples.AnyAsync(ts => ts.TastingTableId == tableId));
        foreach (var entryId in entryIds)
        {
            Assert.False(await IsNotValidForBosAsync(entryId));
        }
    }

    // ---------------------------------------------------------------- persistence

    [Fact]
    public async Task ApplyStagesChangesWithoutPersistingThem()
    {
        var competitionId = await SeedCompetitionAsync();
        var email = Email("owner");
        var judgeId = await SeedJudgeAsync(competitionId, email);
        var ownedEntryId = await SeedEntryAsync(competitionId, email);
        var tableId = await SeedTableAsync(competitionId);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var judging = scope.ServiceProvider.GetRequiredService<JudgingDbContext>();
            var table = await judging.TastingTables
                .Include(t => t.Judges)
                .Include(t => t.Samples)
                .SingleAsync(t => t.Id == tableId, TestContext.Current.CancellationToken);

            // Judge owns ownedEntryId (unassigned), so the response would warn about it.
            await TableAssignmentApplier.ApplyAsync(
                judging, scope.ServiceProvider.GetRequiredService<IConflictOfInterestChecker>(),
                table, [judgeId], [], TestContext.Current.CancellationToken);

            Assert.True(judging.ChangeTracker.HasChanges());
        }

        await AssertNothingPersistedAsync(tableId, ownedEntryId);
    }

    // ---------------------------------------------------------------- COI (FR-017)

    [Fact]
    public async Task NoConflictWhenNoEmailMatches()
    {
        var competitionId = await SeedCompetitionAsync();
        var judgeId = await SeedJudgeAsync(competitionId, Email("judge"));
        var entryId = await SeedEntryAsync(competitionId, Email("owner"));
        var tableId = await SeedTableAsync(competitionId);

        await ApplyAsync(tableId, [judgeId], [entryId]);

        await using var db = NewDb();
        Assert.True(await db.TableJudges.AnyAsync(tj => tj.TastingTableId == tableId && tj.JudgeId == judgeId, TestContext.Current.CancellationToken));
        Assert.True(await db.TableSamples.AnyAsync(ts => ts.TastingTableId == tableId && ts.BeerEntryId == entryId, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ConflictWhenJudgeEmailMatchesEntryOwner()
    {
        var competitionId = await SeedCompetitionAsync();
        var email = Email("owner");
        var judgeId = await SeedJudgeAsync(competitionId, email);
        var entryId = await SeedEntryAsync(competitionId, email);
        var tableId = await SeedTableAsync(competitionId);

        var ex = await Assert.ThrowsAsync<JudgingException>(() => ApplyAsync(tableId, [judgeId], [entryId]));

        Assert.Equal(JudgingError.ConflictOfInterest, ex.ErrorType);
        var conflict = Assert.Single(ConflictsOf(ex));
        Assert.Equal(judgeId, conflict["judgeId"]);
        Assert.Equal([entryId], Assert.IsAssignableFrom<IReadOnlyList<Guid>>(conflict["beerEntryIds"]));
        await AssertNothingPersistedAsync(tableId, entryId);
    }

    [Fact]
    public async Task ConflictWhenJudgeEmailMatchesACollaborator()
    {
        var competitionId = await SeedCompetitionAsync();
        var collaboratorEmail = Email("collab");
        var judgeId = await SeedJudgeAsync(competitionId, collaboratorEmail);
        var entryId = await SeedEntryAsync(competitionId, Email("owner"), collaboratorEmail);
        var tableId = await SeedTableAsync(competitionId);

        var ex = await Assert.ThrowsAsync<JudgingException>(() => ApplyAsync(tableId, [judgeId], [entryId]));

        Assert.Equal(JudgingError.ConflictOfInterest, ex.ErrorType);
        var conflict = Assert.Single(ConflictsOf(ex));
        Assert.Equal(judgeId, conflict["judgeId"]);
        Assert.Equal([entryId], Assert.IsAssignableFrom<IReadOnlyList<Guid>>(conflict["beerEntryIds"]));
        await AssertNothingPersistedAsync(tableId, entryId);
    }

    [Fact]
    public async Task MatchingIsCaseInsensitive()
    {
        var competitionId = await SeedCompetitionAsync();
        var suffix = Guid.NewGuid().ToString("N");
        var judgeId = await SeedJudgeAsync(competitionId, $"Owner-{suffix}@Example.com");
        var entryId = await SeedEntryAsync(competitionId, $"owner-{suffix}@example.com");
        var tableId = await SeedTableAsync(competitionId);

        var ex = await Assert.ThrowsAsync<JudgingException>(() => ApplyAsync(tableId, [judgeId], [entryId]));

        Assert.Equal(JudgingError.ConflictOfInterest, ex.ErrorType);
        Assert.Single(ConflictsOf(ex));
        await AssertNothingPersistedAsync(tableId, entryId);
    }

    [Fact]
    public async Task ConflictsAreGroupedPerJudgeAcrossMultipleEntries()
    {
        var competitionId = await SeedCompetitionAsync();
        var email = Email("owner");
        var judgeId = await SeedJudgeAsync(competitionId, email);
        var ownedEntryId = await SeedEntryAsync(competitionId, email);
        var otherEntryId = await SeedEntryAsync(competitionId, Email("someone-else"));
        var tableId = await SeedTableAsync(competitionId);

        var ex = await Assert.ThrowsAsync<JudgingException>(
            () => ApplyAsync(tableId, [judgeId], [ownedEntryId, otherEntryId]));

        var conflict = Assert.Single(ConflictsOf(ex));
        Assert.Equal(judgeId, conflict["judgeId"]);
        Assert.Equal([ownedEntryId], Assert.IsAssignableFrom<IReadOnlyList<Guid>>(conflict["beerEntryIds"]));
        await AssertNothingPersistedAsync(tableId, ownedEntryId, otherEntryId);
    }

    [Fact]
    public async Task MultipleJudgesCanEachProduceTheirOwnConflict()
    {
        var competitionId = await SeedCompetitionAsync();
        var emailA = Email("a");
        var emailB = Email("b");
        var judgeAId = await SeedJudgeAsync(competitionId, emailA);
        var judgeBId = await SeedJudgeAsync(competitionId, emailB);
        var entryAId = await SeedEntryAsync(competitionId, emailA);
        var entryBId = await SeedEntryAsync(competitionId, emailB);
        var tableId = await SeedTableAsync(competitionId);

        var ex = await Assert.ThrowsAsync<JudgingException>(
            () => ApplyAsync(tableId, [judgeAId, judgeBId], [entryAId, entryBId]));

        var conflicts = ConflictsOf(ex);
        Assert.Equal(2, conflicts.Count);
        Assert.Contains(conflicts, c =>
            (Guid)c["judgeId"]! == judgeAId
            && ((IReadOnlyList<Guid>)c["beerEntryIds"]!).SequenceEqual([entryAId]));
        Assert.Contains(conflicts, c =>
            (Guid)c["judgeId"]! == judgeBId
            && ((IReadOnlyList<Guid>)c["beerEntryIds"]!).SequenceEqual([entryBId]));
        await AssertNothingPersistedAsync(tableId, entryAId, entryBId);
    }

    // ---------------------------------------------------------------- warned entries (FR-018)

    [Fact]
    public async Task AddingAJudgeReturnsAllEntriesTheyOwnCompetitionWide()
    {
        var competitionId = await SeedCompetitionAsync();
        var email = Email("judge");
        var judgeId = await SeedJudgeAsync(competitionId, email);
        var ownedUnassignedEntryId = await SeedEntryAsync(competitionId, email);
        var ownedAsCollaboratorEntryId = await SeedEntryAsync(competitionId, Email("owner"), email);
        var otherTableEntryId = await SeedEntryAsync(competitionId, Email("owner"));
        var sampleEntryId = await SeedEntryAsync(competitionId, Email("owner"));
        var otherOwnedEntryId = await SeedEntryAsync(competitionId, email);
        var otherTableId = await SeedTableAsync(competitionId);
        await using (var db = NewDb())
        {
            db.TableSamples.Add(new TableSample(otherTableId, otherOwnedEntryId));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var tableId = await SeedTableAsync(competitionId);

        var flagged = await ApplyAsync(tableId, [judgeId], [sampleEntryId, otherTableEntryId]);

        Assert.Equal(3, flagged.Count);
        Assert.Contains(ownedUnassignedEntryId, flagged);
        Assert.Contains(ownedAsCollaboratorEntryId, flagged);
        Assert.Contains(otherOwnedEntryId, flagged);
    }

    [Fact]
    public async Task TheWarnedEntriesUnionAcrossAddedJudgesWithoutDuplicates()
    {
        var competitionId = await SeedCompetitionAsync();
        var emailA = Email("a");
        var emailB = Email("b");
        var judgeAId = await SeedJudgeAsync(competitionId, emailA);
        var judgeBId = await SeedJudgeAsync(competitionId, emailB);
        var sharedEntryId = await SeedEntryAsync(competitionId, emailA, emailB);
        var soloEntryId = await SeedEntryAsync(competitionId, emailA);
        var sampleEntryId = await SeedEntryAsync(competitionId, Email("owner"));
        var tableId = await SeedTableAsync(competitionId);

        var flagged = await ApplyAsync(tableId, [judgeAId, judgeBId], [sampleEntryId]);

        Assert.Equal(2, flagged.Count);
        Assert.Contains(sharedEntryId, flagged);
        Assert.Contains(soloEntryId, flagged);
    }

    [Fact]
    public async Task JudgeOwningNoEntriesWarnsAboutNothing()
    {
        var competitionId = await SeedCompetitionAsync();
        var judgeId = await SeedJudgeAsync(competitionId, Email("judge"));
        var entryId = await SeedEntryAsync(competitionId, Email("owner"));
        var tableId = await SeedTableAsync(competitionId);

        var flagged = await ApplyAsync(tableId, [judgeId], [entryId]);

        Assert.Empty(flagged);
    }
}
