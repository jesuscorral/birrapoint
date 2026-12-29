using BirraPoint.Organization.Entries.Shared;
using MediatR;

namespace BirraPoint.Organization.Entries.ExportRegistrations;

internal sealed class Handler(CompetitionRegistrations competitionRegistrations, TimeProvider timeProvider)
    : IRequestHandler<Request, byte[]?>
{
    public async Task<byte[]?> Handle(Request request, CancellationToken cancellationToken)
    {
        var registrations = await competitionRegistrations.ReadAsync(request.CompetitionId, cancellationToken);
        return registrations is null ? null : RegistrationsWorkbook.Write(registrations, timeProvider.GetUtcNow());
    }
}
