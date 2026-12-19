using BirraPoint.Judging.Domain;

namespace BirraPoint.Api.UnitTests.Modules.Judging.Domain;

/// <summary>
/// The discrepancy rule (FR-031): totals more than 7 points apart, for the same sample, involve both judges; the alert
/// opens for the sample and resolves once nobody is involved. The reconciliation that stages these changes against the
/// stored evaluations needs a real context and is covered by the integration tests.
/// </summary>
public sealed class DiscrepancyAlertTests
{
    [Fact]
    public void ThresholdIsSevenPoints() => Assert.Equal(7, DiscrepancyAlert.Threshold);

    [Fact]
    public void TwoJudgesExactlySevenApartAreNotInvolved()
    {
        var totals = new Dictionary<Guid, int> { [Guid.NewGuid()] = 40, [Guid.NewGuid()] = 33 };

        Assert.Empty(DiscrepancyAlert.ComputeInvolvedJudgeIds(totals));
    }

    [Fact]
    public void TwoJudgesEightApartAreBothInvolved()
    {
        var judgeA = Guid.NewGuid();
        var judgeB = Guid.NewGuid();
        var totals = new Dictionary<Guid, int> { [judgeA] = 40, [judgeB] = 32 };

        Assert.Equal(new HashSet<Guid> { judgeA, judgeB }, DiscrepancyAlert.ComputeInvolvedJudgeIds(totals));
    }

    [Fact]
    public void ThreeJudgesOnlyTheOutliersMoreThanSevenApartAreInvolved()
    {
        var low = Guid.NewGuid();
        var mid = Guid.NewGuid();
        var high = Guid.NewGuid();
        // 40 vs 45 -> 5 apart; 40 vs 50 -> 10 apart (involved); 45 vs 50 -> 5 apart. Only low and high are involved.
        var totals = new Dictionary<Guid, int> { [low] = 40, [mid] = 45, [high] = 50 };

        Assert.Equal(new HashSet<Guid> { low, high }, DiscrepancyAlert.ComputeInvolvedJudgeIds(totals));
    }

    [Fact]
    public void SingleJudgeHasNoOneInvolved()
    {
        var totals = new Dictionary<Guid, int> { [Guid.NewGuid()] = 40 };

        Assert.Empty(DiscrepancyAlert.ComputeInvolvedJudgeIds(totals));
    }

    [Fact]
    public void AllJudgesWithinSevenOfEachOtherResolveToAnEmptySet()
    {
        var totals = new Dictionary<Guid, int>
        {
            [Guid.NewGuid()] = 40,
            [Guid.NewGuid()] = 41,
            [Guid.NewGuid()] = 44,
            [Guid.NewGuid()] = 46,
        };

        Assert.Empty(DiscrepancyAlert.ComputeInvolvedJudgeIds(totals));
    }

    [Fact]
    public void OpenCreatesAnOpenAlertForTheTableAndSample()
    {
        var table = Guid.NewGuid();
        var entry = Guid.NewGuid();

        var alert = DiscrepancyAlert.Open(table, entry, []);

        Assert.Equal(table, alert.TastingTableId);
        Assert.Equal(entry, alert.BeerEntryId);
        Assert.Equal(DiscrepancyStatus.Open, alert.Status);
        Assert.Null(alert.ResolvedAt);
    }

    [Fact]
    public void ResolveClosesTheAlertAndStampsTheInstant()
    {
        var alert = DiscrepancyAlert.Open(Guid.NewGuid(), Guid.NewGuid(), []);
        var at = new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);

        alert.Resolve(at);

        Assert.Equal(DiscrepancyStatus.Resolved, alert.Status);
        Assert.Equal(at, alert.ResolvedAt);
    }
}
