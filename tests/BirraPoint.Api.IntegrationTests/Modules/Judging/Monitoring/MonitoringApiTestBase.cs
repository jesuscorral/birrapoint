using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.TestHost;
using BirraPoint.Judging.Domain;
using BirraPoint.Organization.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.Modules.Judging.Monitoring;

/// <summary>Shared clients, seeding and request helpers for the Monitoring slice contract tests (contracts/rest-api.md §Monitoring &amp; audit). Only helpers used by more than one test class live here; the rest stay private in their class.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal",
    Justification = "Base class of public xUnit test classes; C# requires a base class to be at least as accessible as its derived classes.")]
public abstract class MonitoringApiTestBase(ApiFactory factory)
{
    private protected ApiFactory Factory => factory;

    private protected const string StyleCodeApa = "21A";
    private protected const string LongComment = "This comment is long enough to satisfy the minimum length rule.";

    private protected HttpClient OrganizerClient(string sub)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestJwtIssuer.IssueToken(sub, null, "ORGANIZER"));
        return client;
    }

    private protected HttpClient JudgeClient(string sub)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestJwtIssuer.IssueToken(sub, $"{sub}@brew.example", "JUDGE"));
        return client;
    }

    private protected static async Task<Guid> CreateCompetitionAsync(HttpClient client, string namePrefix = "Monitoring")
    {
        var response = await client.PostAsJsonAsync("/api/v1/competitions", new
        {
            name = $"{namePrefix} {Guid.NewGuid():N}",
            venue = "Centro de Convenciones",
            startDate = "2026-08-01",
            endDate = "2026-08-03",
        });
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        return created.GetProperty("id").GetGuid();
    }

    private protected static string NewBlindCode() => $"B{Guid.NewGuid():N}"[..8];

    private protected async Task<Guid> SeedParticipantAsync(Guid competitionId, string name, string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        var participant = new Participant { CompetitionId = competitionId, Name = name, Email = email, KeycloakUserId = SeedAccount.For(email) };
        db.Participants.Add(participant);
        await db.SaveChangesAsync();
        return participant.Id;
    }

    private protected async Task<Guid> SeedBeerEntryAsync(
        Guid competitionId, Guid participantId, string beerName, string styleCode = StyleCodeApa)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        var entry = new BeerEntry
        {
            CompetitionId = competitionId,
            ParticipantId = participantId,
            BeerName = beerName,
            StyleCode = styleCode,
            BlindCode = NewBlindCode(),
        };
        db.BeerEntries.Add(entry);
        await db.SaveChangesAsync();
        return entry.Id;
    }

    private protected async Task<Guid> SeedJudgeAsync(Guid competitionId, string email, string keycloakUserId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        var judge = new Judge
        {
            CompetitionId = competitionId,
            Email = email,
            DisplayName = email.Split('@')[0],
            KeycloakUserId = keycloakUserId,
        };
        db.Judges.Add(judge);
        await db.SaveChangesAsync();
        return judge.Id;
    }

    private protected async Task<Guid> SeedTableAsync(Guid competitionId, string name)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        var table = new TastingTable(competitionId, name);
        db.TastingTables.Add(table);
        await db.SaveChangesAsync();
        return table.Id;
    }

    private protected async Task SeedTableJudgeAsync(Guid tableId, Guid judgeId, bool removed = false)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        db.TableJudges.Add(new TableJudge(tableId, judgeId, removed ? DateTimeOffset.UtcNow : null));
        await db.SaveChangesAsync();
    }

    private protected async Task SeedTableSampleAsync(Guid tableId, Guid beerEntryId, int? sequenceOrder = null)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        db.TableSamples.Add(new TableSample(tableId, beerEntryId, sequenceOrder));
        await db.SaveChangesAsync();
    }

    /// <summary>Seeds a submitted Evaluation directly, bypassing the SubmitEvaluation sequencing
    /// preconditions — monitoring is a read-only slice over whatever evaluations already exist,
    /// so exercising the submit flow itself is out of scope here (covered by
    /// SubmitEvaluationApiTests/CloseTableApiTests).</summary>
    private protected async Task<Guid> SeedEvaluationAsync(
        Guid tableId, Guid judgeId, Guid beerEntryId, int aroma = 10, int appearance = 2, int flavor = 15, int mouthfeel = 4, int overall = 8,
        string? descriptorsJson = null, string? feedback = null, EvaluationStatus status = EvaluationStatus.Confirmed)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        var evaluation = JudgingSeed.Evaluation(
            tableId, judgeId, beerEntryId, aroma, appearance, flavor, mouthfeel, overall, descriptorsJson, feedback, status);
        db.Evaluations.Add(evaluation);
        await db.SaveChangesAsync();
        return evaluation.Id;
    }

    /// <summary>A table with three judges, "ana" and "berta" active and "carla" removed, and two beers. Ana (39) and Berta
    /// (24) disagree on the first one, and Carla had sent it too. The second one is pending for everybody.</summary>
    private protected async Task<ProgressTable> SeedProgressTableAsync(
        HttpClient organizer, string? descriptorsJson = null, string? feedback = null)
    {
        var competitionId = await CreateCompetitionAsync(organizer);
        var tableId = await SeedTableAsync(competitionId, "Mesa 1");
        var suffix = $"{Guid.NewGuid():N}";
        var ana = await SeedJudgeAsync(competitionId, $"ana-{suffix}@brew.example", $"ana-{suffix}");
        var berta = await SeedJudgeAsync(competitionId, $"berta-{suffix}@brew.example", $"berta-{suffix}");
        var carla = await SeedJudgeAsync(competitionId, $"carla-{suffix}@brew.example", $"carla-{suffix}");
        await SeedTableJudgeAsync(tableId, ana);
        await SeedTableJudgeAsync(tableId, berta);
        await SeedTableJudgeAsync(tableId, carla, removed: true);
        var participant = await SeedParticipantAsync(competitionId, SecretBrewer, $"brewer-{suffix}@brew.example");
        var second = await SeedBeerEntryAsync(competitionId, participant, SecretBeer);
        var first = await SeedBeerEntryAsync(competitionId, participant, SecretBeer);
        await SeedTableSampleAsync(tableId, second, 2);
        await SeedTableSampleAsync(tableId, first, 1);
        await SeedEvaluationAsync(tableId, ana, first, descriptorsJson: descriptorsJson, feedback: feedback, status: EvaluationStatus.PendingConsensus);
        await SeedEvaluationAsync(tableId, berta, first, aroma: 5, appearance: 1, flavor: 10, mouthfeel: 3, overall: 5, status: EvaluationStatus.PendingConsensus);
        await SeedEvaluationAsync(tableId, carla, first);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        var alert = DiscrepancyAlert.Open(tableId, first, [ana, berta]);
        alert.ClearDomainEvents();
        db.DiscrepancyAlerts.Add(alert);
        await db.SaveChangesAsync();
        return new ProgressTable(competitionId, tableId, ana, berta, carla, first, second);
    }

    private protected const string SecretBeer = "Nombre Secreto";
    private protected const string SecretBrewer = "Cervecera Secreta";

    private protected sealed record ProgressTable(
        Guid CompetitionId, Guid TableId, Guid Ana, Guid Berta, Guid Carla, Guid FirstBeer, Guid SecondBeer);

    /// <summary>FR-389: the answer names beers by blind code and style only.</summary>
    private protected static void AssertNoEntrant(string json)
    {
        Assert.DoesNotContain(SecretBeer, json, StringComparison.Ordinal);
        Assert.DoesNotContain(SecretBrewer, json, StringComparison.Ordinal);
        Assert.DoesNotContain("beerName", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("participant", json, StringComparison.OrdinalIgnoreCase);
    }
}
