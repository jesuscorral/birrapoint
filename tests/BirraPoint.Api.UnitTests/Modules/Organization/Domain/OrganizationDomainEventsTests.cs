using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;

namespace BirraPoint.Api.UnitTests.Modules.Organization.Domain;

/// <summary>The aggregates raise the domain events their side effects hang on (FR-130, FR-131); what the handlers do with
/// them is covered by the integration tests.</summary>
public sealed class OrganizationDomainEventsTests
{
    private static Competition NewCompetition() => new(
        new CompetitionDetails("Spring Open", "Town hall", new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 2), null, null, 50, new DateOnly(2026, 3, 1), new DateOnly(2026, 4, 1)),
        "organizer-sub", Guid.NewGuid());

    [Fact]
    public void AStateChangeRaisesTheNewStateAsAnEvent()
    {
        var competition = NewCompetition();

        competition.Publish(hasCategoryWithStyles: true, "spring-open");

        Assert.Equal([new CompetitionStateChanged(competition.Id, CompetitionState.Active)], competition.DomainEvents);
    }

    [Fact]
    public void FinalizingAlsoRaisesTheFinalizedEventAfterTheStateChange()
    {
        var competition = NewCompetition();
        competition.Publish(hasCategoryWithStyles: true, "spring-open");
        competition.ChangeState(CompetitionState.InEvaluation, []);
        competition.ClearDomainEvents();

        competition.ChangeState(CompetitionState.Finalized, []);

        Assert.Equal(
            [new CompetitionStateChanged(competition.Id, CompetitionState.Finalized), new CompetitionFinalizedEvent(competition.Id)],
            competition.DomainEvents);
    }

    [Fact]
    public void ARejectedTransitionRaisesNothing()
    {
        var competition = NewCompetition();

        Assert.ThrowsAny<Exception>(() => competition.ChangeState(CompetitionState.Finalized, []));

        Assert.Empty(competition.DomainEvents);
    }

    [Fact]
    public void ChangingTheEmailRaisesTheEventAndKeepsTheNewAddress()
    {
        var competitionId = Guid.NewGuid();
        var judge = new Judge { CompetitionId = competitionId, Email = "old@brew.example", DisplayName = "old" };

        judge.ChangeEmail("new@brew.example");

        Assert.Equal("new@brew.example", judge.Email);
        Assert.Equal([new JudgeEmailChangedEvent(competitionId, judge.Id)], judge.DomainEvents);
    }
}
