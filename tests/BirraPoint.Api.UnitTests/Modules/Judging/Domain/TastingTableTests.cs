using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Errors;

namespace BirraPoint.Api.UnitTests.Modules.Judging.Domain;

/// <summary>
/// The tasting-table aggregate owns the assignment diff (FR-017, FR-039), the fixed tasting order (FR-020, US6-4), the
/// gates for accepting evaluations (FR-022) and the close preconditions (FR-032, FR-033). The conflict-of-interest check,
/// the BOS flags and the row locks around these calls need Postgres and are covered by the integration tests.
/// </summary>
public sealed class TastingTableTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);

    private static TastingTable NewTable(IReadOnlyCollection<Guid>? judges = null, IReadOnlyCollection<Guid>? entries = null)
    {
        var table = new TastingTable(Guid.NewGuid(), "Table 1");
        table.Assign(judges ?? [], entries ?? []);
        return table;
    }

    private static TableCloseFacts Facts(
        IReadOnlyCollection<Guid> activeJudges,
        IReadOnlyCollection<Guid> samples,
        IReadOnlyCollection<(Guid JudgeId, Guid BeerEntryId)> submitted,
        IReadOnlyDictionary<Guid, string> blindCodes,
        IReadOnlyCollection<Guid>? openDiscrepancies = null) =>
        new(activeJudges, samples, submitted, openDiscrepancies ?? [], blindCodes);

    private static TableCloseFacts EmptyFacts() => Facts([], [], [], new Dictionary<Guid, string>());

    // ---- Assign / Rename (FR-017, FR-039) -------------------------------------------------------------

    [Fact]
    public void AssignAddsTheJudgesAndSamplesOfAFreshTable()
    {
        var judgeA = Guid.NewGuid();
        var judgeB = Guid.NewGuid();
        var entry = Guid.NewGuid();
        var table = new TastingTable(Guid.NewGuid(), "T1");

        var change = table.Assign([judgeA, judgeB], [entry]);

        Assert.Equal(new HashSet<Guid> { judgeA, judgeB }, table.Judges.Select(j => j.JudgeId).ToHashSet());
        Assert.Equal([entry], table.Samples.Select(s => s.BeerEntryId));
        Assert.All(table.Judges, j => Assert.Equal(table.Id, j.TastingTableId));
        Assert.All(table.Samples, s => Assert.Equal(table.Id, s.TastingTableId));
        Assert.Equal(new HashSet<Guid> { judgeA, judgeB }, change.AddedJudgeIds.ToHashSet());
        Assert.Empty(change.RemovedJudgeIds);
    }

    [Fact]
    public void AssignWithTheSameMembersChangesNothing()
    {
        var judge = Guid.NewGuid();
        var entry = Guid.NewGuid();
        var table = NewTable([judge], [entry]);

        var change = table.Assign([judge], [entry]);

        Assert.Empty(change.AddedJudgeIds);
        Assert.Empty(change.RemovedJudgeIds);
        Assert.Empty(change.RemovedJudges);
        Assert.Empty(change.RemovedSamples);
        Assert.Single(table.Judges);
        Assert.Single(table.Samples);
    }

    [Fact]
    public void AssignReportsTheJudgesAddedAndRemovedAndTheRowsToDelete()
    {
        var kept = Guid.NewGuid();
        var dropped = Guid.NewGuid();
        var added = Guid.NewGuid();
        var table = NewTable([kept, dropped], []);

        var change = table.Assign([kept, added], []);

        Assert.Equal([added], change.AddedJudgeIds);
        Assert.Equal([dropped], change.RemovedJudgeIds);
        Assert.Equal([dropped], change.RemovedJudges.Select(j => j.JudgeId));
        Assert.Equal(new HashSet<Guid> { kept, added }, table.Judges.Select(j => j.JudgeId).ToHashSet());
    }

    [Fact]
    public void AssignAddsAndRemovesSamples()
    {
        var kept = Guid.NewGuid();
        var dropped = Guid.NewGuid();
        var added = Guid.NewGuid();
        var table = NewTable([], [kept, dropped]);

        var change = table.Assign([], [kept, added]);

        Assert.Equal([dropped], change.RemovedSamples.Select(s => s.BeerEntryId));
        Assert.Equal(new HashSet<Guid> { kept, added }, table.Samples.Select(s => s.BeerEntryId).ToHashSet());
    }

    [Fact]
    public void AssignIgnoresJudgesAlreadyRemovedFromTheTable()
    {
        var judge = Guid.NewGuid();
        var table = NewTable([judge], []);
        table.RemoveJudges([judge], Now);

        var change = table.Assign([], []);

        Assert.Empty(change.RemovedJudgeIds);
        Assert.Empty(change.RemovedJudges);
    }

    [Fact]
    public void RemoveJudgesMarksOnlyTheActiveRowsOfThoseJudges()
    {
        var leaving = Guid.NewGuid();
        var staying = Guid.NewGuid();
        var table = NewTable([leaving, staying]);

        var removed = table.RemoveJudges([leaving], Now);

        Assert.Equal([leaving], removed);
        Assert.Equal(Now, table.Judges.Single(j => j.JudgeId == leaving).RemovedAt);
        Assert.Null(table.Judges.Single(j => j.JudgeId == staying).RemovedAt);
    }

    [Fact]
    public void RemoveJudgesIgnoresAlreadyRemovedAndUnknownJudges()
    {
        var judge = Guid.NewGuid();
        var table = NewTable([judge]);
        table.RemoveJudges([judge], Now);

        var removed = table.RemoveJudges([judge, Guid.NewGuid()], Now.AddHours(1));

        Assert.Empty(removed);
        Assert.Equal(Now, table.Judges.Single().RemovedAt);
    }

    [Fact]
    public void EnsureNotClosedAcceptsAnOpenTable() =>
        Assert.Null(Record.Exception(NewTable().EnsureNotClosed));

    [Fact]
    public void EnsureNotClosedRejectsAClosedTable()
    {
        var table = NewTable();
        table.Close(EmptyFacts(), Now);

        var ex = Assert.Throws<JudgingException>(table.EnsureNotClosed);

        Assert.Equal(JudgingError.TableClosed, ex.ErrorType);
    }

    [Fact]
    public void RenameChangesTheTableName()
    {
        var table = NewTable();

        table.Rename("Stouts");

        Assert.Equal("Stouts", table.Name);
    }

    [Fact]
    public void ANewTableIsOpenWithNoOrderFixed()
    {
        var table = NewTable();

        Assert.Equal(TableState.Open, table.State);
        Assert.Null(table.OrderFixedByJudgeId);
        Assert.Null(table.OrderFixedAt);
        Assert.Null(table.ClosedAt);
    }

    // ---- FixOrder: permutation (US6-4) --------------------------------------------------------------------

    [Fact]
    public void FixOrderAcceptsAReorderingOfTheSameIdsAndNumbersTheSamples()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var judge = Guid.NewGuid();
        var table = NewTable([], [a, b, c]);

        table.FixOrder(judge, [c, a, b], CompetitionState.Active, null, Now);

        Assert.Equal(1, table.Samples.Single(s => s.BeerEntryId == c).SequenceOrder);
        Assert.Equal(2, table.Samples.Single(s => s.BeerEntryId == a).SequenceOrder);
        Assert.Equal(3, table.Samples.Single(s => s.BeerEntryId == b).SequenceOrder);
        Assert.Equal(judge, table.OrderFixedByJudgeId);
        Assert.Equal(Now, table.OrderFixedAt);
    }

    [Fact]
    public void FixOrderRejectsAListMissingAnId()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var table = NewTable([], [a, b]);

        var exception = Assert.Throws<JudgingException>(() => table.FixOrder(Guid.NewGuid(), [a], CompetitionState.Active, null, Now));

        Assert.Equal(JudgingError.InvalidStateTransition, exception.ErrorType);
        Assert.Null(table.OrderFixedByJudgeId);
    }

    [Fact]
    public void FixOrderRejectsAListWithAnExtraId()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var table = NewTable([], [a, b]);

        var exception = Assert.Throws<JudgingException>(() =>
            table.FixOrder(Guid.NewGuid(), [a, b, Guid.NewGuid()], CompetitionState.Active, null, Now));

        Assert.Equal(JudgingError.InvalidStateTransition, exception.ErrorType);
    }

    [Fact]
    public void FixOrderRejectsAListWithADuplicate()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var table = NewTable([], [a, b]);

        var exception = Assert.Throws<JudgingException>(() => table.FixOrder(Guid.NewGuid(), [a, a], CompetitionState.Active, null, Now));

        Assert.Equal(JudgingError.InvalidStateTransition, exception.ErrorType);
    }

    [Fact]
    public void FixOrderAcceptsAnEmptyTable()
    {
        var judge = Guid.NewGuid();
        var table = NewTable();

        table.FixOrder(judge, [], CompetitionState.Active, null, Now);

        Assert.Equal(judge, table.OrderFixedByJudgeId);
    }

    // ---- FixOrder: one-shot and state gating --------------------------------------------------------------

    [Fact]
    public void FixOrderThrowsOrderAlreadyFixedWithTheFixerNameWhenAlreadySet()
    {
        var a = Guid.NewGuid();
        var table = NewTable([], [a]);
        table.FixOrder(Guid.NewGuid(), [a], CompetitionState.Active, null, Now);

        var exception = Assert.Throws<JudgingException>(() =>
            table.FixOrder(Guid.NewGuid(), [a], CompetitionState.Active, "Ana Gomez", Now));

        Assert.Equal(JudgingError.OrderAlreadyFixed, exception.ErrorType);
        Assert.Equal("Ana Gomez", exception.Extensions["fixedBy"]);
    }

    [Fact]
    public void FixOrderReportsAnAlreadyFixedOrderBeforeTheCompetitionState()
    {
        var table = NewTable();
        table.FixOrder(Guid.NewGuid(), [], CompetitionState.Active, null, Now);

        var exception = Assert.Throws<JudgingException>(() =>
            table.FixOrder(Guid.NewGuid(), [], CompetitionState.Draft, "Ana Gomez", Now));

        Assert.Equal(JudgingError.OrderAlreadyFixed, exception.ErrorType);
    }

    [Theory]
    [InlineData(CompetitionState.Draft)]
    [InlineData(CompetitionState.Finalized)]
    public void FixOrderThrowsInvalidStateTransitionOutsideActiveOrInEvaluation(CompetitionState state)
    {
        var table = NewTable();

        var exception = Assert.Throws<JudgingException>(() => table.FixOrder(Guid.NewGuid(), [], state, null, Now));

        Assert.Equal(JudgingError.InvalidStateTransition, exception.ErrorType);
        Assert.Null(table.OrderFixedByJudgeId);
    }

    [Theory]
    [InlineData(CompetitionState.Active)]
    [InlineData(CompetitionState.InEvaluation)]
    public void FixOrderSucceedsWhileActiveOrInEvaluation(CompetitionState state)
    {
        var table = NewTable();

        var exception = Record.Exception(() => table.FixOrder(Guid.NewGuid(), [], state, null, Now));

        Assert.Null(exception);
    }

    // ---- EnsureAcceptsEvaluations (FR-022) -------------------------------------------------------------------

    private static TastingTable TableWithFixedOrder()
    {
        var entry = Guid.NewGuid();
        var table = NewTable([], [entry]);
        table.FixOrder(Guid.NewGuid(), [entry], CompetitionState.Active, null, Now);
        return table;
    }

    [Fact]
    public void AnOpenTableWithAFixedOrderAcceptsEvaluationsOnlyInEvaluation()
    {
        var table = TableWithFixedOrder();

        var exception = Record.Exception(() => table.EnsureAcceptsEvaluations(CompetitionState.InEvaluation));

        Assert.Null(exception);
    }

    [Theory]
    [InlineData(CompetitionState.Draft)]
    [InlineData(CompetitionState.Active)]
    [InlineData(CompetitionState.Finalized)]
    public void EvaluationsAreRejectedOutsideInEvaluation(CompetitionState state)
    {
        var table = TableWithFixedOrder();

        var exception = Assert.Throws<JudgingException>(() => table.EnsureAcceptsEvaluations(state));

        Assert.Equal(JudgingError.InvalidStateTransition, exception.ErrorType);
    }

    [Fact]
    public void EvaluationsAreRejectedBeforeTheOrderIsFixed()
    {
        var table = NewTable();

        var exception = Assert.Throws<JudgingException>(() => table.EnsureAcceptsEvaluations(CompetitionState.InEvaluation));

        Assert.Equal(JudgingError.OrderNotFixed, exception.ErrorType);
    }

    [Fact]
    public void EvaluationsAreRejectedOnAClosedTable()
    {
        var table = TableWithFixedOrder();
        table.Close(Facts([], [], [], new Dictionary<Guid, string>()), Now);

        var exception = Assert.Throws<JudgingException>(() => table.EnsureAcceptsEvaluations(CompetitionState.InEvaluation));

        Assert.Equal(JudgingError.TableClosed, exception.ErrorType);
    }

    [Fact]
    public void TheCompetitionStateGateComesBeforeTheOrderGate()
    {
        var table = NewTable();

        var exception = Assert.Throws<JudgingException>(() => table.EnsureAcceptsEvaluations(CompetitionState.Active));

        Assert.Equal(JudgingError.InvalidStateTransition, exception.ErrorType);
    }

    // ---- Close: completeness (FR-033) ---------------------------------------------------------------------------

    [Fact]
    public void CloseSucceedsWhenEveryActiveJudgeEvaluatedEverySample()
    {
        var judgeA = Guid.NewGuid();
        var judgeB = Guid.NewGuid();
        var sample1 = Guid.NewGuid();
        var sample2 = Guid.NewGuid();
        var blindCodes = new Dictionary<Guid, string> { [sample1] = "B001", [sample2] = "B002" };
        var submitted = new[] { (judgeA, sample1), (judgeA, sample2), (judgeB, sample1), (judgeB, sample2) };
        var table = NewTable();

        table.Close(Facts([judgeA, judgeB], [sample1, sample2], submitted, blindCodes), Now);

        Assert.Equal(TableState.Closed, table.State);
        Assert.Equal(Now, table.ClosedAt);
    }

    [Fact]
    public void CloseReportsTheBlindCodeOfASampleMissingOneJudgesEvaluation()
    {
        var judgeA = Guid.NewGuid();
        var judgeB = Guid.NewGuid();
        var sample1 = Guid.NewGuid();
        var sample2 = Guid.NewGuid();
        var blindCodes = new Dictionary<Guid, string> { [sample1] = "B001", [sample2] = "B002" };
        // judgeB never evaluated sample2.
        var submitted = new[] { (judgeA, sample1), (judgeA, sample2), (judgeB, sample1) };
        var table = NewTable();

        var exception = Assert.Throws<JudgingException>(() =>
            table.Close(Facts([judgeA, judgeB], [sample1, sample2], submitted, blindCodes), Now));

        Assert.Equal(JudgingError.EvaluationsIncomplete, exception.ErrorType);
        Assert.Equal(["B002"], Assert.IsAssignableFrom<IEnumerable<string>>(exception.Extensions["missing"]));
        Assert.Equal(TableState.Open, table.State);
        Assert.Null(table.ClosedAt);
    }

    [Fact]
    public void CloseListsASampleMissingMoreThanOneJudgeOnlyOnce()
    {
        var judgeA = Guid.NewGuid();
        var judgeB = Guid.NewGuid();
        var sample1 = Guid.NewGuid();
        var table = NewTable();

        var exception = Assert.Throws<JudgingException>(() =>
            table.Close(Facts([judgeA, judgeB], [sample1], [], new Dictionary<Guid, string> { [sample1] = "B001" }), Now));

        Assert.Equal(["B001"], Assert.IsAssignableFrom<IEnumerable<string>>(exception.Extensions["missing"]));
    }

    [Fact]
    public void CloseListsMissingBlindCodesInSampleOrder()
    {
        var judge = Guid.NewGuid();
        var sample1 = Guid.NewGuid();
        var sample2 = Guid.NewGuid();
        var sample3 = Guid.NewGuid();
        var blindCodes = new Dictionary<Guid, string> { [sample1] = "B001", [sample2] = "B002", [sample3] = "B003" };
        var table = NewTable();

        var exception = Assert.Throws<JudgingException>(() =>
            table.Close(Facts([judge], [sample3, sample1, sample2], [(judge, sample1)], blindCodes), Now));

        Assert.Equal(["B003", "B002"], Assert.IsAssignableFrom<IEnumerable<string>>(exception.Extensions["missing"]));
    }

    [Fact]
    public void CloseSucceedsWhenThereAreNoActiveJudges()
    {
        var sample1 = Guid.NewGuid();
        var table = NewTable();

        table.Close(Facts([], [sample1], [], new Dictionary<Guid, string> { [sample1] = "B001" }), Now);

        Assert.Equal(TableState.Closed, table.State);
    }

    [Fact]
    public void CloseSucceedsWhenThereAreNoSamples()
    {
        var table = NewTable();

        table.Close(Facts([Guid.NewGuid()], [], [], new Dictionary<Guid, string>()), Now);

        Assert.Equal(TableState.Closed, table.State);
    }

    // ---- Close: discrepancies and terminal state (FR-032, FR-033) ----------------------------------------------

    [Fact]
    public void CloseIsBlockedByAnOpenDiscrepancyAndListsItsBlindCodes()
    {
        var judge = Guid.NewGuid();
        var sample1 = Guid.NewGuid();
        var sample2 = Guid.NewGuid();
        var blindCodes = new Dictionary<Guid, string> { [sample1] = "B001", [sample2] = "B002" };
        var submitted = new[] { (judge, sample1), (judge, sample2) };
        var table = NewTable();

        var exception = Assert.Throws<JudgingException>(() =>
            table.Close(Facts([judge], [sample1, sample2], submitted, blindCodes, [sample2]), Now));

        Assert.Equal(JudgingError.DiscrepancyOpen, exception.ErrorType);
        Assert.Equal(["B002"], Assert.IsAssignableFrom<IEnumerable<string>>(exception.Extensions["blindCodes"]));
        Assert.Equal(TableState.Open, table.State);
    }

    [Fact]
    public void MissingEvaluationsAreReportedBeforeAnOpenDiscrepancy()
    {
        var judge = Guid.NewGuid();
        var sample1 = Guid.NewGuid();
        var table = NewTable();

        var exception = Assert.Throws<JudgingException>(() =>
            table.Close(Facts([judge], [sample1], [], new Dictionary<Guid, string> { [sample1] = "B001" }, [sample1]), Now));

        Assert.Equal(JudgingError.EvaluationsIncomplete, exception.ErrorType);
    }

    [Fact]
    public void ClosingAnAlreadyClosedTableIsRejected()
    {
        var table = NewTable();
        table.Close(EmptyFacts(), Now);

        var exception = Assert.Throws<JudgingException>(() => table.Close(EmptyFacts(), Now.AddHours(1)));

        Assert.Equal(JudgingError.TableClosed, exception.ErrorType);
        Assert.Equal(Now, table.ClosedAt);
    }

    // ---- Close readiness: the same rule as Close, every reason at once (FR-176, SC-064) ------------------------

    [Fact]
    public void CloseBlockersListsEveryReasonAndCloseReportsTheFirst()
    {
        var judge = Guid.NewGuid();
        var sample1 = Guid.NewGuid();
        var sample2 = Guid.NewGuid();
        var table = NewTable([judge], [sample1, sample2]);
        var facts = Facts(
            [judge], [sample1, sample2], [(judge, sample2)],
            new Dictionary<Guid, string> { [sample1] = "B001", [sample2] = "B002" }, [sample2]);

        var blockers = table.CloseBlockers(facts);

        Assert.Equal(
            [JudgingError.EvaluationsIncomplete, JudgingError.OrderNotFixed, JudgingError.DiscrepancyOpen],
            blockers.Select(b => b.Error));
        Assert.Equal(["B001"], blockers[0].BlindCodes);
        Assert.Empty(blockers[1].BlindCodes);
        Assert.Equal(["B002"], blockers[2].BlindCodes);
        Assert.Equal(blockers[0].Error, Assert.Throws<JudgingException>(() => table.Close(facts, Now)).ErrorType);
    }

    [Fact]
    public void CloseBlockersDoesNotMentionTheOrderOnceItIsFixed()
    {
        var judge = Guid.NewGuid();
        var sample = Guid.NewGuid();
        var table = NewTable([judge], [sample]);
        table.FixOrder(judge, [sample], CompetitionState.InEvaluation, null, Now);

        var blockers = table.CloseBlockers(Facts([judge], [sample], [], new Dictionary<Guid, string> { [sample] = "B001" }));

        Assert.Equal([JudgingError.EvaluationsIncomplete], blockers.Select(b => b.Error));
    }

    [Fact]
    public void CloseBlockersIsEmptyWheneverCloseSucceedsEvenWithoutAFixedOrder()
    {
        var table = NewTable();

        Assert.Empty(table.CloseBlockers(EmptyFacts()));
        table.Close(EmptyFacts(), Now);

        Assert.Equal([JudgingError.TableClosed], table.CloseBlockers(EmptyFacts()).Select(b => b.Error));
    }
}
