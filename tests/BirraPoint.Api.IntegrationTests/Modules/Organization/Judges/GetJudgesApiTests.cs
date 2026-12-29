using System.Net;
using BirraPoint.Api.IntegrationTests.TestHost;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications.JudgeApplicationsApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.Judges;

/// <summary>GET /competitions/{id}/judges: the accepted judges, for the owner only.</summary>
public sealed class GetJudgesApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task OnlyTheOwnerOfTheCompetitionReadsItsJudges()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        using var stranger = OrganizerClient(factory);
        using var judge = ClientFor(factory, NewAccount());
        var path = Urls.Rel($"/api/v1/competitions/{competition.Id}/judges");

        using var toStranger = await stranger.GetAsync(path, TestContext.Current.CancellationToken);
        using var toJudge = await judge.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, toStranger.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, toJudge.StatusCode);
    }

    [Fact]
    public async Task AnAcceptedJudgeIsListedWithTheDataOfTheirApplicationAndNothingAboutInvitations()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var account = NewAccount();
        using var judge = ClientFor(factory, account);
        var application = await ApplyOkAsync(
            judge, competition.Slug,
            new { bjcpRank = "Certificado", bjcpId = "E1234", preferredCategory = "IPA", preferences = "Mañanas" });
        await DecideOkAsync(organizer, competition.Id, application, "Accepted");

        var listed = Assert.Single(await JudgesAsync(organizer, competition.Id));

        Assert.Equal(
            ["allergies", "bjcpId", "bjcpRank", "displayName", "email", "id", "preferences", "preferredCategory"], Keys(listed));
        Assert.Equal(account.Email, Text(listed, "email"));
        Assert.Equal("Certificado", Text(listed, "bjcpRank"));
        Assert.Equal("Mañanas", Text(listed, "preferences"));
    }
}
