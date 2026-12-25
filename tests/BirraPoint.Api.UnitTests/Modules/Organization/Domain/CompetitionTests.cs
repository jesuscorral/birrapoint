using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Errors;

namespace BirraPoint.Api.UnitTests.Modules.Organization.Domain;

/// <summary>
/// The competition aggregate owns the state machine (FR-006: forward-only, skip-free, organizer-only), the capability
/// gate on finalizing (every tasting table closed) and the setup-edit gates of the wizard (data-model.md §Competition
/// state gates: edits are rejected once the competition is InEvaluation). The row lock around a transition, the audit
/// record, the integration event and the ownership filter need Postgres and are covered by the integration tests.
/// </summary>
public sealed class CompetitionTests
{
    private static CompetitionDetails Details(string name = "Spring Open") => new(
        name, "Town hall", new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 2), "Description", "https://example.test/logo.png", 50,
        new DateOnly(2026, 3, 1), new DateOnly(2026, 4, 1));

    private static Competition InState(CompetitionState state)
    {
        var competition = new Competition(Details(), "organizer-sub", Guid.NewGuid());
        Guid[] none = [];

        foreach (var step in new[] { CompetitionState.Active, CompetitionState.InEvaluation, CompetitionState.Finalized })
        {
            if (competition.State == state)
            {
                break;
            }

            if (step == CompetitionState.Active)
            {
                competition.Publish(hasCategoryWithStyles: true, "spring-open");
            }
            else
            {
                competition.ChangeState(step, none);
            }
        }

        Assert.Equal(state, competition.State);
        return competition;
    }

    // ---- Construction ---------------------------------------------------------------------------------

    [Fact]
    public void ANewCompetitionIsADraftOwnedByItsCreator()
    {
        var organizerId = Guid.NewGuid();

        var competition = new Competition(Details(), "organizer-sub", organizerId);

        Assert.Equal(CompetitionState.Draft, competition.State);
        Assert.Equal("organizer-sub", competition.CreatedByUserId);
        Assert.Equal(organizerId, competition.OrganizerId);
        Assert.Equal("Spring Open", competition.Name);
        Assert.Equal("Town hall", competition.Venue);
        Assert.Equal(new DateOnly(2026, 5, 1), competition.StartDate);
        Assert.Equal(new DateOnly(2026, 5, 2), competition.EndDate);
        Assert.Equal(50, competition.EntryLimit);
        Assert.Equal(new DateOnly(2026, 3, 1), competition.StartRegistration);
        Assert.Equal(new DateOnly(2026, 4, 1), competition.EndRegistration);
    }

    // ---- ChangeState (FR-006) -------------------------------------------------------------------------

    [Theory]
    [InlineData(CompetitionState.Active, CompetitionState.InEvaluation)]
    public void ChangeStateAllowsTheNextStateForward(CompetitionState from, CompetitionState to)
    {
        var competition = InState(from);

        competition.ChangeState(to, []);

        Assert.Equal(to, competition.State);
    }

    [Theory]
    [InlineData(CompetitionState.Draft, CompetitionState.Active)] // only Publish leaves Draft (FR-183)
    [InlineData(CompetitionState.Draft, CompetitionState.InEvaluation)]
    [InlineData(CompetitionState.Draft, CompetitionState.Finalized)]
    [InlineData(CompetitionState.Active, CompetitionState.Finalized)]
    [InlineData(CompetitionState.Active, CompetitionState.Draft)]
    [InlineData(CompetitionState.InEvaluation, CompetitionState.Draft)]
    [InlineData(CompetitionState.InEvaluation, CompetitionState.Active)]
    [InlineData(CompetitionState.Finalized, CompetitionState.Active)]
    [InlineData(CompetitionState.Draft, CompetitionState.Draft)]
    [InlineData(CompetitionState.Finalized, CompetitionState.Finalized)]
    public void ChangeStateRejectsSkippedReverseAndSameStateTransitions(CompetitionState from, CompetitionState to)
    {
        var competition = InState(from);

        var exception = Assert.Throws<OrganizationException>(() => competition.ChangeState(to, []));

        Assert.Equal(OrganizationError.InvalidStateTransition, exception.ErrorType);
        Assert.Equal($"Cannot transition from {from} to {to}.", exception.Message);
        Assert.Equal(from, competition.State);
    }

    [Fact]
    public void ChangeStateToFinalizedRequiresEveryTableClosed()
    {
        var competition = InState(CompetitionState.InEvaluation);
        var openTable = Guid.NewGuid();
        var otherOpenTable = Guid.NewGuid();

        var exception = Assert.Throws<OrganizationException>(() => competition.ChangeState(CompetitionState.Finalized, [openTable, otherOpenTable]));

        Assert.Equal(OrganizationError.TablesStillOpen, exception.ErrorType);
        Assert.Equal("Competition has tasting tables that are not closed.", exception.Message);
        Assert.Equal([openTable, otherOpenTable], Assert.IsAssignableFrom<IEnumerable<Guid>>(exception.Extensions["openTableIds"]));
        Assert.Equal(CompetitionState.InEvaluation, competition.State);
    }

    [Fact]
    public void ChangeStateToFinalizedSucceedsWhenNoTableIsOpen()
    {
        var competition = InState(CompetitionState.InEvaluation);

        competition.ChangeState(CompetitionState.Finalized, []);

        Assert.Equal(CompetitionState.Finalized, competition.State);
    }

    [Fact]
    public void AnInvalidTransitionIsReportedBeforeOpenTables()
    {
        var competition = InState(CompetitionState.Draft);

        var exception = Assert.Throws<OrganizationException>(() => competition.ChangeState(CompetitionState.Finalized, [Guid.NewGuid()]));

        Assert.Equal(OrganizationError.InvalidStateTransition, exception.ErrorType);
        Assert.Empty(exception.Extensions);
    }

    [Fact]
    public void OpenTablesDoNotBlockTransitionsThatAreNotFinalizing()
    {
        var competition = InState(CompetitionState.Active);

        competition.ChangeState(CompetitionState.InEvaluation, [Guid.NewGuid()]);

        Assert.Equal(CompetitionState.InEvaluation, competition.State);
    }

    // ---- Publish (FR-183, FR-184) ---------------------------------------------------------------------

    [Fact]
    public void PublishActivatesADraftAndGivesItsSlug()
    {
        var competition = InState(CompetitionState.Draft);

        competition.Publish(hasCategoryWithStyles: true, "spring-open");

        Assert.Equal(CompetitionState.Active, competition.State);
        Assert.Equal("spring-open", competition.Slug);
    }

    [Fact]
    public void PublishListsEveryMissingItemAndChangesNothing()
    {
        var competition = new Competition(
            Details() with { StartRegistration = null, EndRegistration = null }, "organizer-sub", null);

        var exception = Assert.Throws<OrganizationException>(() => competition.Publish(hasCategoryWithStyles: false, "spring-open"));

        Assert.Equal(OrganizationError.PublicationIncomplete, exception.ErrorType);
        Assert.Equal(
            ["registrationStart", "registrationEnd", "categories"],
            Assert.IsAssignableFrom<IEnumerable<string>>(exception.Extensions["missing"]));
        Assert.Equal(CompetitionState.Draft, competition.State);
        Assert.Null(competition.Slug);
        Assert.Empty(competition.DomainEvents);
    }

    [Theory]
    [InlineData(CompetitionState.Active)]
    [InlineData(CompetitionState.InEvaluation)]
    [InlineData(CompetitionState.Finalized)]
    public void PublishIsRejectedOnceTheCompetitionLeftDraft(CompetitionState state)
    {
        var competition = InState(state);

        var exception = Assert.Throws<OrganizationException>(() => competition.Publish(hasCategoryWithStyles: true, "other"));

        Assert.Equal(OrganizationError.InvalidStateTransition, exception.ErrorType);
        Assert.Equal("spring-open", competition.Slug);
    }

    [Fact]
    public void APublishedCompetitionCannotLoseARegistrationDate()
    {
        var competition = InState(CompetitionState.Active);

        var exception = Assert.Throws<OrganizationException>(
            () => competition.Update(Details("Renamed") with { EndRegistration = null }));

        Assert.Equal(OrganizationError.PublicationIncomplete, exception.ErrorType);
        Assert.Equal(["registrationEnd"], Assert.IsAssignableFrom<IEnumerable<string>>(exception.Extensions["missing"]));
        Assert.Equal("Spring Open", competition.Name);
        Assert.Equal(new DateOnly(2026, 4, 1), competition.EndRegistration);
    }

    // ---- Update (wizard edit gate) --------------------------------------------------------------------

    [Theory]
    [InlineData(CompetitionState.Draft)]
    [InlineData(CompetitionState.Active)]
    public void UpdateReplacesTheDetailsWhileSetupIsStillEditable(CompetitionState state)
    {
        var competition = InState(state);
        var window = state == CompetitionState.Draft ? ((DateOnly?)null, (DateOnly?)null) : (new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 2));
        var changed = new CompetitionDetails(
            "Autumn Open", "Fairground", new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 3), null, null, null, window.Item1, window.Item2);

        competition.Update(changed);

        Assert.Equal("Autumn Open", competition.Name);
        Assert.Equal("Fairground", competition.Venue);
        Assert.Equal(new DateOnly(2026, 10, 1), competition.StartDate);
        Assert.Equal(new DateOnly(2026, 10, 3), competition.EndDate);
        Assert.Null(competition.Description);
        Assert.Null(competition.LogoUrl);
        Assert.Null(competition.EntryLimit);
        Assert.Equal(window.Item1, competition.StartRegistration);
        Assert.Equal(window.Item2, competition.EndRegistration);
        Assert.Equal(state, competition.State);
        Assert.Equal("organizer-sub", competition.CreatedByUserId);
    }

    [Theory]
    [InlineData(CompetitionState.InEvaluation)]
    [InlineData(CompetitionState.Finalized)]
    public void UpdateIsRejectedOnceTheCompetitionIsInEvaluation(CompetitionState state)
    {
        var competition = InState(state);

        var exception = Assert.Throws<OrganizationException>(() => competition.Update(Details("Renamed")));

        Assert.Equal(OrganizationError.InvalidStateTransition, exception.ErrorType);
        Assert.Equal($"Competition cannot be edited while in state {state}.", exception.Message);
        Assert.Equal("Spring Open", competition.Name);
    }

    // ---- SetCategories (wizard edit gate) -------------------------------------------------------------

    [Theory]
    [InlineData(CompetitionState.Draft)]
    [InlineData(CompetitionState.Active)]
    public void SetCategoriesBuildsTheCategoriesWhileSetupIsStillEditable(CompetitionState state)
    {
        var competition = InState(state);

        var categories = competition.SetCategories(
        [
            new CategoryDraft("Lagers", 0, ["1A", "1B"]),
            new CategoryDraft("Ales", 1, ["10A"]),
        ]);

        Assert.Equal(["Lagers", "Ales"], categories.Select(c => c.Name));
        Assert.Equal([0, 1], categories.Select(c => c.DisplayOrder));
        Assert.All(categories, c => Assert.Equal(competition.Id, c.CompetitionId));
        Assert.Equal(["1A", "1B"], categories[0].Styles.Select(s => s.StyleCode));
        Assert.Equal(["10A"], categories[1].Styles.Select(s => s.StyleCode));
        Assert.All(categories, c => Assert.All(c.Styles, s =>
        {
            Assert.Equal(c.Id, s.CompetitionCategoryId);
            Assert.Equal(competition.Id, s.CompetitionId);
        }));
    }

    [Fact]
    public void SetCategoriesWithNoCategoriesBuildsNone()
    {
        var competition = InState(CompetitionState.Draft);

        Assert.Empty(competition.SetCategories([]));
    }

    [Theory]
    [InlineData(CompetitionState.InEvaluation)]
    [InlineData(CompetitionState.Finalized)]
    public void SetCategoriesIsRejectedOnceTheCompetitionIsInEvaluation(CompetitionState state)
    {
        var competition = InState(state);

        var exception = Assert.Throws<OrganizationException>(() => competition.SetCategories([new CategoryDraft("Lagers", 0, ["1A"])]));

        Assert.Equal(OrganizationError.InvalidStateTransition, exception.ErrorType);
        Assert.Equal($"Categories cannot be edited while the competition is in state {state}.", exception.Message);
    }
}
