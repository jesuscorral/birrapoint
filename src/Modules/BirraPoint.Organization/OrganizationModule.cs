using BirraPoint.Common.Messaging;
using BirraPoint.Common.Modules;
using BirraPoint.Common.Persistence;
using BirraPoint.Contracts.Organization;
using BirraPoint.Contracts.Organization.IntegrationEvents;
using BirraPoint.Organization.Entries.Jobs;
using BirraPoint.Organization.Entries.Shared;
using BirraPoint.Organization.EntryPayments.Jobs;
using BirraPoint.Organization.EntryPayments.Shared;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.Identity;
using BirraPoint.Organization.Integration;
using BirraPoint.Organization.JudgeApplications.Jobs;
using BirraPoint.Organization.Judges.Jobs;
using BirraPoint.Organization.PaymentAccounts.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.ProblemDetails;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Organization;

/// <summary>The Organization module: the roles of the sign-up paths, the competitions wizard and lifecycle, beer-entry and judge-roster import, judge
/// applications, registration and invitations, plus the module's public contract implementations and integration events.</summary>
public sealed class OrganizationModule : IModule
{
    /// <summary>Registers the module's public contract implementations (scoped: they use the module's scoped context).</summary>
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddProblemDetailsMapping(map => map.Map<OrganizationException>(OrganizationException.ToProblem));
        services.AddBirraPointDbContext<OrganizationDbContext>();
        services.AddScoped<IJudgeResolver, JudgeResolver>();
        services.AddScoped<IOrganizerResolver, OrganizerResolver>();
        services.AddScoped<IConflictOfInterestChecker, ConflictOfInterestChecker>();
        services.AddScoped<IJudgeDirectory, JudgeDirectory>();
        services.AddScoped<ICompetitionAccess, CompetitionAccess>();
        services.AddScoped<IEntryDirectory, EntryDirectory>();
        services.AddScoped<IResultRecipients, ResultRecipients>();
        services.AddScoped<BosFlagRecalculator>();
        services.AddScoped<StripeStatusUpdater>();
        services.AddScoped<CheckoutOpener>();
        services.AddScoped<PaymentSettler>();
        services.AddBirraPointConsumer<SendApplicationDecisionConsumer>();

        // SendInvitation is queued only by the explicit "Notify judges" action and a resend; account provisioning is
        // requested eagerly by RegisterJudges and ConsolidateJudgeImport (R-20/US14, FR-140).
        services.AddBirraPointConsumer<SendInvitationConsumer>();
        services.AddBirraPointConsumer<ProvisionJudgeAccountConsumer>();
        services.AddBirraPointConsumer<SendEntryConfirmationConsumer>();
        services.AddBirraPointConsumer<ExpireEntryPaymentConsumer>();
        services.AddBirraPointConsumer<SendRefundNoticeConsumer>();
        services.AddBirraPointConsumer<RecalculateBosFlagsOnJudgeOwnershipChange>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        Accounts.Setup.MapEndpoints(endpoints);
        Competitions.Setup.MapEndpoints(endpoints);
        Entries.Setup.MapEndpoints(endpoints);
        EntryPayments.Setup.MapEndpoints(endpoints);
        Import.Setup.MapEndpoints(endpoints);
        JudgeApplications.Setup.MapEndpoints(endpoints);
        Judges.Setup.MapEndpoints(endpoints);
        PaymentAccounts.Setup.MapEndpoints(endpoints);
        PaymentNotifications.Setup.MapEndpoints(endpoints);
        PublicCompetitions.Setup.MapEndpoints(endpoints);
    }
}
