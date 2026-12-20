using System.Text.Json;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using BuildingBlocks.EmailSender;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.Modules.Publication.Dispatch;

/// <summary>
/// <c>DispatchProgress</c> is pushed to the competition's organizers by the Publication consumers after each step's state
/// change commits (FR-138, contracts/signalr-hub.md): <c>GeneratePdfs</c> and <c>BundleZip</c> go <c>Running</c> then
/// <c>Completed</c>, <c>SendResultEmail</c> does so once per participant, and a failed attempt pushes <c>Pending</c> (then
/// <c>Failed</c> on the last) with the error as <c>detail</c>. The payload stays <c>{ jobType, status, detail? }</c> and
/// <c>status</c> keeps the names the pipeline always used.
/// </summary>
public sealed class DispatchProgressFlowTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private const string Event = "DispatchProgress";
    private static readonly TimeSpan Slow = EventualAssert.PipelineTimeout;
    private static readonly string[] JobTypes = ["GeneratePdfs", "BundleZip", "SendResultEmail"];
    private static readonly string[] Statuses = ["Pending", "Running", "Completed", "Failed"];
    private static readonly string[] AllowedKeys = ["jobType", "status", "detail"];

    private sealed record Push(string JobType, string Status, string? Detail);

    private static async Task<HubTestClient> OrganizerHubAsync(MessagingHost host, string organizerSub, Guid competitionId)
    {
        var hub = await HubTestClient.ConnectAsync(host.Factory.Server, TestJwtIssuer.IssueToken(organizerSub, null, "ORGANIZER"));
        await hub.InvokeAsync("JoinCompetitionAsOrganizer", competitionId);
        return hub;
    }

    /// <summary>Collects pushes until <paramref name="done"/> accepts what was seen, asserting the wire shape of each.</summary>
    private static async Task<List<Push>> CollectUntilAsync(HubTestClient hub, Func<IReadOnlyList<Push>, bool> done)
    {
        var seen = new List<Push>();
        var deadline = DateTime.UtcNow + Slow;
        while (!done(seen))
        {
            var remaining = deadline - DateTime.UtcNow;
            Assert.True(remaining > TimeSpan.Zero, $"Timed out waiting for DispatchProgress pushes; saw {Describe(seen)}.");
            var payload = await hub.NextAsync(Event, remaining);
            Assert.True(payload.HasValue, $"Timed out waiting for DispatchProgress pushes; saw {Describe(seen)}.");
            seen.Add(ReadPush(payload.Value));
        }

        return seen;
    }

    private static Push ReadPush(JsonElement payload)
    {
        Assert.Equal(JsonValueKind.Object, payload.ValueKind);
        Assert.All(payload.EnumerateObject(), p => Assert.Contains(p.Name, AllowedKeys));
        var jobType = payload.GetProperty("jobType").GetString()!;
        var status = payload.GetProperty("status").GetString()!;
        Assert.Contains(jobType, JobTypes);
        Assert.Contains(status, Statuses);
        var detail = payload.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
        return new Push(jobType, status, detail);
    }

    private static string Describe(IEnumerable<Push> pushes) =>
        string.Join(", ", pushes.Select(p => $"{p.JobType}:{p.Status}"));

    private static int Count(IEnumerable<Push> pushes, string jobType, string status) =>
        pushes.Count(p => p.JobType == jobType && p.Status == status);

    // FR-138: every milestone of a successful run, in order, with the unchanged payload.
    [Fact]
    public async Task ASuccessfulRunPushesRunningThenCompletedForEachStepAndOnceForEveryParticipant()
    {
        await using var host = NewMessagingHost();
        var organizerSub = NewOrganizerSub();
        using var organizer = OrganizerClient(host.Factory, organizerSub);
        var closed = await SeedClosedCompetitionAsync(host.Factory, organizer, "Progress", entryCount: 2);
        await using var hub = await OrganizerHubAsync(host, organizerSub, closed.CompetitionId);

        Assert.True((await TransitionAsync(organizer, closed.CompetitionId, "Finalized")).IsSuccessStatusCode);

        var pushes = await CollectUntilAsync(hub, seen => Count(seen, "SendResultEmail", "Completed") >= closed.Entries.Count);

        Assert.Equal(1, Count(pushes, "GeneratePdfs", "Running"));
        Assert.Equal(1, Count(pushes, "GeneratePdfs", "Completed"));
        Assert.Equal(1, Count(pushes, "BundleZip", "Running"));
        Assert.Equal(1, Count(pushes, "BundleZip", "Completed"));
        Assert.Equal(closed.Entries.Count, Count(pushes, "SendResultEmail", "Running"));
        Assert.Equal(closed.Entries.Count, Count(pushes, "SendResultEmail", "Completed"));
        Assert.DoesNotContain(pushes, p => p.Status is "Failed" or "Pending");

        int IndexOf(string jobType, string status) => pushes.FindIndex(p => p.JobType == jobType && p.Status == status);
        Assert.True(IndexOf("GeneratePdfs", "Running") < IndexOf("GeneratePdfs", "Completed"));
        Assert.True(IndexOf("GeneratePdfs", "Completed") < IndexOf("BundleZip", "Running"));
        Assert.True(IndexOf("BundleZip", "Running") < IndexOf("BundleZip", "Completed"));
        Assert.True(IndexOf("BundleZip", "Completed") < IndexOf("SendResultEmail", "Running"));
    }

    // R-151-7: a failed attempt that will be retried pushes Pending, the last one Failed, both carrying the error; the
    // pushes follow the committed state, so a late reader of GET /dispatch sees the same status.
    [Fact]
    public async Task AFailingEmailPushesPendingBetweenAttemptsThenFailedWithTheErrorAsDetail()
    {
        await using var host = NewMessagingHost(settings: new Dictionary<string, string?>
        {
            ["Messaging:Retry:Attempts"] = "2",
            ["Messaging:Retry:MinInterval"] = "00:00:00.2",
            ["Messaging:Retry:MaxInterval"] = "00:00:00.5",
            ["Messaging:Retry:Delta"] = "00:00:00.2",
        });
        var organizerSub = NewOrganizerSub();
        using var organizer = OrganizerClient(host.Factory, organizerSub);
        var closed = await SeedClosedCompetitionAsync(host.Factory, organizer, "ProgressFail");
        var entry = closed.Entries[0];
        ((FakeEmailSender)host.Services.GetRequiredService<IEmailSender>()).FailFor(entry.ParticipantEmail);
        await using var hub = await OrganizerHubAsync(host, organizerSub, closed.CompetitionId);

        Assert.True((await TransitionAsync(organizer, closed.CompetitionId, "Finalized")).IsSuccessStatusCode);

        var pushes = await CollectUntilAsync(hub, seen => Count(seen, "SendResultEmail", "Failed") >= 1);

        var emailPushes = pushes.Where(p => p.JobType == "SendResultEmail").ToList();
        Assert.Equal(["Running", "Pending", "Running", "Failed"], emailPushes.Select(p => p.Status).ToArray());
        Assert.All(emailPushes.Where(p => p.Status is "Pending" or "Failed"), p => Assert.False(string.IsNullOrWhiteSpace(p.Detail)));
        Assert.All(emailPushes.Where(p => p.Status is "Running"), p => Assert.Null(p.Detail));
        var delivery = Expect.NotNull(await DispatchDb.DeliveryAsync(ConnectionString, closed.CompetitionId, entry.ParticipantId));
        Assert.Equal("Failed", delivery.Status);
        Assert.False(string.IsNullOrWhiteSpace(delivery.LastError));
    }
}
