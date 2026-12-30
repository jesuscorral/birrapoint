using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.EmailSender;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BirraPoint.Organization.Entries.Jobs;

/// <summary>
/// Sends one registration's confirmation (FR-244). Redeliveries are absorbed by the consumer inbox. There is no status to
/// keep: a failing SMTP server is retried by the bus and then leaves the message in the error queue, and the registration
/// stands either way.
/// </summary>
internal sealed class SendEntryConfirmationConsumer(
    OrganizationDbContext dbContext, IEmailSender emailSender, IConfiguration configuration)
    : IConsumer<SendEntryConfirmation>
{
    public async Task Consume(ConsumeContext<SendEntryConfirmation> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var cancellationToken = context.CancellationToken;
        var participantId = context.Message.ParticipantId;
        var submissionId = context.Message.SubmissionId;

        var recipient = await dbContext.Participants
            .AsNoTracking()
            .Where(p => p.Id == participantId && !p.KeycloakUserId.StartsWith(ErasedIdentity.AccountPrefix))
            .Join(dbContext.Competitions, p => p.CompetitionId, c => c.Id, (p, c) => new { p.Name, p.Email, Competition = c.Name })
            .SingleOrDefaultAsync(cancellationToken);
        var beers = await dbContext.BeerEntries
            .AsNoTracking()
            .Where(e => e.ParticipantId == participantId && e.SubmissionId == submissionId
                && e.Status == BeerEntryStatus.Registered)
            .OrderBy(e => e.Id)
            .Select(e => new { e.BeerName, e.StyleCode })
            .ToListAsync(cancellationToken);

        // The competition, the entries or the person were removed since: nothing left to confirm.
        if (recipient is null || beers.Count == 0)
        {
            return;
        }

        var baseUrl = configuration["Frontend:BaseUrl"] ?? throw new InvalidOperationException("Frontend:BaseUrl is not configured.");
        var (subject, body) = EntryConfirmationEmail.Build(
            recipient.Competition, recipient.Name, beers.Select(beer => (beer.BeerName ?? "Sin nombre", beer.StyleCode)),
            $"{baseUrl.TrimEnd('/')}/brewer/entries");
        await emailSender.SendAsync(recipient.Email, subject, body, cancellationToken);
    }
}
