using BirraPoint.Host.Common.Persistence;

namespace BirraPoint.Api.UnitTests.Common.Persistence;

/// <summary>FR-128: startup refuses to migrate while any legacy outbox holds undelivered rows, naming each schema.</summary>
public sealed class LegacyOutboxDrainGuardTests
{
    [Fact]
    public void AllDrainedProceeds() =>
        Assert.Null(LegacyOutboxDrainGuard.Evaluate([("organization", 0), ("judging", 0)]));

    [Fact]
    public void NoSchemasProceeds() =>
        Assert.Null(LegacyOutboxDrainGuard.Evaluate([]));

    [Fact]
    public void OneUndrainedSchemaIsRefusedNamingItAndTheCount()
    {
        var problem = LegacyOutboxDrainGuard.Evaluate([("organization", 0), ("judging", 3)]);

        Assert.NotNull(problem);
        Assert.Contains("judging: 3", problem, StringComparison.Ordinal);
        Assert.DoesNotContain("organization", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryUndrainedSchemaIsNamed()
    {
        var problem = LegacyOutboxDrainGuard.Evaluate([("organization", 1), ("judging", 2)]);

        Assert.NotNull(problem);
        Assert.Contains("organization: 1", problem, StringComparison.Ordinal);
        Assert.Contains("judging: 2", problem, StringComparison.Ordinal);
        Assert.Contains("FR-128", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void GuardCoversTheOrganizationAndJudgingOutboxes() =>
        Assert.Equal(["organization", "judging"], LegacyOutboxDrainGuard.Schemas);
}
