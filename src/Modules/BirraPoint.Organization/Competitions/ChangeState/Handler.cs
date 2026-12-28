using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Competitions.Shared;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Audit;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Competitions.ChangeState;

internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, IAuditWriter auditWriter,
    ICompetitionFinalizationGuard finalizationGuard)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(
        Request request, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // Publishing picks a free slug: one publication at a time, so two equal names cannot take the same one (FR-184).
        // Taken before the competition is read, so of two publications of one competition the second sees it published.
        if (request.Target == CompetitionState.Active)
        {
            await dbContext.Database.ExecuteSqlAsync(
                $"SELECT pg_advisory_xact_lock(hashtext('organization.competition-slug'))", cancellationToken);
        }

        // Row lock serializes concurrent transitions: racing requests must not all pass Competition.ChangeState on
        // the same stale state and each stage an audit row (or a GeneratePdfs job). Losers re-read the
        // committed state after the winner releases the lock and get a 409. The ownership filter stays in
        // the locked query so an unowned competition is still a plain 404.
        var sub = currentUser.Sub;
        var competition = await dbContext.Competitions
            .FromSqlInterpolated(
                $"SELECT * FROM organization.\"Competitions\" WHERE \"Id\" = {request.Id} AND \"CreatedByUserId\" = {sub} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);

        if (competition is null)
        {
            return null;
        }

        // The open tables belong to Judging: they are loaded here and the aggregate decides (FR-006, FR-032).
        IReadOnlyCollection<Guid> openTableIds = request.Target == CompetitionState.Finalized
            ? await finalizationGuard.GetOpenTableIdsAsync(competition.Id, cancellationToken)
            : [];

        var previousState = competition.State;
        if (request.Target == CompetitionState.Active)
        {
            await PublishAsync(competition, cancellationToken);
        }
        else
        {
            competition.ChangeState(request.Target, openTableIds);
        }

        // Audit stages via the change tracker (does not call SaveChanges) — must run before our
        // own SaveChangesAsync so both commit in the same transaction.
        auditWriter.Record(
            "CompetitionStateChanged",
            nameof(Competition),
            competition.Id.ToString(),
            before: new { State = previousState },
            after: new { State = competition.State });

        // The competition raised its state change; its handlers stage the integration event with this save and queue the
        // realtime push for after the commit (FR-077, FR-131).
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new Response(competition.State);
    }

    private async Task PublishAsync(Competition competition, CancellationToken cancellationToken)
    {
        var hasCategoryWithStyles = await dbContext.CompetitionCategoryStyles
            .AnyAsync(s => s.CompetitionId == competition.Id, cancellationToken);

        var slug = CompetitionSlug.FromName(competition.Name);
        var numbered = slug + "-";
        var taken = await dbContext.Competitions
            .Where(c => c.Slug != null && (c.Slug == slug || c.Slug.StartsWith(numbered)))
            .Select(c => c.Slug!)
            .ToListAsync(cancellationToken);

        competition.Publish(
            hasCategoryWithStyles, CompetitionSlug.FirstFree(slug, taken.ToHashSet(StringComparer.Ordinal)),
            await dbContext.CanChargeAsync(competition, cancellationToken));
    }
}
