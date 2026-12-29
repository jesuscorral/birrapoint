using BirraPoint.Organization.Entries.Shared;
using MediatR;

namespace BirraPoint.Organization.Entries.ListRegistrations;

internal sealed class Handler(CompetitionRegistrations competitionRegistrations, TimeProvider timeProvider)
    : IRequestHandler<Request, IReadOnlyList<Response>?>
{
    public async Task<IReadOnlyList<Response>?> Handle(Request request, CancellationToken cancellationToken)
    {
        var registrations = await competitionRegistrations.ReadAsync(request.CompetitionId, cancellationToken);
        if (registrations is null)
        {
            return null;
        }

        var now = timeProvider.GetUtcNow();
        return
        [
            .. registrations.Select(r => new Response(
                r.Entry.Id,
                r.Entry.BlindCode,
                r.Brewer.Name,
                r.Brewer.Email,
                r.Entry.BeerName,
                r.CategoryName,
                r.Entry.StyleCode,
                r.StyleName,
                r.StatusAt(now),
                r.PaymentStatusAt(now))),
        ];
    }
}
