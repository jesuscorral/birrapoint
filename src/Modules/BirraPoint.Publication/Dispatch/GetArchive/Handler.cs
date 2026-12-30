using BirraPoint.Contracts.Organization;
using BirraPoint.Publication.Domain;
using BirraPoint.Publication.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Publication.Dispatch.GetArchive;

internal sealed class Handler(PublicationDbContext dbContext, ICurrentUser currentUser, ICompetitionAccess competitionAccess)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        if (await competitionAccess.GetOwnedAsync(request.CompetitionId, currentUser.Sub, cancellationToken) is null)
        {
            return null;
        }

        var archive = await dbContext.ResultsArchives
            .AsNoTracking()
            .Where(a => a.CompetitionId == request.CompetitionId)
            .Select(a => new { a.ZipBytes })
            .FirstOrDefaultAsync(cancellationToken);
        if (archive is not null)
        {
            return new Response(archive.ZipBytes, null);
        }

        // No pipeline row yet means the pipeline has not started (or the competition is not finalized): report Pending
        // rather than leaking "no row found" as a distinct state the client would need to handle.
        var archiveStatus = await dbContext.ResultsPipelines
            .AsNoTracking()
            .Where(p => p.CompetitionId == request.CompetitionId)
            .Select(p => (DispatchStatus?)p.ArchiveStatus)
            .FirstOrDefaultAsync(cancellationToken);

        // Complete and not there: it was removed because it named an erased judge, and it is being made again (FR-359).
        return new Response(null, archiveStatus switch
        {
            null => nameof(DispatchStatus.Pending),
            DispatchStatus.Completed => nameof(DispatchStatus.Running),
            var status => status.Value.ToString(),
        });
    }
}
