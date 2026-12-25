using System.Net;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Organization.Domain;
using Microsoft.Extensions.DependencyInjection;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.Entries.EntriesApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Entries;

/// <summary>The brewer's details kept on the account and copied to each competition (US58, FR-246, FR-247).</summary>
public sealed class BrewerDetailsApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task ASecondFormIsFilledInAndChangingItLeavesTheEarlierCompetition()
    {
        using var organizer = OrganizerClient(factory);
        var first = await PublishAsync(organizer);
        var second = await PublishAsync(organizer);
        var account = NewAccount();
        using var brewer = ClientFor(factory, account);
        await RegisterOkAsync(brewer, first.Slug, [Beer(first)]);

        var form = await FormAsync(brewer, second.Slug);
        var details = form.GetProperty("brewer");
        Assert.Equal("Ana Gomez", Text(details, "fullName"));
        Assert.Equal("1423", Text(details, "acceMemberNumber"));
        Assert.Equal("1988-03-09", Text(details, "dateOfBirth"));
        Assert.Equal("600111222", Text(details, "phone"));
        Assert.Equal(10, form.GetProperty("beersLeft").GetInt32());

        await RegisterOkAsync(brewer, second.Slug, [Beer(second)], Brewer("Ana Gomez Ruiz"));

        Assert.Equal("Ana Gomez", Assert.Single(await ParticipantsAsync(factory, first.Id)).Name);
        Assert.Equal("Ana Gomez Ruiz", Assert.Single(await ParticipantsAsync(factory, second.Id)).Name);
    }

    [Fact]
    public async Task AnAccountIsOneParticipantWhateverItsEmailBecomes()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        using var brewer = ClientFor(factory, account);
        using var renamed = ClientFor(factory, account with { Email = $"new-{account.Email}" });

        await RegisterOkAsync(brewer, competition.Slug, [Beer(competition)]);
        await RegisterOkAsync(renamed, competition.Slug, [Beer(competition, "Segunda")]);

        Assert.Single(await ParticipantsAsync(factory, competition.Id));
        Assert.Equal(8, (await FormAsync(renamed, competition.Slug)).GetProperty("beersLeft").GetInt32());
    }

    [Fact]
    public async Task AnImportedParticipantIsLinkedByAVerifiedEmail()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        await ImportAsync(competition.Id, account.Email);
        using var brewer = ClientFor(factory, account);

        await RegisterOkAsync(brewer, competition.Slug, [Beer(competition)]);

        var participant = Assert.Single(await ParticipantsAsync(factory, competition.Id));
        Assert.Equal("Ana Gomez", participant.Name);
        Assert.Equal(9, (await FormAsync(brewer, competition.Slug)).GetProperty("beersLeft").GetInt32());
    }

    [Fact]
    public async Task AnUnverifiedEmailCannotTakeOverAnImportedParticipant()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount() with { EmailVerified = false };
        await ImportAsync(competition.Id, account.Email);
        using var brewer = ClientFor(factory, account);

        var form = await FormAsync(brewer, competition.Slug);
        using var response = await RegisterAsync(brewer, competition.Slug, [Beer(competition)]);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "email-not-verified");
        Assert.DoesNotContain("Imported Name", form.GetRawText(), StringComparison.Ordinal);
        Assert.Equal("Imported Name", Assert.Single(await ParticipantsAsync(factory, competition.Id)).Name);
        Assert.Empty(await EntriesAsync(factory, competition.Id));
    }

    [Fact]
    public async Task AParticipantAlreadyLinkedToAnotherAccountIsNotTakenOver()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        using var first = ClientFor(factory, account);
        using var second = ClientFor(factory, account with { Sub = NewAccount().Sub });
        await RegisterOkAsync(first, competition.Slug, [Beer(competition)]);

        using var response = await RegisterAsync(second, competition.Slug, [Beer(competition)]);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "email-not-verified");
        Assert.Equal(account.Sub, Assert.Single(await ParticipantsAsync(factory, competition.Id)).KeycloakUserId);
    }

    // The profile is one row per account, and the competition lock does not order two competitions.
    [Fact]
    public async Task TheFirstFormsOfAnAccountToSeveralCompetitionsAtOnceAreAllAccepted()
    {
        using var organizer = OrganizerClient(factory);
        var competitions = new List<EntriesApi.Competition>();
        for (var i = 0; i < 6; i++)
        {
            competitions.Add(await PublishAsync(organizer));
        }

        for (var round = 0; round < 3; round++)
        {
            using var brewer = ClientFor(factory, NewAccount());
            var bodies = new List<object>();
            foreach (var competition in competitions)
            {
                bodies.Add(await FormBodyAsync(brewer, competition.Slug, [Beer(competition)]));
            }

            var responses = await Task.WhenAll(competitions.Zip(bodies, (c, body) => PostAsync(brewer, c.Slug, body)));

            Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        }
    }

    private async Task ImportAsync(Guid competitionId, string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        db.Participants.Add(new Participant { CompetitionId = competitionId, Name = "Imported Name", Email = email });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
}
