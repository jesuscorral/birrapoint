using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.TastingOrder.Shared;
using BirraPoint.Judging.TastingOrder.Shared.Dtos;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BirraPoint.Judging.TastingOrder.GetTableSamples;

internal sealed class Handler(IJudgeDirectory judgeDirectory, JudgeTableAccess judgeTableAccess, JudgeSampleProjector judgeSampleProjector)
    : IRequestHandler<Request, IReadOnlyList<JudgeSampleDto>?>
{
    public async Task<IReadOnlyList<JudgeSampleDto>?> Handle(Request request, CancellationToken cancellationToken)
    {
        var judges = await judgeDirectory.GetSignedInJudgesAsync(cancellationToken);
        var judgeId = await judgeTableAccess.FindActiveMembershipAsync(judges, request.TableId, cancellationToken);

        return judgeId is null
            ? null
            : await judgeSampleProjector.ProjectAsync(request.TableId, judgeId.Value, cancellationToken);
    }
}
