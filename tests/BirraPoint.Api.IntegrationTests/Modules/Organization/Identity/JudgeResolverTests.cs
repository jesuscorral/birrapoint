using BirraPoint.Api.IntegrationTests.Persistence;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Identity;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Identity;

/// <summary>
/// JudgeResolver backfills Judge.KeycloakUserId (and DisplayName, when a `name` claim is
/// present) the first time a judge authenticates, matching every Judge row across competitions
/// that shares their email — the COI key (CompetitionId, Email) is not globally unique, so one
/// person can judge several competitions.
/// </summary>
public sealed class JudgeResolverTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>
{
    private TestDb NewContext() => TestDb.Connect(fixture.ConnectionString);

    [Fact]
    public async Task BackfillsKeycloakUserIdAndDisplayNameOnEveryJudgeRowSharingTheEmail()
    {
        var email = $"judge-{Guid.NewGuid():N}@example.test";
        var competitionA = NewCompetition();
        var competitionB = NewCompetition();
        var judgeA = NewJudge(competitionA.Id, email);
        var judgeB = NewJudge(competitionB.Id, email);

        await using (var seed = NewContext())
        {
            seed.AddRange(competitionA, competitionB, judgeA, judgeB);
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var db = NewContext();
        var resolver = new JudgeResolver(db.Organization);

        var resolved = await resolver.ResolveAndBackfillAsync("kc-sub-1", email, emailVerified: true, "Real Name", TestContext.Current.CancellationToken);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, resolved.Count);
        Assert.All(resolved, judge => Assert.Equal("kc-sub-1", judge.KeycloakUserId));
        Assert.All(resolved, judge => Assert.Equal("Real Name", judge.DisplayName));

        await using var verify = NewContext();
        var stored = await verify.Judges.AsNoTracking().Where(judge => judge.Email == email).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(2, stored.Count);
        Assert.All(stored, judge => Assert.Equal("kc-sub-1", judge.KeycloakUserId));
        Assert.All(stored, judge => Assert.Equal("Real Name", judge.DisplayName));
    }

    [Fact]
    public async Task AnAlreadyLinkedRowIsNotGivenToAnotherAccountWithTheSameEmail()
    {
        var email = $"judge-{Guid.NewGuid():N}@example.test";
        var competition = NewCompetition();
        var judge = NewJudge(competition.Id, email);

        await using (var seed = NewContext())
        {
            seed.AddRange(competition, judge);
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using (var first = NewContext())
        {
            await new JudgeResolver(first.Organization).ResolveAndBackfillAsync("kc-sub-2", email, emailVerified: true, "First Name", TestContext.Current.CancellationToken);
            await first.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        // Another account with the same email: the record belongs to the first one (FR-225).
        await using var db = NewContext();
        var resolved = await new JudgeResolver(db.Organization).ResolveAndBackfillAsync("kc-sub-other", email, emailVerified: true, "Other Name", TestContext.Current.CancellationToken);

        Assert.Empty(resolved);
        var stored = await db.Judges.AsNoTracking().SingleAsync(j => j.Id == judge.Id, TestContext.Current.CancellationToken);
        Assert.Equal("kc-sub-2", stored.KeycloakUserId);
        Assert.Equal("First Name", stored.DisplayName);
    }

    [Fact]
    public async Task UnmatchedEmailReturnsAnEmptyList()
    {
        await using var db = NewContext();
        var resolver = new JudgeResolver(db.Organization);

        var resolved = await resolver.ResolveAndBackfillAsync("kc-sub-3", $"nobody-{Guid.NewGuid():N}@example.test", emailVerified: true, "Someone", TestContext.Current.CancellationToken);

        Assert.Empty(resolved);
    }

    [Fact]
    public async Task ANameLessCallBackfillsTheKeycloakUserIdButLeavesDisplayNameUntouched()
    {
        var email = $"judge-{Guid.NewGuid():N}@example.test";
        var competition = NewCompetition();
        var judge = NewJudge(competition.Id, email, displayName: "Default Local Part");

        await using (var seed = NewContext())
        {
            seed.AddRange(competition, judge);
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var db = NewContext();
        var resolved = await new JudgeResolver(db.Organization).ResolveAndBackfillAsync("kc-sub-4", email, emailVerified: true, name: null, ct: TestContext.Current.CancellationToken);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var stored = Assert.Single(resolved);
        Assert.Equal("kc-sub-4", stored.KeycloakUserId);
        Assert.Equal("Default Local Part", stored.DisplayName);
    }

    [Fact]
    public async Task AnUnverifiedEmailDoesNotClaimAJudgeWithoutAccount()
    {
        var email = $"judge-{Guid.NewGuid():N}@example.test";
        var competition = NewCompetition();

        await using (var seed = NewContext())
        {
            seed.AddRange(competition, NewJudge(competition.Id, email));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var db = NewContext();
        var resolved = await new JudgeResolver(db.Organization).ResolveAndBackfillAsync(
            "kc-sub-unverified", email, emailVerified: false, "Someone", TestContext.Current.CancellationToken);

        Assert.Empty(resolved);
        await using var verify = NewContext();
        var stored = await verify.Judges.AsNoTracking().SingleAsync(j => j.Email == email, TestContext.Current.CancellationToken);
        Assert.Null(stored.KeycloakUserId);
    }

    [Fact]
    public async Task AJudgeKnownByAccountIsFoundWhateverTheEmailAndNothingIsWritten()
    {
        var sub = $"kc-{Guid.NewGuid():N}";
        var competition = NewCompetition();
        var judge = NewJudge(competition.Id, $"judge-{Guid.NewGuid():N}@example.test");
        judge.KeycloakUserId = sub;

        await using (var seed = NewContext())
        {
            seed.AddRange(competition, judge);
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var db = NewContext();
        var resolved = await new JudgeResolver(db.Organization).ResolveAndBackfillAsync(
            sub, "changed@example.test", emailVerified: false, "Another Name", TestContext.Current.CancellationToken);

        Assert.Equal(judge.Id, Assert.Single(resolved).Id);
        await using var verify = NewContext();
        var stored = await verify.Judges.AsNoTracking().SingleAsync(j => j.Id == judge.Id, TestContext.Current.CancellationToken);
        Assert.Equal("Default Name", stored.DisplayName);
    }

    private static Competition NewCompetition() => OrganizationSeed.Competition(
        $"Judge resolver test {Guid.NewGuid():N}", "Test venue", new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 2), $"kc-organizer-{Guid.NewGuid():N}");

    private static Judge NewJudge(Guid competitionId, string email, string displayName = "Default Name") => new()
    {
        CompetitionId = competitionId,
        Email = email,
        DisplayName = displayName,
    };
}
