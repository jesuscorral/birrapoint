using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.IntegrationEvents;
using BirraPoint.Api.IntegrationTests.TestHost;
using BuildingBlocks.EmailSender;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications.JudgeApplicationsApi;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.JudgeApplications;

/// <summary>Who never receives an allergy declaration (US61, FR-259, FR-260, SC-090): one competition is run from the
/// application to a corrected, finalized evaluation, and everything that leaves for anybody but the declaring judge and
/// the organizer is searched for it.</summary>
public sealed class JudgeAllergiesPrivacyTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private const string FirstSecret = "Zzsecreto-primero";
    private const string CorrectedSecret = "Zzsecreto-corregido";

    private static readonly string[] Secrets = [FirstSecret, CorrectedSecret, "Molluscs", "Lupin"];

    private readonly ApiFactory _factory = factory;

    [Fact]
    public async Task NoJudgeOrBrewerAnswerHubMessageEmailOrAuditEntryContainsADeclaration()
    {
        // A host of its own, gone with the test: the class factory's host never starts, so nothing delivers what the
        // other test holds back.
        await using var live = NewMessagingHost();
        var run = await RunAsync(live.Factory, listen: true);

        // Guards against a vacuous pass: the organizer does receive it.
        Assert.Contains(CorrectedSecret, run.OrganizerView, StringComparison.Ordinal);
        Assert.NotEmpty(run.HubMessages);
        Assert.Contains(run.HubMessages, m => m.StartsWith("table ", StringComparison.Ordinal));
        Assert.Contains(run.HubMessages, m => m.StartsWith("organizers ", StringComparison.Ordinal));
        await EventualAssert.OutboxDrainedAsync(_factory.ConnectionString);

        foreach (var (label, body) in run.Answers)
        {
            AssertClean(label, body);
        }

        // Answers about the table do not even hint that the question exists.
        foreach (var (label, body) in run.Answers.Where(a => a.Label.Contains("/me/tables", StringComparison.Ordinal)))
        {
            Assert.False(body.Contains("allerg", StringComparison.OrdinalIgnoreCase), $"{label} hints at allergies");
        }

        foreach (var message in run.HubMessages)
        {
            AssertClean("hub", message);
            Assert.DoesNotContain("allerg", message, StringComparison.OrdinalIgnoreCase);
        }

        var emails = ((FakeEmailSender)live.Services.GetRequiredService<IEmailSender>()).Sent;
        Assert.NotEmpty(emails);
        foreach (var mail in emails)
        {
            AssertClean($"email to {mail.ToEmail}", mail.Subject + mail.HtmlBody);
        }

        await using var scope = live.Services.CreateAsyncScope();
        var audit = await scope.ServiceProvider.GetTestDb().AuditLogs.AsNoTracking()
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.NotEmpty(audit);
        foreach (var entry in audit)
        {
            var row = JsonSerializer.Serialize(entry);
            AssertClean("audit", row);
            Assert.DoesNotContain("allerg", row, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task NoMessageBetweenModulesContainsADeclaration()
    {
        // Delivery held, so every committed message is still there to inspect.
        await using var held = NewMessagingHost(holdOutbox: true);

        await RunAsync(held.Factory, listen: false);

        var messages = new List<string>();
        await using var connection = await MessagingDb.OpenAsync(_factory.ConnectionString);
        await using var command = new Npgsql.NpgsqlCommand(
            "SELECT \"MessageType\" || ' ' || \"Body\" || ' ' || coalesce(\"Headers\", '') FROM messaging.\"OutboxMessage\"", connection);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            messages.Add(reader.GetString(0));
        }

        Assert.Contains(messages, m => m.Contains("competition-finalized", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(messages, m => m.Contains("evaluation-corrected", StringComparison.OrdinalIgnoreCase));
        foreach (var message in messages)
        {
            AssertClean("message", message);
            Assert.DoesNotContain("allerg", message, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static void AssertClean(string label, string text)
    {
        foreach (var secret in Secrets)
        {
            Assert.False(text.Contains(secret, StringComparison.OrdinalIgnoreCase), $"{label} contains '{secret}': {text}");
        }
    }

    private sealed record Run(List<(string Label, string Body)> Answers, List<string> HubMessages, string OrganizerView);

    private static HttpClient Client(WebApplicationFactory<Program> host, string token)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static string Token(Account account, string role) =>
        TestJwtIssuer.IssueToken(account.Sub, account.Email, account.EmailVerified, account.Name, [role]);

    /// <summary>Two judges at one table, the first one declaring; a brewer registers; the declaration is corrected; the
    /// table is judged with a discrepancy and closed; the competition is finalized and an evaluation corrected.</summary>
    private static async Task<Run> RunAsync(WebApplicationFactory<Program> host, bool listen)
    {
        var token = TestContext.Current.CancellationToken;
        var answers = new List<(string, string)>();
        var organizerSub = NewOrganizerSub();
        using var organizer = OrganizerClient(host, organizerSub);
        var (declaring, silent) = (NewAccount("declaring"), NewAccount("silent"));
        using var first = Client(host, Token(declaring, "JUDGE"));
        using var second = Client(host, Token(silent, "JUDGE"));
        using var declaringAsBrewer = Client(host, Token(declaring, "BREWER"));
        using var brewer = Client(host, Token(NewAccount("brewer"), "BREWER"));

        var (competitionId, _) = await CreateCompetitionWithNameAsync(organizer, "Alergias");
        // The window has to be open for applications.
        await MessagingDb.ExecuteAsync(
            await ConnectionStringAsync(host),
            "UPDATE organization.\"Competitions\" SET \"StartRegistration\" = CURRENT_DATE - 30, \"EndRegistration\" = CURRENT_DATE + 30 WHERE \"Id\" = @id",
            ("id", competitionId));
        Assert.Equal(HttpStatusCode.OK, (await TransitionAsync(organizer, competitionId, "Active")).StatusCode);
        var slug = (await GetJsonAsync(organizer, $"/api/v1/competitions/{competitionId}")).GetProperty("slug").GetString()!;
        var form = $"/api/v1/competitions/by-slug/{slug}/judge-application";

        async Task<string> SendAsync(HttpClient client, HttpMethod method, string path, object? body = null, string? key = null)
        {
            using var request = new HttpRequestMessage(method, Urls.Rel(path))
            {
                Content = body is null ? null : JsonContent.Create(body),
            };
            if (key is not null)
            {
                request.Headers.Add("X-Idempotency-Key", key);
            }

            using var response = await client.SendAsync(request, token);
            var raw = await response.Content.ReadAsStringAsync(token);
            Assert.True(response.IsSuccessStatusCode, $"{method} {path} -> {(int)response.StatusCode} {raw}");
            if (client != organizer)
            {
                answers.Add(($"{method} {path} {(client == first ? "declaring" : "other")}", raw));
            }

            return raw;
        }

        var version = (await GetJsonAsync(first, form)).GetProperty("allergiesConsentVersion").GetString();
        object Allergies(string allergen, string other) =>
            new { allergens = new[] { allergen }, other, consent = new { accepted = true, version } };

        async Task<Guid> ApplyAsync(HttpClient judge, object? allergies)
        {
            using var response = await judge.PostAsJsonAsync($"{form}s", new { allergies }, token);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var raw = await response.Content.ReadAsStringAsync(token);
            answers.Add(("apply", raw));
            return JsonDocument.Parse(raw).RootElement.GetProperty("id").GetGuid();
        }

        var declaringId = await ApplyAsync(first, Allergies("Molluscs", FirstSecret));
        var silentId = await ApplyAsync(second, null);
        foreach (var id in new[] { declaringId, silentId })
        {
            await SendAsync(organizer, HttpMethod.Post, $"/api/v1/competitions/{competitionId}/judge-applications/{id}/decision",
                new { decision = "Accepted" });
        }

        await SendAsync(first, HttpMethod.Put, $"/api/v1/me/judge-applications/{declaringId}/allergies",
            new { allergies = Allergies("Lupin", CorrectedSecret) });

        var organizerView =
            await SendAsync(organizer, HttpMethod.Get, $"/api/v1/competitions/{competitionId}/judges") +
            await SendAsync(organizer, HttpMethod.Get, $"/api/v1/competitions/{competitionId}/judge-applications");
        var judges = (await GetJsonAsync(organizer, $"/api/v1/competitions/{competitionId}/judges")).EnumerateArray()
            .ToDictionary(j => j.GetProperty("email").GetString()!, j => j.GetProperty("id").GetGuid());

        // Brewer side, including the declaring judge acting as a brewer.
        var entryFormPath = $"/api/v1/competitions/by-slug/{slug}/entry-form";
        var entryForm = JsonDocument.Parse(await SendAsync(brewer, HttpMethod.Get, entryFormPath)).RootElement;
        var category = entryForm.GetProperty("categories")[0];
        await SendAsync(brewer, HttpMethod.Post, $"/api/v1/competitions/by-slug/{slug}/entries", new
        {
            submissionId = Guid.NewGuid(),
            brewer = new { fullName = "Ana Gomez", acceMemberNumber = "1423", dateOfBirth = "1988-03-09", phone = "600111222" },
            beers = new[] { new { beerName = "Lupulo", categoryId = category.GetProperty("id").GetGuid(), styleCode = "21A", abvPercent = 6.0 } },
            consent = new { accepted = true, version = entryForm.GetProperty("consentVersion").GetString() },
        });
        await SendAsync(declaringAsBrewer, HttpMethod.Get, entryFormPath);
        using (var anonymous = host.CreateClient())
        {
            await SendAsync(anonymous, HttpMethod.Get, "/api/v1/public/competitions");
            await SendAsync(anonymous, HttpMethod.Get, $"/api/v1/public/competitions/{slug}");
        }

        var participant = await SeedParticipantAsync(host.Services, competitionId, "Entrant", NewEmail("entrant"));
        var entryId = await SeedEntryAsync(host.Services, competitionId, participant, "Sample");
        var tableId = JsonDocument.Parse(await SendAsync(organizer, HttpMethod.Post, $"/api/v1/competitions/{competitionId}/tables",
            new { name = "Mesa", judgeIds = new[] { judges[declaring.Email], judges[silent.Email] }, beerEntryIds = new[] { entryId } }))
            .RootElement.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await TransitionAsync(organizer, competitionId, "InEvaluation")).StatusCode);

        HubTestClient? organizerHub = null;
        HubTestClient? tableHub = null;
        var hubMessages = new List<string>();
        if (listen)
        {
            organizerHub = await HubTestClient.ConnectAsync(host.Server, TestJwtIssuer.IssueToken(organizerSub, null, "ORGANIZER"));
            await organizerHub.InvokeAsync("JoinCompetitionAsOrganizer", competitionId);
            tableHub = await HubTestClient.ConnectAsync(host.Server, Token(silent, "JUDGE"));
            await tableHub.InvokeAsync("JoinTable", tableId);
        }

        var tables = $"/api/v1/me/tables/{tableId}";
        await SendAsync(second, HttpMethod.Get, "/api/v1/me/tables");
        await SendAsync(second, HttpMethod.Get, $"{tables}/judges");
        await SendAsync(second, HttpMethod.Get, "/api/v1/me/judge-applications");
        await SendAsync(second, HttpMethod.Get, form);
        await SendAsync(second, HttpMethod.Post, $"{tables}/order", new { orderedBeerEntryIds = new[] { entryId } });
        await SendAsync(second, HttpMethod.Get, $"{tables}/samples");

        var comments = new
        {
            aroma = LongComment,
            appearance = LongComment,
            flavor = LongComment,
            mouthfeel = LongComment,
            overall = LongComment,
        };
        var high = new { aroma = 10, appearance = 2, flavor = 16, mouthfeel = 4, overall = 8 };
        var low = new { aroma = 5, appearance = 1, flavor = 10, mouthfeel = 2, overall = 2 };
        await SendAsync(first, HttpMethod.Post, $"{tables}/evaluations",
            new { beerEntryId = entryId, scores = high, comments }, $"{competitionId}:{tableId}:first:{entryId}");
        var submitted = await SendAsync(second, HttpMethod.Post, $"{tables}/evaluations",
            new { beerEntryId = entryId, scores = low, comments }, $"{competitionId}:{tableId}:second:{entryId}");
        var evaluationId = JsonDocument.Parse(submitted).RootElement.GetProperty("evaluationId").GetGuid();
        await SendAsync(second, HttpMethod.Get, $"{tables}/discrepancies");
        await SendAsync(second, HttpMethod.Get, $"{tables}/close-readiness");
        await SendAsync(second, HttpMethod.Put, $"{tables}/evaluations/{evaluationId}", new { scores = high, comments });
        await SendAsync(second, HttpMethod.Post, $"{tables}/close");

        Assert.Equal(HttpStatusCode.OK, (await TransitionAsync(organizer, competitionId, "Finalized")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await CorrectEvaluationAsync(organizer, competitionId, evaluationId)).StatusCode);

        if (listen)
        {
            foreach (var (group, hub) in new[] { ("table", tableHub!), ("organizers", organizerHub!) })
            {
                hubMessages.AddRange((await hub.DrainAsync(TimeSpan.FromSeconds(3))).Select(m => $"{group} {m}"));
                await hub.DisposeAsync();
            }
        }

        return new Run(answers, hubMessages, organizerView);
    }

    private static Task<string> ConnectionStringAsync(WebApplicationFactory<Program> host) =>
        Task.FromResult(host.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()["ConnectionStrings:db"]!);
}
