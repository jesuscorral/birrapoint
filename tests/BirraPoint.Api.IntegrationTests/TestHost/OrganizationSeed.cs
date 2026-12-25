using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;

namespace BirraPoint.Api.IntegrationTests.TestHost;

/// <summary>
/// Builds Organization aggregates for test seeding through their own constructor and methods: a competition in a later state
/// was published and then moved one step at a time (FR-006), exactly as the lifecycle endpoint moves it.
/// </summary>
internal static class OrganizationSeed
{
    public static Competition Competition(
        string name, string venue, DateOnly startDate, DateOnly endDate, string createdByUserId,
        CompetitionState state = CompetitionState.Draft)
    {
        var competition = new Competition(
            new CompetitionDetails(name, venue, startDate, endDate, null, null, null, startDate.AddMonths(-2), startDate.AddMonths(-1)),
            createdByUserId, null);

        foreach (var step in new[] { CompetitionState.Active, CompetitionState.InEvaluation, CompetitionState.Finalized })
        {
            if (competition.State == state)
            {
                break;
            }

            if (step == CompetitionState.Active)
            {
                competition.Publish(hasCategoryWithStyles: true, $"seed-{competition.Id:N}");
            }
            else
            {
                competition.ChangeState(step, []);
            }
        }

        // Seeds stand for data that already exists, not for actions: the events the methods raised must not run their side effects.
        competition.ClearDomainEvents();
        return competition;
    }
}
