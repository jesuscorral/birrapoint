using BirraPoint.Common.Domain;
using BirraPoint.Common.Persistence;
using BirraPoint.Common.Persistence.Jobs;
using BirraPoint.Contracts.Organization;
using BirraPoint.Publication.Persistence;
using BuildingBlocks.Identity;
using BuildingBlocks.Jobs;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Publication.Dispatch.GetArchive;

internal sealed class Handler(PublicationDbContext dbContext, JobsDbContext jobsDb, ICurrentUser currentUser, ICompetitionAccess competitionAccess)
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

        // No BundleZip job yet implies the pipeline hasn't reached that stage — report Pending
        // rather than leaking "no job found" as a distinct state the client would need to handle.
        var bundleStatus = await jobsDb.DispatchJobs
            .AsNoTracking()
            .OfDispatchType(DispatchJobType.BundleZip)
            .Where(j => j.GroupKey == request.CompetitionId)
            .OrderByDescending(j => j.CreatedAt)
            .Select(j => (JobStatus?)j.Status)
            .FirstOrDefaultAsync(cancellationToken);

        return new Response(null, (bundleStatus ?? JobStatus.Pending).ToString());
    }
}
