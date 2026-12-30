using BirraPoint.Organization.Accounts.Shared;
using BuildingBlocks.Identity;
using MediatR;

namespace BirraPoint.Organization.Accounts.PreviewErasure;

internal sealed class Handler(ICurrentUser currentUser, ErasureScope scope) : IRequestHandler<Request, Response>
{
    public async Task<Response> Handle(Request request, CancellationToken cancellationToken)
    {
        var participations = await scope.ReadAsync(currentUser.Sub, cancellationToken);
        var leaving = participations.Where(p => p.CanLeave && p.Counts).ToList();
        return new Response(
            await scope.KeepsAccountAsync(currentUser.Sub, currentUser.Roles, cancellationToken),
            await scope.BlockedByAsync(participations, cancellationToken),
            [.. leaving.Select(p => new Withdrawal(p.CompetitionId, p.Name, p.IsJudge || p.HasApplied, p.LiveBeers))],
            leaving.Sum(p => p.PaidBeers));
    }
}
