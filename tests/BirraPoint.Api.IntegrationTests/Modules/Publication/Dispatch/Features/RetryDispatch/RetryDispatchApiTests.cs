using System.Net;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;

namespace BirraPoint.Api.IntegrationTests.Modules.Publication.Dispatch.Features.RetryDispatch;

public sealed class RetryDispatchApiTests(ApiFactory factory) : DispatchApiTestBase(factory), IClassFixture<ApiFactory>
{
    private static readonly string[] InFlightOrCompletedStatuses = ["Pending", "Running", "Completed"];

    // FR-041, FR-137: the reset is synchronous within the request and the delivery is then processed by the consumer; the
    // failure path with a real SMTP error is covered by ResultEmailFailureTests.
    [Fact]
    public async Task RetryDispatchResetsAFailedDeliveryAndItGetsReprocessed()
    {
        using var organizer = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var competitionId = await CreateCompetitionAsync(organizer, "Retry");
        var email = $"brewer-{Guid.NewGuid():N}@brew.example";
        var participantId = await SeedParticipantAsync(competitionId, "Brewer", email);

        await SeedDeliveryAsync(competitionId, participantId, "Failed", attempts: 5, lastError: "simulated SMTP failure");

        var retryResponse = await RetryDispatchAsync(organizer, competitionId, participantId);
        Assert.Equal(HttpStatusCode.OK, retryResponse.StatusCode);

        // The consumer may already have picked the delivery up, so Running is as valid as Pending or Completed here.
        var statusResponse = await GetDispatchStatusAsync(organizer, competitionId);
        using var document = JsonDocument.Parse(await statusResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var row = document.RootElement.EnumerateArray().Single();
        Assert.Contains(row.GetProperty("status").GetString(), InFlightOrCompletedStatuses);

        await PollForAllDispatchRowsCompletedAsync(organizer, competitionId, expectedCount: 1, PollTimeout);
        Assert.Contains(FakeEmailSender.Sent, s => s.ToEmail == email);
        var delivery = Expect.NotNull(await DispatchDb.DeliveryAsync(Factory.ConnectionString, competitionId, participantId));
        Assert.Equal(0, delivery.Attempts);
        Assert.Null(delivery.LastError);
    }

    [Fact]
    public async Task RetryDispatchLeavesCompletedAndRunningDeliveriesUntouched()
    {
        // FR-041 retries failures only: resetting a Completed delivery would resend the email, and resetting a Running one
        // (a consumer is mid-send) would send it twice.
        using var organizer = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var competitionId = await CreateCompetitionAsync(organizer, "RetryUntouched");
        var completedEmail = $"done-{Guid.NewGuid():N}@brew.example";
        var runningEmail = $"busy-{Guid.NewGuid():N}@brew.example";
        var completedParticipant = await SeedParticipantAsync(competitionId, "Done", completedEmail);
        var runningParticipant = await SeedParticipantAsync(competitionId, "Busy", runningEmail);

        await SeedDeliveryAsync(competitionId, completedParticipant, "Completed", attempts: 1);
        await SeedDeliveryAsync(competitionId, runningParticipant, "Running", attempts: 1);

        var retryResponse = await RetryDispatchAsync(organizer, competitionId, completedParticipant, runningParticipant);
        Assert.Equal(HttpStatusCode.OK, retryResponse.StatusCode);
        await EventualAssert.OutboxDrainedAsync(Factory.ConnectionString, EventualAssert.PipelineTimeout);

        var completed = Expect.NotNull(await DispatchDb.DeliveryAsync(Factory.ConnectionString, competitionId, completedParticipant));
        Assert.Equal("Completed", completed.Status);
        Assert.Equal(1, completed.Attempts);

        var running = Expect.NotNull(await DispatchDb.DeliveryAsync(Factory.ConnectionString, competitionId, runningParticipant));
        Assert.Equal("Running", running.Status);
        Assert.Equal(1, running.Attempts);
        // The sender is shared by the class, so another test's email may already be in it.
        Assert.DoesNotContain(FakeEmailSender.Sent, s => s.ToEmail == completedEmail || s.ToEmail == runningEmail);
    }
}
