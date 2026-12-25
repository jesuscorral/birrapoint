using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.JudgeApplications.Shared;

internal static class RegistrationStateReader
{
    /// <summary>The registration state of the competition today (FR-189).</summary>
    public static async Task<RegistrationState> RegistrationStateAsync(
        this OrganizationDbContext dbContext, Competition competition, TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var entryCount = await dbContext.BeerEntries.CountAsync(e => e.CompetitionId == competition.Id, cancellationToken);
        return RegistrationWindow.StateOn(
            RegistrationWindow.Today(timeProvider), competition.State, competition.StartRegistration,
            competition.EndRegistration, competition.EntryLimit, entryCount);
    }

    /// <summary>Judges apply while registration is open or full: the entry limit is about beers (FR-215).</summary>
    public static bool TakesJudges(this RegistrationState state) => state is RegistrationState.Open or RegistrationState.Full;
}
