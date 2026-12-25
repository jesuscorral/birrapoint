using System.Net;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.TestHost;

namespace BirraPoint.Api.IntegrationTests.IntegrationEvents;

/// <summary>
/// Integration events carry identifiers only (integration-events.md, FR-085, SC-046, BR-01): the serialized MassTransit
/// body of every message, including the ones Judging consumes, has no entrant or personal field and no value
/// taken from one. The bodies are read as stored in the shared outbox, before any delivery.
/// </summary>
public sealed class IntegrationEventAnonymityTests(ApiFactory factory) : IntegrationEventsTestBase(factory), IClassFixture<ApiFactory>
{
    private const string SecretParticipant = "Zythos Brauerei Secreta";
    private const string SecretBeer = "Secret Stout Reserva";
    private const string SecretBrewery = "Brauerei Zythos";

    private static readonly string[] ForbiddenKeyFragments =
        ["name", "participant", "brewery", "origin", "email", "country", "address", "city", "phone"];

    private static readonly Dictionary<string, string[]> AllowedKeys = new(StringComparer.Ordinal)
    {
        ["organization.competition-finalized"] = ["competitionid"],
        ["organization.judge-email-changed"] = ["competitionid", "judgeid"],
        ["organization.judge-ownership-changed"] = ["competitionid", "judgeid"],
        ["judging.evaluation-corrected"] = ["competitionid", "beerentryid", "evaluationid"],
    };

    [Fact]
    public async Task EveryStoredMessageBodyHasOnlyIdentifierFieldsAndNoEntrantOrPersonalData()
    {
        var secretEmail = NewEmail("secret-brewer");
        var competitionIds = new List<Guid>();

        // Delivery held, so the stored bodies are still there to inspect.
        await using var held = NewMessagingHost(holdOutbox: true);
        using var organizer = OrganizerClient(held.Factory, NewOrganizerSub());
        var services = held.Services;

        // competition-finalized and evaluation-corrected on a finalized competition.
        var closed = await SeedClosedCompetitionAsync(held.Factory, organizer, "Anonymity");
        await MessagingDb.ExecuteAsync(
            ConnectionString,
            "UPDATE organization.\"Participants\" SET \"Name\" = @name, \"Email\" = @email WHERE \"Id\" = @id",
            ("name", SecretParticipant), ("email", secretEmail), ("id", closed.Entries[0].ParticipantId));
        await MessagingDb.ExecuteAsync(
            ConnectionString,
            "UPDATE organization.\"BeerEntries\" SET \"BeerName\" = @beer WHERE \"Id\" = @id",
            ("beer", SecretBeer), ("id", closed.Entries[0].EntryId));
        Assert.Equal(HttpStatusCode.OK, (await TransitionAsync(organizer, closed.CompetitionId, "Finalized")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await CorrectEvaluationAsync(organizer, closed.CompetitionId, closed.Entries[0].EvaluationId)).StatusCode);
        competitionIds.Add(closed.CompetitionId);

        // judge-email-changed, for a judge already seated.
        var competitionId = await CreateCompetitionAsync(organizer, "AnonymityTables");
        var participantId = await SeedParticipantAsync(services, competitionId, SecretParticipant, secretEmail);
        var entryId = await SeedEntryAsync(services, competitionId, participantId, SecretBeer);
        var judgeId = await SeedJudgeAsync(services, competitionId, NewEmail("judge"));
        var tableName = $"Table {Guid.NewGuid():N}";
        var tableId = await ReadIdAsync(await CreateTableAsync(organizer, competitionId, tableName, [judgeId], []));
        Assert.Equal(HttpStatusCode.OK, (await UpdateTableAsync(organizer, competitionId, tableId, tableName, [judgeId], [entryId])).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await UpdateJudgeEmailAsync(organizer, competitionId, judgeId, secretEmail)).StatusCode);
        competitionIds.Add(competitionId);

        // judge-ownership-changed, by the first visit of a judge the organizer added.
        var visitorSub = $"judge-{Guid.NewGuid():N}";
        await SeedJudgeAsync(services, competitionId, $"{visitorSub}@brew.example");
        using var visitor = JudgeClient(held.Factory, visitorSub);
        using var visit = await visitor.GetAsync(Urls.Rel("/api/v1/me/tables"), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, visit.StatusCode);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (entityName, allowed) in AllowedKeys)
        {
            foreach (var body in await MassTransitDb.OutboxBodiesAsync(ConnectionString, entityName))
            {
                using (body)
                {
                    // The outbox stores the message itself (the envelope is built when it is sent), so the root is the payload.
                    var message = body.RootElement;
                    if (!competitionIds.Contains(Property(message, "competitionId").GetGuid()))
                    {
                        continue;
                    }

                    seen.Add(entityName);
                    AssertIdentifiersOnly(entityName, body.RootElement, message, allowed);
                }
            }
        }

        Assert.Equal(AllowedKeys.Keys.Order(StringComparer.Ordinal), seen.Order(StringComparer.Ordinal));
    }

    private static JsonElement Property(JsonElement element, string name)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value;
            }
        }

        throw new KeyNotFoundException($"No '{name}' property in {element}");
    }

    private static void AssertIdentifiersOnly(string entityName, JsonElement envelope, JsonElement message, string[] allowedKeys)
    {
        var text = envelope.GetRawText();
        foreach (var secret in new[] { SecretParticipant, SecretBeer, SecretBrewery, "@brew.example" })
        {
            Assert.DoesNotContain(secret, text, StringComparison.OrdinalIgnoreCase);
        }

        foreach (var property in message.EnumerateObject())
        {
            var key = property.Name;
            Assert.Contains(allowedKeys, allowed => string.Equals(allowed, key, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(ForbiddenKeyFragments, fragment => key.Contains(fragment, StringComparison.OrdinalIgnoreCase));
            AssertOnlyGuids(entityName, property.Value);
        }
    }

    private static void AssertOnlyGuids(string entityName, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray())
                {
                    AssertOnlyGuids(entityName, item);
                }

                break;
            case JsonValueKind.String:
                Assert.True(value.TryGetGuid(out _), $"{entityName} carries a non-identifier value.");
                break;
            default:
                Assert.Fail($"{entityName} carries a {value.ValueKind} value; only identifiers are allowed.");
                break;
        }
    }
}
