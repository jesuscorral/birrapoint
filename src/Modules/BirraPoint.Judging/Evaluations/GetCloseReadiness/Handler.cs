using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Errors;
using BirraPoint.Judging.Evaluations.Shared;
using BirraPoint.Judging.Persistence;
using BirraPoint.Judging.TastingOrder.Shared;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Evaluations.GetCloseReadiness;

internal sealed class Handler(
    JudgingDbContext dbContext, IJudgeDirectory judgeDirectory, JudgeTableAccess judgeTableAccess, TableCloseFactsLoader factsLoader)
    : IRequestHandler<Request, Response?>
{
    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        var judges = await judgeDirectory.GetSignedInJudgesAsync(cancellationToken);
        if (await judgeTableAccess.FindActiveMembershipAsync(judges, request.TableId, cancellationToken) is null)
        {
            return null;
        }

        var table = await dbContext.TastingTables.AsNoTracking().SingleAsync(t => t.Id == request.TableId, cancellationToken);
        var facts = await factsLoader.LoadAsync(request.TableId, cancellationToken);

        var reasons = table.CloseBlockers(facts)
            .Select(blocker => new Reason(CodeOf(blocker.Error), blocker.BlindCodes))
            .ToList();
        return new Response(reasons.Count == 0, reasons);
    }

    private static string CodeOf(JudgingError error)
    {
        var urn = JudgingErrorCatalog.Entries[error].Urn;
        return urn[(urn.LastIndexOf(':') + 1)..];
    }
}
