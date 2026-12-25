using System.Net;
using BirraPoint.Api.IntegrationTests.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications.JudgeApplicationsApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications;

/// <summary>An address an accepted judge applied with, later used by another account: the judge stays theirs (FR-224,
/// FR-225).</summary>
public sealed class DecideSharedAddressApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task AnotherAccountWithAnAcceptedJudgesAddressNeitherTakesNorRemovesThatJudge()
    {
        using var organizer = OrganizerClient(factory);
        var competition = await PublishAsync(organizer);
        var first = NewAccount();
        var second = NewAccount() with { Email = first.Email };
        using var firstJudge = ClientFor(factory, first);
        using var secondJudge = ClientFor(factory, second);
        var firstId = await ApplyOkAsync(firstJudge, competition.Slug);
        await DecideOkAsync(organizer, competition.Id, firstId, "Accepted");
        await AssertEmailCountAsync(factory, first.Email, 1);
        var judgeId = await JudgeIdAsync(organizer, competition.Id, first.Email);
        var secondId = await ApplyOkAsync(secondJudge, competition.Slug);

        using (var refused = await DecideAsync(organizer, competition.Id, secondId, "Accepted"))
        {
            var problem = await AssertProblemAsync(refused, HttpStatusCode.Conflict, "invalid-state-transition");
            Assert.Contains("already uses", Text(problem, "detail"), StringComparison.Ordinal);
        }

        Assert.Equal("Pending", Assert.Single(await MineAsync(secondJudge)).GetProperty("status").GetString());
        await AssertEmailCountAsync(factory, first.Email, 1);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetTestDb();
            var entityId = secondId.ToString();
            Assert.False(await db.AuditLogs.AnyAsync(a => a.EntityId == entityId, TestContext.Current.CancellationToken));
            Assert.Equal(
                first.Sub,
                await db.Judges.AsNoTracking().Where(j => j.Id == judgeId).Select(j => j.KeycloakUserId)
                    .SingleAsync(TestContext.Current.CancellationToken));
        }

        await DecideOkAsync(organizer, competition.Id, secondId, "Rejected");
        Assert.Equal(judgeId, await JudgeIdAsync(organizer, competition.Id, first.Email));
    }
}
