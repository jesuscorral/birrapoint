using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.Identity;
using BirraPoint.Organization.PaymentAccounts.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Audit;
using BuildingBlocks.Identity;
using BuildingBlocks.Payments;
using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace BirraPoint.Organization.PaymentAccounts.Connect;

internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, IOrganizerResolver organizerResolver, IPaymentGateway gateway,
    IAuditWriter auditWriter, IConfiguration configuration, ILogger<Handler> logger)
    : IRequestHandler<Request, Response>
{
    public async Task<Response> Handle(Request request, CancellationToken cancellationToken)
    {
        // The record goes to the verified owner of its email, who would receive this account with it (FR-280).
        if (!currentUser.EmailVerified)
        {
            throw new OrganizationException(OrganizationError.EmailNotVerified, "Verify your email to connect a Stripe account.");
        }

        var organizer = await organizerResolver.ResolveOrCreateAsync(
            currentUser.Sub, currentUser.Email, currentUser.EmailVerified, currentUser.GivenName, currentUser.FamilyName, cancellationToken);
        try
        {
            // Once set, the account never changes: only its creation needs the lock.
            var accountId = organizer.StripeAccountId ?? await CreateAccountAsync(organizer.Id, cancellationToken);
            var link = await gateway.CreateOnboardingLinkAsync(
                new OnboardingLinkRequest(accountId, RefreshUrl: PageUrl("expired"), ReturnUrl: PageUrl("return")), cancellationToken);
            return new Response(link.Url);
        }
        catch (PaymentException exception)
        {
            throw logger.Report(exception);
        }
    }

    private async Task<string> CreateAccountAsync(Guid organizerId, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var organizer = await dbContext.LockOrganizerAsync(organizerId, cancellationToken);
        if (organizer.StripeAccountId is { } existing)
        {
            return existing;
        }

        // FR-278, FR-288: full Dashboard, Stripe collects its fees from the organizer and answers for negative balances.
        // The key makes an attempt whose answer was lost end with the same account.
        var account = await gateway.CreateConnectedAccountAsync(
            new ConnectedAccountRequest(
                Country: "ES", Email: organizer.Email, Dashboard: "full", FeesCollector: "stripe", LossesCollector: "stripe",
                CardPayments: true, IdempotencyKey: $"organizer-account-{organizer.Id:N}"),
            cancellationToken);

        organizer.ConnectStripeAccount(account.Id);
        auditWriter.Record("StripeAccountConnected", nameof(Organizer), organizer.Id.ToString());
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return account.Id;
    }

    /// <summary>Fixed by configuration, never taken from the request (FR-279).</summary>
    private Uri PageUrl(string outcome)
    {
        var baseUrl = configuration["Frontend:BaseUrl"] ?? throw new InvalidOperationException("Frontend:BaseUrl is not configured.");
        return new Uri($"{baseUrl.TrimEnd('/')}/organizer/payments?stripe={outcome}");
    }
}
