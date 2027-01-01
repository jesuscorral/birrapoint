using BirraPoint.Common.Messaging;
using BirraPoint.Common.Modules;
using BirraPoint.Common.Persistence;
using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Accounts.Jobs;
using BirraPoint.Organization.Accounts.Shared;
using BirraPoint.Organization.Entries.Jobs;
using BirraPoint.Organization.Entries.Shared;
using BirraPoint.Organization.EntryPayments.Jobs;
using BirraPoint.Organization.EntryPayments.Shared;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.Identity;
using BirraPoint.Organization.Integration;
using BirraPoint.Organization.JudgeApplications.Jobs;
using BirraPoint.Organization.PaymentAccounts.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.ProblemDetails;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Organization;

/// <summary>The Organization module: the roles of the sign-up paths, the competitions wizard and lifecycle, brewer
/// registration and judge applications, plus the module's public contract implementations and integration events.</summary>
public sealed class OrganizationModule : IModule
{
    /// <summary>Registers the module's public contract implementations (scoped: they use the module's scoped context).</summary>
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddProblemDetailsMapping(map => map.Map<OrganizationException>(OrganizationException.ToProblem));
        services.AddBirraPointDbContext<OrganizationDbContext>();
        services.AddScoped<IOrganizerResolver, OrganizerResolver>();
        services.AddScoped<IConflictOfInterestChecker, ConflictOfInterestChecker>();
        services.AddScoped<IJudgeDirectory, JudgeDirectory>();
        services.AddScoped<ICompetitionAccess, CompetitionAccess>();
        services.AddScoped<IEntryDirectory, EntryDirectory>();
        services.AddScoped<IResultRecipients, ResultRecipients>();
        services.AddScoped<BosFlagRecalculator>();
        services.AddScoped<StripeStatusUpdater>();
        services.AddScoped<CheckoutOpener>();
        services.AddScoped<CompetitionRegistrations>();
        services.AddScoped<PaymentSettler>();
        services.AddScoped<PaymentCanceller>();
        services.AddScoped<ErasureScope>();
        services.AddScoped<PersonEraser>();
        services.AddBirraPointConsumer<CloseErasedAccountConsumer>();
        services.AddBirraPointConsumer<SendApplicationDecisionConsumer>();
        services.AddBirraPointConsumer<SendEntryConfirmationConsumer>();
        services.AddBirraPointConsumer<ExpireEntryPaymentConsumer>();
        services.AddBirraPointConsumer<SendRefundNoticeConsumer>();
        services.AddDelayedMessage<CloseErasedAccount>();
        services.AddDelayedMessage<ExpireEntryPayment>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        Accounts.Setup.MapEndpoints(endpoints);
        Competitions.Setup.MapEndpoints(endpoints);
        Entries.Setup.MapEndpoints(endpoints);
        EntryPayments.Setup.MapEndpoints(endpoints);
        JudgeApplications.Setup.MapEndpoints(endpoints);
        Judges.Setup.MapEndpoints(endpoints);
        PaymentAccounts.Setup.MapEndpoints(endpoints);
        PaymentNotifications.Setup.MapEndpoints(endpoints);
        PublicCompetitions.Setup.MapEndpoints(endpoints);
    }
}
