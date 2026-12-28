using BirraPoint.Api.IntegrationTests.Persistence;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.Identity;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Identity;

/// <summary>
/// OrganizerResolver creates the caller's Organizer row lazily on first use — unlike
/// JudgeResolver, no row can pre-exist before an organizer's first authenticated action, since
/// organizers self-register in Keycloak rather than being invited ahead of time.
/// </summary>
public sealed class OrganizerResolverTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>
{
    private TestDb NewContext() => TestDb.Connect(fixture.ConnectionString);

    [Fact]
    public async Task CreatesAnOrganizerRowOnFirstResolution()
    {
        var sub = $"kc-organizer-{Guid.NewGuid():N}";
        var email = $"organizer-{Guid.NewGuid():N}@example.test";

        await using var db = NewContext();
        var resolver = new OrganizerResolver(db.Organization);

        var organizer = await resolver.ResolveOrCreateAsync(sub, email, emailVerified: true, "Ada", "Lovelace", TestContext.Current.CancellationToken);

        Assert.Equal(sub, organizer.KeycloakUserId);
        Assert.Equal(email, organizer.Email);
        Assert.Equal("Ada", organizer.FirstName);
        Assert.Equal("Lovelace", organizer.LastName);

        await using var verify = NewContext();
        var stored = await verify.Organizers.AsNoTracking().SingleAsync(o => o.KeycloakUserId == sub, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(email, stored.Email);
    }

    [Fact]
    public async Task ReplayReturnsTheSameRowWithoutCreatingADuplicate()
    {
        var sub = $"kc-organizer-{Guid.NewGuid():N}";
        var email = $"organizer-{Guid.NewGuid():N}@example.test";

        await using (var first = NewContext())
        {
            await new OrganizerResolver(first.Organization).ResolveOrCreateAsync(sub, email, emailVerified: true, "Ada", "Lovelace", TestContext.Current.CancellationToken);
        }

        await using var db = NewContext();
        // Different claim values on replay must not overwrite the already-created row.
        var resolved = await new OrganizerResolver(db.Organization).ResolveOrCreateAsync(sub, "other@example.test", emailVerified: true, "Other", "Name", TestContext.Current.CancellationToken);

        Assert.Equal(email, resolved.Email);
        Assert.Equal("Ada", resolved.FirstName);

        await using var verify = NewContext();
        var count = await verify.Organizers.AsNoTracking().CountAsync(o => o.KeycloakUserId == sub, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task RelinksTheExistingRowWhenTheSameEmailResolvesUnderANewSub()
    {
        var originalSub = $"kc-organizer-{Guid.NewGuid():N}";
        var newSub = $"kc-organizer-{Guid.NewGuid():N}";
        var email = $"organizer-{Guid.NewGuid():N}@example.test";

        Guid organizerId;
        await using (var first = NewContext())
        {
            var created = await new OrganizerResolver(first.Organization)
                .ResolveOrCreateAsync(originalSub, email, emailVerified: true, "Ada", "Lovelace", TestContext.Current.CancellationToken);
            organizerId = created.Id;
        }

        // Same email, but the caller's token now carries a different `sub` (e.g. the Keycloak
        // identity was recreated) — must re-link the existing row instead of attempting a second
        // insert with the same email, which would violate the unique index on Email.
        await using var db = NewContext();
        var resolved = await new OrganizerResolver(db.Organization).ResolveOrCreateAsync(newSub, email, emailVerified: true, "Ada", "Lovelace", TestContext.Current.CancellationToken);

        Assert.Equal(organizerId, resolved.Id);
        Assert.Equal(newSub, resolved.KeycloakUserId);

        await using var verify = NewContext();
        Assert.Equal(1, await verify.Organizers.AsNoTracking().CountAsync(o => o.Email == email, cancellationToken: TestContext.Current.CancellationToken));
        var stored = await verify.Organizers.AsNoTracking().SingleAsync(o => o.Email == email, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(newSub, stored.KeycloakUserId);
    }

    [Fact]
    public async Task FallsBackToPlaceholderNamesWhenGivenOrFamilyNameClaimsAreAbsent()
    {
        var sub = $"kc-organizer-{Guid.NewGuid():N}";
        var email = $"organizer-{Guid.NewGuid():N}@example.test";

        await using var db = NewContext();
        var organizer = await new OrganizerResolver(db.Organization).ResolveOrCreateAsync(sub, email, emailVerified: true, givenName: null, familyName: null, ct: TestContext.Current.CancellationToken);

        Assert.Equal("Organizer", organizer.FirstName);
        Assert.Equal(sub, organizer.LastName);
    }

    [Fact]
    public async Task AnUnverifiedEmailNeverTakesOverAnotherAccountsRow()
    {
        var originalSub = $"kc-organizer-{Guid.NewGuid():N}";
        var email = $"organizer-{Guid.NewGuid():N}@example.test";
        await using (var first = NewContext())
        {
            await new OrganizerResolver(first.Organization)
                .ResolveOrCreateAsync(originalSub, email, emailVerified: true, "Ada", "Lovelace", TestContext.Current.CancellationToken);
        }

        await using var db = NewContext();
        var exception = await Assert.ThrowsAsync<OrganizationException>(() => new OrganizerResolver(db.Organization)
            .ResolveOrCreateAsync($"kc-other-{Guid.NewGuid():N}", email, emailVerified: false, "Eve", "Other", TestContext.Current.CancellationToken));

        Assert.Equal(OrganizationError.EmailNotVerified, exception.ErrorType);
        await using var verify = NewContext();
        var stored = await verify.Organizers.AsNoTracking().SingleAsync(o => o.Email == email, TestContext.Current.CancellationToken);
        Assert.Equal(originalSub, stored.KeycloakUserId);
    }

    [Fact]
    public async Task ManyFirstUsesAtOnceEndWithOneRow()
    {
        var sub = $"kc-organizer-{Guid.NewGuid():N}";
        var email = $"organizer-{Guid.NewGuid():N}@example.test";

        var ids = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var db = NewContext();
            var organizer = await new OrganizerResolver(db.Organization)
                .ResolveOrCreateAsync(sub, email, emailVerified: true, "Ada", "Lovelace", TestContext.Current.CancellationToken);
            return organizer.Id;
        }));

        Assert.Single(ids.Distinct());
    }
}
