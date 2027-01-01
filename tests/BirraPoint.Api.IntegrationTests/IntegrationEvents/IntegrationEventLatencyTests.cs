using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.EmailSender;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

/// <summary>
/// Delivery follows the commit through the shared outbox and either transport without waiting for a periodic sweep
/// (SC-042, SC-140): 95% of 50 judge decisions have their email handed to the sender within one second of the originating commit.
/// The class runs alone: every host of the suite shares one database and so one set of transport queues, and the
/// consumers of hosts busy with other classes compete for the same messages, which inflates the latency measured here.
/// </summary>
[Collection(Name)]
public sealed class IntegrationEventLatencyTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    internal const string Name = "Messaging latency";

    private const int Changes = 50;
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(1);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DecisionEmailsLeaveWithinOneSecondAtP95OverFiftyDecisions(bool onRabbitMq)
    {
        var emails = new FakeEmailSender();
        await using var messaging = NewMessagingHost(
            rabbitMq: onRabbitMq ? await (await RabbitMqServer.SharedAsync()).NewVirtualHostAsync() : null, configureServices: services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(emails);
        });
        var host = messaging.Factory;
        using var organizer = OrganizerClient(host, NewOrganizerSub());
        var competitionId = await CreateCompetitionAsync(organizer);
        var email = NewEmail("applicant");
        var applicationId = await SeedApplicationAsync(host.Services, competitionId, email);

        // Each change of decision sends one email. The first is a warm-up (JIT, connection pool, first dispatcher sweep)
        // and is not measured.
        var latencies = new List<TimeSpan>();
        for (var i = 0; i < Changes + 1; i++)
        {
            var response = await organizer.PostAsJsonAsync(
                $"/api/v1/competitions/{competitionId}/judge-applications/{applicationId}/decision",
                new { decision = i % 2 == 0 ? "Accepted" : "Rejected" }, TestContext.Current.CancellationToken);
            var committed = Stopwatch.StartNew(); // the response is sent after the commit
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

            while (emails.SentCount(email) <= i)
            {
                Assert.True(committed.Elapsed < EventualAssert.DefaultTimeout, $"Email of decision {i} not sent after {committed.Elapsed}.");
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }

            if (i > 0)
            {
                latencies.Add(committed.Elapsed);
            }
        }

        var p95 = latencies.Order().ElementAt((int)Math.Ceiling(0.95 * latencies.Count) - 1);
        Assert.True(p95 <= Budget, $"p95 commit-to-email was {p95}, budget {Budget}.");
    }

    private static async Task<Guid> SeedApplicationAsync(IServiceProvider services, Guid competitionId, string email)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        var application = new JudgeApplication(
            competitionId, new ApplicantAccount($"kc-{Guid.NewGuid():N}", email, "Applicant"),
            new JudgeData(null, null, null, null), DateTimeOffset.UtcNow);
        db.JudgeApplications.Add(application);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return application.Id;
    }
}

/// <summary>Not run in parallel with any other test class.</summary>
[CollectionDefinition(IntegrationEventLatencyTests.Name, DisableParallelization = true)]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal",
    Justification = "xUnit requires collection definition classes to be public (xUnit1027).")]
public sealed class MessagingLatencyGroup;
