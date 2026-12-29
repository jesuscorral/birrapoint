using BirraPoint.Judging.Domain;
using BirraPoint.Organization.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.TestHost;

/// <summary>Direct-to-database seeding for tests that resolve cross-module contracts from the
/// service provider instead of going through HTTP.</summary>
internal sealed class ContractSeeder(IServiceProvider services)
{
    public const string LongComment = "This comment is long enough to satisfy the minimum length rule.";

    public async Task<Guid> CompetitionAsync()
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        var competition = OrganizationSeed.Competition($"Contract {Guid.NewGuid():N}", "Venue", new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 3), $"organizer-{Guid.NewGuid():N}");
        db.Competitions.Add(competition);
        await db.SaveChangesAsync();
        return competition.Id;
    }

    public async Task<Guid> EntryAsync(
        Guid competitionId,
        string participantEmail,
        string[]? collaboratorEmails = null,
        Action<BeerEntry>? configure = null,
        string? participantAccount = null)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        var participant = new Participant { CompetitionId = competitionId, Name = "Entrant Name", Email = participantEmail };
        if (participantAccount is not null)
        {
            participant.RecordRegistration(
                participantAccount, new BrewerDetails("Entrant Name", null, null, null), DateTimeOffset.UtcNow, "test");
            participant.ClearDomainEvents();
        }

        db.Participants.Add(participant);
        await db.SaveChangesAsync();

        var entry = new BeerEntry
        {
            CompetitionId = competitionId,
            ParticipantId = participant.Id,
            BeerName = "Beer",
            StyleCode = "21A",
            BlindCode = $"B{Guid.NewGuid():N}"[..8],
        };
        configure?.Invoke(entry);
        foreach (var email in collaboratorEmails ?? [])
        {
            entry.Collaborators.Add(new EntryCollaborator { Email = email });
        }

        db.BeerEntries.Add(entry);
        await db.SaveChangesAsync();
        return entry.Id;
    }

    public async Task<Guid> JudgeAsync(Guid competitionId, string email, string? displayName = null, string? bjcpRank = null, Action<Judge>? configure = null, string? keycloakUserId = null)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        var judge = new Judge
        {
            CompetitionId = competitionId,
            Email = email,
            DisplayName = displayName ?? email.Split('@')[0],
            BjcpRank = bjcpRank,
            KeycloakUserId = keycloakUserId ?? $"kc-{Guid.NewGuid():N}",
        };
        configure?.Invoke(judge);
        db.Judges.Add(judge);
        await db.SaveChangesAsync();
        return judge.Id;
    }

    public async Task<Guid> TableAsync(Guid competitionId, string name, TableState state = TableState.Open)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        var table = new TastingTable(competitionId, name);
        if (state == TableState.Closed)
        {
            JudgingSeed.Close(table);
        }

        db.TastingTables.Add(table);
        await db.SaveChangesAsync();
        return table.Id;
    }

    public async Task<Guid> CategoryAsync(Guid competitionId, string name)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        var category = new CompetitionCategory { CompetitionId = competitionId, Name = name };
        db.CompetitionCategories.Add(category);
        await db.SaveChangesAsync();
        return category.Id;
    }

    public async Task TableJudgeAsync(Guid tableId, Guid judgeId, bool removed = false)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        db.TableJudges.Add(new TableJudge(tableId, judgeId, removed ? DateTimeOffset.UtcNow : null));
        await db.SaveChangesAsync();
    }

    public async Task SampleAsync(Guid tableId, Guid beerEntryId)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        db.TableSamples.Add(new TableSample(tableId, beerEntryId));
        await db.SaveChangesAsync();
    }

    public async Task EvaluationAsync(
        Guid tableId, Guid judgeId, Guid beerEntryId, string? descriptorsJson = null, string? feedback = null,
        EvaluationStatus status = EvaluationStatus.Confirmed)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetTestDb();
        db.Evaluations.Add(JudgingSeed.Evaluation(
            tableId, judgeId, beerEntryId, descriptorsJson: descriptorsJson, feedback: feedback, status: status));
        await db.SaveChangesAsync();
    }
}
