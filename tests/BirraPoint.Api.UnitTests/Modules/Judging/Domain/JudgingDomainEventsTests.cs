using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;

namespace BirraPoint.Api.UnitTests.Modules.Judging.Domain;

/// <summary>The aggregates raise the domain events their side effects hang on (FR-130, FR-131); what the handlers do with
/// them (pushes, integration events) is covered by the integration tests.</summary>
public sealed class JudgingDomainEventsTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);

    private static EvaluationScores Scores() => new(10, 2, 15, 4, 8);

    private static EvaluationComments Comments()
    {
        const string text = "This comment is long enough to satisfy the minimum length rule.";
        return new(text, text, text, text, text);
    }

    [Fact]
    public void AssigningJudgesRaisesTheChangeWithWhoWasAddedAndRemoved()
    {
        var competitionId = Guid.NewGuid();
        var table = new TastingTable(competitionId, "T1");
        var kept = Guid.NewGuid();
        var leaving = Guid.NewGuid();
        table.Assign([kept, leaving], []);
        table.ClearDomainEvents();
        var added = Guid.NewGuid();

        table.Assign([kept, added], []);

        var raised = Assert.IsType<TableJudgesChangedEvent>(Assert.Single(table.DomainEvents));
        Assert.Equal(competitionId, raised.CompetitionId);
        Assert.Equal(table.Id, raised.TableId);
        Assert.Equal([added], raised.AddedJudgeIds);
        Assert.Equal([leaving], raised.RemovedJudgeIds);
    }

    [Fact]
    public void AssigningTheSameJudgesRaisesNothing()
    {
        var judge = Guid.NewGuid();
        var table = new TastingTable(Guid.NewGuid(), "T1");
        table.Assign([judge], []);
        table.ClearDomainEvents();

        table.Assign([judge], []);

        Assert.Empty(table.DomainEvents);
    }

    [Fact]
    public void RemovingJudgesRaisesOneEventPerRemovedJudge()
    {
        var competitionId = Guid.NewGuid();
        var table = new TastingTable(competitionId, "T1");
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        table.Assign([a, b], []);
        table.ClearDomainEvents();

        table.RemoveJudges([a, b, Guid.NewGuid()], Now);

        Assert.Equal(
            new HashSet<JudgeRemoved> { new(competitionId, table.Id, a), new(competitionId, table.Id, b) },
            table.DomainEvents.Cast<JudgeRemoved>().ToHashSet());
    }

    [Fact]
    public void FixingTheOrderRaisesTheOrderedSamples()
    {
        var competitionId = Guid.NewGuid();
        var table = new TastingTable(competitionId, "T1");
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var judge = Guid.NewGuid();
        table.Assign([judge], [first, second]);
        table.ClearDomainEvents();

        table.FixOrder(judge, [second, first], CompetitionState.InEvaluation, null, Now);

        Assert.Equal([new TableOrderFixed(competitionId, table.Id, judge, [second, first])], table.DomainEvents, TableOrderFixedComparer.Instance);
    }

    [Fact]
    public void ClosingRaisesTheClosedEvent()
    {
        var competitionId = Guid.NewGuid();
        var table = new TastingTable(competitionId, "T1");
        table.ClearDomainEvents();

        table.Close(new TableCloseFacts([], [], [], [], new Dictionary<Guid, string>()), Now);

        var closed = Assert.IsType<TableClosed>(Assert.Single(table.DomainEvents));
        Assert.Equal(competitionId, closed.CompetitionId);
        Assert.Equal(table.Id, closed.TableId);
        Assert.Empty(closed.ConsolidatedScores);
    }

    [Fact]
    public void SubmittingRaisesTheCompletedEvent()
    {
        var table = Guid.NewGuid();
        var judge = Guid.NewGuid();
        var entry = Guid.NewGuid();
        var evaluation = new Evaluation(table, judge, entry);

        evaluation.Submit(Scores(), Comments(), null, null, [entry], [], Now);

        Assert.Equal([new EvaluationCompleted(table, evaluation.Id, entry, judge)], evaluation.DomainEvents);
    }

    [Fact]
    public void ARejectedSubmissionRaisesNothing()
    {
        var entry = Guid.NewGuid();
        var evaluation = new Evaluation(Guid.NewGuid(), Guid.NewGuid(), entry);

        Assert.ThrowsAny<Exception>(() => evaluation.Submit(Scores(), Comments(), null, null, [Guid.NewGuid(), entry], [], Now));

        Assert.Empty(evaluation.DomainEvents);
    }

    [Fact]
    public void ACorrectionRaisesTheCorrectedEvent()
    {
        var table = Guid.NewGuid();
        var entry = Guid.NewGuid();
        var evaluation = new Evaluation(table, Guid.NewGuid(), entry);
        evaluation.Submit(Scores(), Comments(), null, null, [entry], [], Now);
        evaluation.ClearDomainEvents();

        evaluation.Correct(new EvaluationScores(9, 2, 15, 4, 8), Comments(), null, null);

        Assert.Equal([new EvaluationCorrectedEvent(table, evaluation.Id, entry)], evaluation.DomainEvents);
    }

    [Fact]
    public void OpeningAnAlertRaisesTheInvolvedJudges()
    {
        var table = Guid.NewGuid();
        var entry = Guid.NewGuid();
        var judges = new[] { Guid.NewGuid(), Guid.NewGuid() };

        var alert = DiscrepancyAlert.Open(table, entry, judges);

        var raised = Assert.IsType<DiscrepancyRaised>(Assert.Single(alert.DomainEvents));
        Assert.Equal((alert.Id, table, entry), (raised.AlertId, raised.TableId, raised.BeerEntryId));
        Assert.Equal(judges.ToHashSet(), raised.InvolvedJudgeIds.ToHashSet());
    }

    [Fact]
    public void AnAlertThatStaysOpenRaisesTheEventAgain()
    {
        var alert = DiscrepancyAlert.Open(Guid.NewGuid(), Guid.NewGuid(), [Guid.NewGuid()]);
        alert.ClearDomainEvents();
        var involved = new[] { Guid.NewGuid(), Guid.NewGuid() };

        alert.Reassess(involved);

        var raised = Assert.IsType<DiscrepancyRaised>(Assert.Single(alert.DomainEvents));
        Assert.Equal(involved.ToHashSet(), raised.InvolvedJudgeIds.ToHashSet());
    }

    [Fact]
    public void ResolvingRaisesTheResolvedEvent()
    {
        var table = Guid.NewGuid();
        var entry = Guid.NewGuid();
        var alert = DiscrepancyAlert.Open(table, entry, []);
        alert.ClearDomainEvents();

        alert.Resolve(Now);

        Assert.Equal([new DiscrepancyResolved(alert.Id, table, entry)], alert.DomainEvents);
    }

    /// <summary>Records compare their list members by reference; the order of the ids is what matters here.</summary>
    private sealed class TableOrderFixedComparer : IEqualityComparer<BirraPoint.Common.Domain.IDomainEvent>
    {
        public static readonly TableOrderFixedComparer Instance = new();

        public bool Equals(BirraPoint.Common.Domain.IDomainEvent? x, BirraPoint.Common.Domain.IDomainEvent? y) =>
            x is TableOrderFixed a && y is TableOrderFixed b
            && (a.CompetitionId, a.TableId, a.FixedByJudgeId) == (b.CompetitionId, b.TableId, b.FixedByJudgeId)
            && a.OrderedBeerEntryIds.SequenceEqual(b.OrderedBeerEntryIds);

        public int GetHashCode(BirraPoint.Common.Domain.IDomainEvent obj) => obj.GetHashCode();
    }
}
