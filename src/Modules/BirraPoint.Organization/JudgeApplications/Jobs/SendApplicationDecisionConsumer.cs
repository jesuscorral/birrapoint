using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.EmailSender;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BirraPoint.Organization.JudgeApplications.Jobs;

/// <summary>
/// Sends one decision email (FR-222). Only the current decision is announced: a message whose stamp the application no
/// longer carries sends nothing. It writes nothing, so a failed send is simply retried by the bus and the decision
/// stands (ADR-0047).
/// </summary>
internal sealed class SendApplicationDecisionConsumer(
    OrganizationDbContext dbContext, IEmailSender emailSender, IConfiguration configuration)
    : IConsumer<SendApplicationDecision>
{
    public async Task Consume(ConsumeContext<SendApplicationDecision> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var cancellationToken = context.CancellationToken;
        var applicationId = context.Message.ApplicationId;

        var application = await dbContext.JudgeApplications
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == applicationId, cancellationToken);
        if (application?.DecidedAt != context.Message.DecidedAt || ErasedIdentity.Is(application.KeycloakUserId))
        {
            return;
        }

        var competitionName = await dbContext.Competitions
            .AsNoTracking()
            .Where(c => c.Id == application.CompetitionId)
            .Select(c => c.Name)
            .FirstAsync(cancellationToken);
        var baseUrl = configuration["Frontend:BaseUrl"] ?? throw new InvalidOperationException("Frontend:BaseUrl is not configured.");

        var (subject, body) = ApplicationDecisionEmails.Build(
            competitionName,
            application.Status == JudgeApplicationStatus.Accepted,
            $"{baseUrl.TrimEnd('/')}/judge/applications");

        await emailSender.SendAsync(application.Email, subject, body, cancellationToken);
    }
}
