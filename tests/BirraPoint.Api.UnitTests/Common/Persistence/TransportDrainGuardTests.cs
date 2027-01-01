using BirraPoint.Host.Common.Persistence;

namespace BirraPoint.Api.UnitTests.Common.Persistence;

/// <summary>FR-398: the application does not start on RabbitMQ while messages wait in the database.</summary>
public sealed class TransportDrainGuardTests
{
    [Fact]
    public void NothingWaitingProceeds()
    {
        Assert.Null(TransportDrainGuard.Evaluate([]));
        Assert.Null(TransportDrainGuard.Evaluate([("BundleZip", 0)]));
    }

    [Fact]
    public void WaitingMessagesAreRefusedWithTheirNumberAndQueues()
    {
        var problem = TransportDrainGuard.Evaluate([("SendResultEmail", 3), ("BundleZip", 1), ("GeneratePdfs", 0)]);

        Assert.NotNull(problem);
        Assert.Contains("4 messages (BundleZip: 1, SendResultEmail: 3)", problem, StringComparison.Ordinal);
        Assert.DoesNotContain("GeneratePdfs", problem, StringComparison.Ordinal);
    }
}
