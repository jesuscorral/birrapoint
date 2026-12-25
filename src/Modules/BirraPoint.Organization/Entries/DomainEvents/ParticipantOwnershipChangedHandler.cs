using BirraPoint.Common.Messaging;
using BirraPoint.Common.Persistence;
using BirraPoint.Contracts.Organization.IntegrationEvents;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Entries.DomainEvents;

/// <summary>Stages one integration event per judge the participant now belongs to, by account or address (FR-248).</summary>
internal sealed class ParticipantOwnershipChangedHandler(OrganizationDbContext dbContext, IOutboxPublisher integrationEvents)
    : INotificationHandler<ParticipantOwnershipChanged>
{
    public async Task Handle(ParticipantOwnershipChanged notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        var account = notification.KeycloakUserId;
        var email = LikePattern.Escape(notification.Email);
        var judgeIds = await dbContext.Judges
            .AsNoTracking()
            .Where(j => j.CompetitionId == notification.CompetitionId
                && ((account != null && j.KeycloakUserId == account)
                    || EF.Functions.ILike(j.Email, email, LikePattern.EscapeCharacter)))
            .Select(j => j.Id)
            .ToListAsync(cancellationToken);

        foreach (var judgeId in judgeIds)
        {
            await integrationEvents.PublishAsync(
                new JudgeOwnershipChanged(notification.CompetitionId, judgeId), cancellationToken);
        }
    }
}
