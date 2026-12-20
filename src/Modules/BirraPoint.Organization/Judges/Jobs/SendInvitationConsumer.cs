using BirraPoint.Common.Messaging;
using BirraPoint.Common.Persistence;
using BirraPoint.Common.Security;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.EmailSender;
using BuildingBlocks.Keycloak.Admin;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace BirraPoint.Organization.Judges.Jobs;

/// <summary>
/// Sends one judge's invitation email (FR-141). Runs only while the invitation's send is queued with the message's stamp, so a stale,
/// duplicate or superseded (resent) message sends nothing. Success is recorded in the consumer's own transaction, with its inbox row; a failed attempt is
/// recorded through <see cref="IIsolatedWriter"/> so it survives the rollback, then rethrown for the bus retry (ADR-0047).
/// </summary>
internal sealed class SendInvitationConsumer(
    OrganizationDbContext dbContext,
    IKeycloakAdminClient keycloakAdminClient,
    IEmailSender emailSender,
    IConfiguration configuration,
    IIsolatedWriter isolatedWriter,
    IOptions<MessagingOptions> messagingOptions)
    : IConsumer<SendInvitation>
{
    public async Task Consume(ConsumeContext<SendInvitation> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var cancellationToken = context.CancellationToken;
        var judgeId = context.Message.JudgeId;
        var queuedAt = context.Message.QueuedAt;

        var invitation = await dbContext.Invitations.FirstOrDefaultAsync(i => i.JudgeId == judgeId, cancellationToken);
        if (invitation?.SendQueuedAt != context.Message.QueuedAt)
        {
            return;
        }

        var judge = await dbContext.Judges.FirstAsync(j => j.Id == judgeId, cancellationToken);
        var competition = await dbContext.Competitions.FirstAsync(c => c.Id == judge.CompetitionId, cancellationToken);

        try
        {
            var temporaryPassword = await keycloakAdminClient.EnsureUserWithTemporaryPasswordAsync(judge.Email, BirraPointKeycloak.JudgeRole, cancellationToken);
            var loginUrl = configuration["Frontend:BaseUrl"] ?? throw new InvalidOperationException("Frontend:BaseUrl is not configured.");
            var (subject, body) = temporaryPassword is null
                ? InvitationEmails.BuildAlreadyActiveEmail(competition.Name, loginUrl)
                : InvitationEmails.BuildInvitationEmail(competition.Name, temporaryPassword, loginUrl);

            await emailSender.SendAsync(judge.Email, subject, body, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var attempt = BackgroundAttempt.From(context, messagingOptions.Value);
            await isolatedWriter.RunAsync(
                async (services, ct) =>
                {
                    var isolated = services.GetRequiredService<OrganizationDbContext>();
                    var failed = await isolated.Invitations.FirstAsync(i => i.JudgeId == judgeId, ct);
                    if (failed.SendQueuedAt != queuedAt)
                    {
                        return; // superseded by a resend while this attempt ran
                    }

                    failed.RecordFailedAttempt(ex.Message, attempt.IsFinal);
                    await isolated.SaveChangesAsync(ct);
                },
                CancellationToken.None);

            throw;
        }

        // Outside the try on purpose (ADR-0047): this save may already hold the invitation row lock in the consumer
        // transaction, and the isolated write above updates that same row on another connection, so it would wait on our
        // own lock. A failure here is not an email failure either: it propagates and the redelivery may send again (R-151-8).
        invitation.MarkSent(DateTimeOffset.UtcNow);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
