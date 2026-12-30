using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.Modules.Organization.EntryPayments;
using BirraPoint.Api.IntegrationTests.Modules.Publication.Dispatch;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Accounts.Jobs;
using BuildingBlocks.Payments;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Accounts.ErasureApi;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.MyBeersApi;
using JudgesApi = BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications.JudgeApplicationsApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Accounts;

/// <summary>A judge or brewer erases their personal data (US81), also while they take part in a competition (US82).</summary>
public sealed class EraseDataApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..20];

    private static async Task<Guid> AcceptedJudgeAsync(HttpClient organizer, HttpClient judge, Guid competitionId, string slug, object? profile = null)
    {
        var application = await JudgesApi.ApplyOkAsync(judge, slug, profile);
        await JudgesApi.DecideOkAsync(organizer, competitionId, application, "Accepted");
        return application;
    }

    private async Task SetStateAsync(Guid competitionId, CompetitionState state)
    {
        await using var db = TestDb.Connect(factory.ConnectionString);
        await db.Competitions.Where(c => c.Id == competitionId).ExecuteUpdateAsync(s => s.SetProperty(c => c.State, state), Token);
    }

    private async Task AssertAccountClosedAsync(string sub) =>
        await EventualAssert.TrueAsync(async () =>
        {
            await using var db = TestDb.Connect(factory.ConnectionString);
            return await db.Organization.AccountErasures.AnyAsync(e => e.KeycloakUserId == sub && e.AccountClosedAt != null, Token);
        }, "the account is closed");

    /// <summary>Delivers the message again, as the delayed one would.</summary>
    private async Task CloseAgainAsync(string sub)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var id = await scope.ServiceProvider.GetTestDb().Organization.AccountErasures
            .Where(e => e.KeycloakUserId == sub).Select(e => e.Id).SingleAsync(Token);
        await scope.ServiceProvider.GetRequiredService<IBus>().Publish(new CloseErasedAccount(id), Token);
    }

    // FR-349 to FR-354, FR-360, SC-122.
    [Fact]
    public async Task NothingOfThePersonIsLeftInAnyTable()
    {
        using var organizer = OrganizerClient(factory);
        var judged = await PublishAsync(organizer);
        var entered = await PublishAsync(organizer);
        var past = await PublishAsync(organizer);
        var person = Person.New();
        using var client = ErasureApi.ClientFor(factory, person);
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["account"] = person.Sub,
            ["email"] = person.Email,
            ["name"] = person.Name,
            ["bjcp id"] = Unique("E"),
            ["rank"] = Unique("Rango"),
            ["preferred category"] = Unique("Pref"),
            ["preferences"] = Unique("Mesa con "),
            ["allergy"] = Unique("Alergia"),
            ["full name"] = Unique("Nombre "),
            ["acce"] = Unique("ACCE"),
            ["phone"] = "+34" + System.Security.Cryptography.RandomNumberGenerator.GetString("0123456789", 12),
            ["birth date"] = "1931-02-17",
            ["beer"] = Unique("Cerveza"),
            ["malts"] = Unique("Maltas"),
            ["hops"] = Unique("Lupulos"),
            ["yeast"] = Unique("Levadura"),
            ["other ingredients"] = Unique("Miel"),
            ["instructions"] = Unique("Servir"),
            ["collaborator"] = $"{Guid.NewGuid():N}@brew.example",
        };
        var profile = new
        {
            bjcpRank = values["rank"],
            bjcpId = values["bjcp id"],
            preferredCategory = values["preferred category"],
            preferences = values["preferences"],
            allergies = new
            {
                allergens = new[] { "Gluten" },
                other = values["allergy"],
                consent = new { accepted = true, version = (await JudgesApi.FormAsync(client, judged.Slug)).GetProperty("allergiesConsentVersion").GetString() },
            },
        };
        await AcceptedJudgeAsync(organizer, client, judged.Id, judged.Slug, profile);
        await AcceptedJudgeAsync(organizer, client, past.Id, past.Slug, profile);
        var brewer = Brewer(values["full name"]);
        brewer["acceMemberNumber"] = values["acce"];
        brewer["phone"] = values["phone"];
        brewer["dateOfBirth"] = values["birth date"];
        foreach (var competition in new[] { entered, past })
        {
            var beer = Beer(competition, values["beer"]);
            beer["malts"] = values["malts"];
            beer["hops"] = values["hops"];
            beer["yeast"] = values["yeast"];
            beer["otherIngredients"] = values["other ingredients"];
            beer["entryInstructions"] = values["instructions"];
            beer["collaboratorEmails"] = new[] { values["collaborator"] };
            await RegisterOkAsync(client, competition.Slug, [beer, Beer(competition, values["beer"] + " 2")], brewer);
        }

        // Leaves an audit entry of the person.
        var withdrawn = (await EntriesAsync(factory, entered.Id)).Single(e => e.BeerName!.EndsWith(" 2", StringComparison.Ordinal)).Id;
        await WithdrawOkAsync(client, withdrawn);
        using var friend = Entries.EntriesApi.ClientFor(factory, NewAccount());
        var shared = Beer(entered, "De otra persona");
        shared["collaboratorEmails"] = new[] { person.Email.ToUpperInvariant(), "otra@brew.example" };
        var sharedId = await RegisterOneAsync(friend, entered.Slug, shared);
        await SetStateAsync(past.Id, CompetitionState.Finalized);
        await DispatchDb.SeedPipelineAsync(factory.ConnectionString, past.Id, "Completed", "Completed");
        var participant = Assert.Single(await ParticipantsAsync(factory, past.Id));
        await DispatchDb.SeedDeliveryAsync(
            factory.ConnectionString, past.Id, participant.Id, "Failed", attempts: 5, lastError: $"Mailbox unavailable: {person.Email}");
        await EventualAssert.OutboxDrainedAsync(factory.ConnectionString);
        foreach (var (what, value) in values)
        {
            Assert.True((await WholeDatabase.TablesWithAsync(factory.ConnectionString, value)).Count > 0, $"The search does not find the {what}.");
        }

        await EraseOkAsync(client);

        await AssertAccountClosedAsync(person.Sub);
        Assert.True(Keycloak(factory).IsDeleted(person.Sub));
        Assert.Equal(["organization.\"AccountErasures\""], await WholeDatabase.TablesWithAsync(factory.ConnectionString, person.Sub));

        // Once its last token has expired the account id goes too.
        await using (var db = TestDb.Connect(factory.ConnectionString))
        {
            await db.Organization.AccountErasures.Where(e => e.KeycloakUserId == person.Sub)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.AccountClosedAt, DateTimeOffset.UtcNow.AddHours(-2)), Token);
        }

        await CloseAgainAsync(person.Sub);
        await EventualAssert.EqualAsync(
            0, async () => (await WholeDatabase.TablesWithAsync(factory.ConnectionString, person.Sub)).Count, "the account id is forgotten");
        foreach (var (what, value) in values)
        {
            var left = await WholeDatabase.TablesWithAsync(factory.ConnectionString, value);
            Assert.True(left.Count == 0, $"The {what} is still in {string.Join(", ", left)}.");
        }

        // The beer of the other person only loses the collaborator.
        await using var after = TestDb.Connect(factory.ConnectionString);
        Assert.Equal("De otra persona", await after.BeerEntries.Where(e => e.Id == sharedId).Select(e => e.BeerName).SingleAsync(Token));
        Assert.Equal(["otra@brew.example"], await after.EntryCollaborators.Where(c => c.BeerEntryId == sharedId).Select(c => c.Email).ToListAsync(Token));

        // A form that its owner had open is refused, or it would store the address again.
        Assert.Equal(1, await after.BeerEntries.Where(e => e.Id == sharedId).Select(e => e.Version).SingleAsync(Token));

        // The audit log still has what happened, and that there was an erasure.
        var audit = await after.AuditLogs.AsNoTracking().ToListAsync(Token);
        var actor = Assert.Single(audit, a => a.EntityId == withdrawn.ToString()).ActorUserId;
        Assert.StartsWith("erased:", actor, StringComparison.Ordinal);
        Assert.Single(audit, a => a.Action == "PersonalDataErased" && a.ActorUserId == actor);

        // What identifies nobody stays with the competition.
        var kept = await after.BeerEntries.AsNoTracking().Where(e => e.CompetitionId == past.Id).ToListAsync(Token);
        Assert.Equal(2, kept.Count);
        Assert.All(kept, beer => Assert.Equal(("21A", 6.2m, "Registered"), (beer.StyleCode, beer.AbvPercent, beer.Status.ToString())));
    }

    // FR-353: the data goes at once and the account when Keycloak answers.
    [Fact]
    public async Task TheDeletionOfTheAccountIsTriedAgainUntilItWorks()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var person = Person.New();
        using var client = ErasureApi.ClientFor(factory, person, "BREWER");
        await RegisterOkAsync(client, competition.Slug, [Beer(competition)]);
        Keycloak(factory).FailFor(person.Sub);

        await EraseOkAsync(client);

        Assert.Equal("Participante eliminado", Assert.Single(await ParticipantsAsync(factory, competition.Id)).Name);
        await EventualAssert.EqualAsync(1, () => Task.FromResult(Keycloak(factory).Refused(person.Sub)), "a first try");
        await EventualAssert.OutboxDrainedAsync(factory.ConnectionString);
        Assert.Equal(1, Keycloak(factory).Refused(person.Sub));

        Keycloak(factory).Recover(person.Sub);
        await CloseAgainAsync(person.Sub);

        await AssertAccountClosedAsync(person.Sub);
        Assert.True(Keycloak(factory).IsDeleted(person.Sub));
    }

    // FR-353: a token outlives its account for some minutes.
    [Fact]
    public async Task AnErasedAccountCreatesNothingWithATokenThatIsStillValid()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var person = Person.New();
        using var client = ErasureApi.ClientFor(factory, person);
        var form = await FormBodyAsync(client, competition.Slug, [Beer(competition)]);
        await EraseOkAsync(client);
        await AssertAccountClosedAsync(person.Sub);

        using var applied = await JudgesApi.ApplyAsync(client, competition.Slug);
        using var registered = await PostAsync(client, competition.Slug, form);
        using var granted = await client.PostAsJsonAsync("/api/v1/me/roles", new { role = "ORGANIZER" }, Token);
        using var asOrganizer = ErasureApi.ClientFor(factory, person, "ORGANIZER");
        using var created = await asOrganizer.PostAsJsonAsync("/api/v1/competitions", CompetitionBody(), Token);

        foreach (var response in new[] { applied, registered, granted, created })
        {
            await AssertProblemAsync(response, HttpStatusCode.Conflict, "account-erased");
        }

        // Pressed twice.
        await EraseOkAsync(client);
        await using var db = TestDb.Connect(factory.ConnectionString);
        Assert.Equal(1, await db.Organization.AccountErasures.CountAsync(e => e.KeycloakUserId == person.Sub, Token));
    }

    private static object CompetitionBody() => new
    {
        name = $"Cata {Guid.NewGuid():N}",
        venue = "Centro",
        startDate = "2027-08-01",
        endDate = "2027-08-03",
        registrationStart = "2027-05-01",
        registrationEnd = "2027-06-01",
    };

    // FR-352, FR-360: the competitions need their organizer.
    [Fact]
    public async Task AnOrganizersAccountStaysWithoutItsJudgeAndBrewerRoles()
    {
        var person = Person.New();
        using var asOrganizer = ErasureApi.ClientFor(factory, person, "ORGANIZER");
        var ownId = (await PublishAsync(asOrganizer)).Id;
        using var other = OrganizerClient(factory);
        var competition = await PublishAsync(other);

        // A token from before the role: the competitions decide.
        using var client = ErasureApi.ClientFor(factory, person, "JUDGE");
        await AcceptedJudgeAsync(other, client, competition.Id, competition.Slug);
        Assert.True((await PreviewAsync(client)).GetProperty("keepsAccount").GetBoolean());

        await EraseOkAsync(client);

        await AssertAccountClosedAsync(person.Sub);
        Assert.False(Keycloak(factory).IsDeleted(person.Sub));
        Assert.Equal(["BREWER", "JUDGE"], Keycloak(factory).RemovedRoles(person.Sub).Order(StringComparer.Ordinal));
        Assert.Empty(await JudgesApi.JudgesAsync(other, competition.Id));
        await GetJsonAsync(asOrganizer, $"/api/v1/competitions/{ownId}");
        using var another = await asOrganizer.PostAsJsonAsync("/api/v1/competitions", CompetitionBody(), Token);
        Assert.Equal(HttpStatusCode.Created, another.StatusCode);
        await using var db = TestDb.Connect(factory.ConnectionString);
        Assert.True(await db.AuditLogs.AnyAsync(a => a.EntityId == ownId.ToString() && a.ActorUserId == person.Sub, Token));
    }

    // FR-352: the token is older than the role, and there is no competition yet.
    [Fact]
    public async Task AnAccountThatHasJustBecomeAnOrganizersIsNotDeleted()
    {
        var person = Person.New();
        using var client = ErasureApi.ClientFor(factory, person, "BREWER");
        using var granted = await client.PostAsJsonAsync("/api/v1/me/roles", new { role = "ORGANIZER" }, Token);
        Assert.Equal(HttpStatusCode.NoContent, granted.StatusCode);

        await EraseOkAsync(client);

        await AssertAccountClosedAsync(person.Sub);
        Assert.False(Keycloak(factory).IsDeleted(person.Sub));
        Assert.Equal(2, Keycloak(factory).RemovedRoles(person.Sub).Count);
        using var organizer = ErasureApi.ClientFor(factory, person, "ORGANIZER");
        using var created = await organizer.PostAsJsonAsync("/api/v1/competitions", CompetitionBody(), Token);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    }

    // FR-346, FR-348.
    [Fact]
    public async Task ItNeedsTheExactWordAndTheRoleOfAJudgeOrBrewer()
    {
        var person = Person.New();
        using var client = ErasureApi.ClientFor(factory, person, "BREWER");
        foreach (var word in new[] { null, "", "borrar", "BORRAR " })
        {
            using var refused = await EraseAsync(client, word);
            Assert.Equal(["confirmation"], await AssertInvalidAsync(refused));
        }

        using var organizer = ErasureApi.ClientFor(factory, person, "ORGANIZER");
        using var anonymous = factory.CreateClient();
        foreach (var (caller, status) in new[] { (organizer, HttpStatusCode.Forbidden), (anonymous, HttpStatusCode.Unauthorized) })
        {
            using var preview = await caller.GetAsync(Urls.Rel(ErasureApi.Path), Token);
            using var erase = await EraseAsync(caller);
            Assert.Equal((status, status), (preview.StatusCode, erase.StatusCode));
        }

        await using var db = TestDb.Connect(factory.ConnectionString);
        Assert.False(await db.Organization.AccountErasures.AnyAsync(e => e.KeycloakUserId == person.Sub, Token));
    }

    [Fact]
    public async Task ANewAccountWithTheSameEmailStartsFromNothing()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var person = Person.New();
        using var client = ErasureApi.ClientFor(factory, person);
        await RegisterOkAsync(client, competition.Slug, [Beer(competition)], Brewer("Nombre Anterior"));
        await AcceptedJudgeAsync(organizer, client, competition.Id, competition.Slug, new { bjcpId = "E1234" });
        await EraseOkAsync(client);

        using var again = ErasureApi.ClientFor(factory, person with { Sub = Guid.NewGuid().ToString() });

        Assert.DoesNotContain("Nombre Anterior", (await FormAsync(again, competition.Slug)).ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("E1234", (await JudgesApi.FormAsync(again, competition.Slug)).ToString(), StringComparison.Ordinal);
        Assert.Empty(await MineAsync(again));
        await RegisterOkAsync(again, competition.Slug, [Beer(competition)]);
        await JudgesApi.ApplyOkAsync(again, competition.Slug);
    }

    // FR-356.
    [Fact]
    public async Task AJudgeLeavesACompetitionThatHasNotReachedTheEvaluation()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var person = Person.New();
        using var client = ErasureApi.ClientFor(factory, person, "JUDGE");
        await AcceptedJudgeAsync(organizer, client, competition.Id, competition.Slug);
        var judgeId = await JudgesApi.JudgeIdAsync(organizer, competition.Id, person.Email);
        using var brewer = Entries.EntriesApi.ClientFor(factory, NewAccount());
        var beer = Beer(competition);
        beer["collaboratorEmails"] = new[] { person.Email };
        var entry = await RegisterOneAsync(brewer, competition.Slug, beer);
        Assert.True(await JudgesApi.NotValidForBosAsync(factory, entry));
        using var table = await JudgesApi.CreateTableAsync(organizer, competition.Id, "Mesa 1", judgeId);
        Assert.Equal(HttpStatusCode.Created, table.StatusCode);
        var withdrawal = Assert.Single((await PreviewAsync(client)).GetProperty("withdrawals").EnumerateArray());
        Assert.Equal(
            (competition.Id, competition.Name, true, 0),
            (withdrawal.GetProperty("id").GetGuid(), Text(withdrawal, "name"), withdrawal.GetProperty("judge").GetBoolean(),
                withdrawal.GetProperty("beers").GetInt32()));

        await EraseOkAsync(client);

        Assert.Empty(await JudgesApi.JudgesAsync(organizer, competition.Id));
        var board = Assert.Single((await GetJsonAsync(organizer, $"/api/v1/competitions/{competition.Id}/tables")).EnumerateArray());
        Assert.Empty(board.GetProperty("judges").EnumerateArray());
        Assert.False(await JudgesApi.NotValidForBosAsync(factory, entry));
        var application = Assert.Single(await JudgesApi.ApplicationsAsync(organizer, competition.Id));
        Assert.Equal(("Juez anónimo", "", "Withdrawn"), (Text(application, "displayName"), Text(application, "email"), Text(application, "status")));
    }

    // FR-356.
    [Fact]
    public async Task ABrewersBeersLeaveTheTableAndFreeTheirPlaces()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer, entryLimit: 1);
        var person = Person.New();
        using var client = ErasureApi.ClientFor(factory, person, "BREWER");
        var entry = await RegisterOneAsync(client, competition.Slug, Beer(competition));
        await SeatOkAsync(organizer, competition.Id, entry);

        await EraseOkAsync(client);

        var (status, name, seated) = await Entries.MyBeersApi.StoredAsync(factory, entry);
        Assert.Equal(("Withdrawn", null, false), (status, name, seated));
        var row = Assert.Single((await GetJsonAsync(organizer, $"/api/v1/competitions/{competition.Id}/registrations")).EnumerateArray());
        Assert.Equal(("Participante eliminado", "", "Withdrawn"), (Text(row, "brewerName"), Text(row, "brewerEmail"), Text(row, "status")));
        using var next = Entries.EntriesApi.ClientFor(factory, NewAccount());
        await RegisterOkAsync(next, competition.Slug, [Beer(competition)]);
    }

    // FR-356, FR-358.
    [Fact]
    public async Task APendingPaymentIsCancelledAndALateChargeIsLeftToBeReturned()
    {
        var (organizer, accountId) = await PaidEntriesApi.ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PaidEntriesApi.PublishPaidAsync(organizer);
        var person = Person.New();
        using var brewer = ErasureApi.ClientFor(factory, person, "BREWER");
        var paid = await PaidEntriesApi.RegisterPaidAsync(brewer, competition);
        await PaidEntriesApi.PayAsync(factory, paid.Id);
        var expired = await PaidEntriesApi.RegisterPaidAsync(brewer, competition);
        await PaidEntriesApi.ElapseAsync(factory, expired.Id, 36);
        var pending = await PaidEntriesApi.RegisterPaidAsync(brewer, competition);
        var charged = await PaidEntriesApi.RegisterPaidAsync(brewer, competition);
        await EventualAssert.OutboxDrainedAsync(factory.ConnectionString);
        var before = await PaidEntriesApi.StoredAsync(factory, paid.Id);
        var checkout = (await PaidEntriesApi.StoredAsync(factory, pending.Id)).CheckoutId!;
        var preview = await PreviewAsync(brewer);
        Assert.Equal(1, preview.GetProperty("paidBeers").GetInt32());
        Assert.Equal(3, Assert.Single(preview.GetProperty("withdrawals").EnumerateArray()).GetProperty("beers").GetInt32());

        // The provider has taken this charge, and says so only afterwards.
        var gateway = FaultyPaymentGateway.Of(factory);
        var late = gateway.NotifyCheckoutCompleted((await PaidEntriesApi.StoredAsync(factory, charged.Id)).CheckoutId!);

        await EraseOkAsync(brewer);

        foreach (var payment in new[] { pending, charged })
        {
            Assert.Equal(("Cancelled", "Withdrawn"), await PaidEntriesApi.StateAsync(factory, payment.Id));
        }

        Assert.Equal(("Paid", "Withdrawn"), await PaidEntriesApi.StateAsync(factory, paid.Id));
        Assert.Equal(CheckoutState.Expired, await gateway.GetCheckoutStateAsync(accountId, checkout, Token));
        var after = await PaidEntriesApi.StoredAsync(factory, paid.Id);
        Assert.Equal(
            (before.PaymentIntentId, before.TotalCents, before.Currency, before.ConfirmedAt),
            (after.PaymentIntentId, after.TotalCents, after.Currency, after.ConfirmedAt));
        Assert.NotNull(after.PaymentIntentId);
        Assert.Null(after.CheckoutUrl);
        Assert.DoesNotContain(
            await PaidEntriesApi.AuditAsync(factory, pending.Id), a => a.Actor.Contains(person.Sub, StringComparison.Ordinal));

        var organizerEmail = await PaidEntriesApi.OrganizerEmailAsync(factory, accountId);
        var sent = Emails(factory).Sent.Count;
        await PaidEntriesApi.NotifyOkAsync(factory, late);
        await PaidEntriesApi.PayAsync(factory, expired.Id);
        Assert.Equal(("RefundDue", "Withdrawn"), await PaidEntriesApi.StateAsync(factory, charged.Id));
        Assert.Equal(("RefundDue", "Expired"), await PaidEntriesApi.StateAsync(factory, expired.Id));
        // Now and then the outbox takes ten seconds to deliver a message.
        await EventualAssert.EqualAsync(
            2, () => Task.FromResult(Emails(factory).SentCount(organizerEmail)), "both notices", EventualAssert.PipelineTimeout);
        await AssertEmailCountAsync(factory, organizerEmail, 2);
        Assert.Equal(sent + 2, Emails(factory).Sent.Count);
    }

    [Fact]
    public async Task ItIsRefusedWhenThePaymentPageCannotBeClosed()
    {
        var (organizer, _) = await PaidEntriesApi.ChargingOrganizerAsync(factory);
        using var client = organizer;
        var competition = await PaidEntriesApi.PublishPaidAsync(organizer);
        using var brewer = ErasureApi.ClientFor(factory, Person.New(), "BREWER");
        await PaidEntriesApi.RegisterPaidAsync(brewer, competition);
        await EventualAssert.OutboxDrainedAsync(factory.ConnectionString);
        var before = await WholeDatabase.SnapshotAsync(factory.ConnectionString);
        var gateway = FaultyPaymentGateway.Of(factory);
        gateway.Fault = PaymentError.ProviderUnavailable;
        try
        {
            using var response = await EraseAsync(brewer);
            await AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, "payments-unavailable");
        }
        finally
        {
            gateway.Fault = null;
        }

        Assert.Equal(before, await WholeDatabase.SnapshotAsync(factory.ConnectionString));
        await EraseOkAsync(brewer);
    }

    // FR-355, SC-126.
    [Fact]
    public async Task DuringTheEvaluationNothingChanges()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var judge = ErasureApi.ClientFor(factory, Person.New("juez"));
        await AcceptedJudgeAsync(organizer, judge, competition.Id, competition.Slug);
        using var brewer = ErasureApi.ClientFor(factory, Person.New("cervecero"));
        await RegisterOkAsync(brewer, competition.Slug, [Beer(competition)]);
        using var rejected = ErasureApi.ClientFor(factory, Person.New("rechazado"));
        var application = await JudgesApi.ApplyOkAsync(rejected, competition.Slug);
        await JudgesApi.DecideOkAsync(organizer, competition.Id, application, "Rejected");
        await WithdrawOkAsync(rejected, await RegisterOneAsync(rejected, competition.Slug, Beer(competition)));
        await JudgesApi.TransitionAsync(organizer, competition.Id, "InEvaluation");

        await AssertBlockedAsync(factory.ConnectionString, judge, competition.Id, "InEvaluation");
        await AssertBlockedAsync(factory.ConnectionString, brewer, competition.Id, "InEvaluation");

        // Someone who does not take part is not held back.
        Assert.Empty((await PreviewAsync(rejected)).GetProperty("blockedBy").EnumerateArray());
        await EraseOkAsync(rejected);
        Assert.Contains(await JudgesApi.ApplicationsAsync(organizer, competition.Id), a => Text(a, "status") == "Rejected" && Text(a, "email") is "");
    }

    [Fact]
    public async Task StartingTheEvaluationAtTheSameTimeLeavesTheJudgeInOrOut()
    {
        for (var i = 0; i < 5; i++)
        {
            using var organizer = OrganizerClient(factory);
            var competition = await PublishAsync(organizer);
            var person = Person.New();
            using var judge = ErasureApi.ClientFor(factory, person);
            await AcceptedJudgeAsync(organizer, judge, competition.Id, competition.Slug);

            var responses = await Task.WhenAll(
                PublishableCompetition.TransitionStateAsync(organizer, competition.Id, "InEvaluation"), EraseAsync(judge));
            using var started = responses[0];
            using var erased = responses[1];

            Assert.Equal(HttpStatusCode.OK, started.StatusCode);
            var judges = await JudgesApi.JudgesAsync(organizer, competition.Id);
            if (erased.StatusCode == HttpStatusCode.NoContent)
            {
                Assert.Empty(judges);
            }
            else
            {
                await AssertProblemAsync(erased, HttpStatusCode.Conflict, "erasure-blocked");
                Assert.Equal(person.Email, Text(Assert.Single(judges), "email"));
            }
        }
    }

    [Fact]
    public async Task AFormSentAtTheSameTimeIsErasedOrRefused()
    {
        for (var i = 0; i < 5; i++)
        {
            using var organizer = OrganizerClient(factory);
            var competition = await PublishAsync(organizer);
            var person = Person.New();
            using var client = ErasureApi.ClientFor(factory, person);
            var form = await FormBodyAsync(client, competition.Slug, [Beer(competition)]);

            var responses = await Task.WhenAll(
                PostAsync(client, competition.Slug, form), JudgesApi.ApplyAsync(client, competition.Slug), EraseAsync(client));
            using var sent = responses[0];
            using var applied = responses[1];
            using var erased = responses[2];

            Assert.Equal(HttpStatusCode.NoContent, erased.StatusCode);
            Assert.All([sent, applied], r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.Conflict }));
            Assert.All(await ParticipantsAsync(factory, competition.Id), p => Assert.Equal("Participante eliminado", p.Name));
            Assert.All(await JudgesApi.ApplicationsAsync(organizer, competition.Id), a => Assert.Equal("", Text(a, "email")));
            await using var db = TestDb.Connect(factory.ConnectionString);
            Assert.False(await db.Organization.BrewerProfiles.AnyAsync(p => p.KeycloakUserId == person.Sub, Token));
            Assert.False(await db.Organization.JudgeProfiles.AnyAsync(p => p.KeycloakUserId == person.Sub, Token));
        }
    }
}
