using BuildingBlocks.Payments;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.TestHost;

/// <summary>The simulated provider, which a test can make fail, lose an answer or answer late.</summary>
internal sealed class FaultyPaymentGateway(IPaymentGateway inner) : IPaymentGateway, IPaymentSimulator
{
    private readonly IPaymentSimulator _simulator = (IPaymentSimulator)inner;

    /// <summary>Every call fails with this error while set.</summary>
    public PaymentError? Fault { get; set; }

    /// <summary>The next account is created but its answer never arrives.</summary>
    public bool LoseNextAccountAnswer { get; set; }

    /// <summary>Runs after a status was read and before it is returned.</summary>
    public Func<Task>? OnStatusRead { get; set; }

    public List<ConnectedAccountRequest> AccountRequests { get; } = [];

    public List<OnboardingLinkRequest> LinkRequests { get; } = [];

    /// <summary>Runs when a payment page is asked for, before it is created.</summary>
    public Func<CheckoutRequest, Task>? OnCheckoutRequested { get; set; }

    public List<CheckoutRequest> CheckoutRequests { get; } = [];

    /// <summary>Runs with the id of a payment page once it is closed, before the answer returns.</summary>
    public Func<string, Task>? OnCheckoutClosed { get; set; }

    public static void Wrap(IServiceCollection services)
    {
        var original = services.Single(d => d.ServiceType == typeof(IPaymentGateway)).ImplementationFactory!;
        services.AddSingleton<IPaymentGateway>(provider => new FaultyPaymentGateway((IPaymentGateway)original(provider)));
    }

    public static FaultyPaymentGateway Of(ApiFactory factory) =>
        (FaultyPaymentGateway)factory.Services.GetRequiredService<IPaymentGateway>();

    public async Task<ConnectedAccount> CreateConnectedAccountAsync(ConnectedAccountRequest request, CancellationToken cancellationToken = default)
    {
        Check();
        lock (AccountRequests)
        {
            AccountRequests.Add(request);
        }

        var account = await inner.CreateConnectedAccountAsync(request, cancellationToken);
        if (LoseNextAccountAnswer)
        {
            LoseNextAccountAnswer = false;
            throw new PaymentException(PaymentError.ProviderUnavailable, "The answer was lost.");
        }

        return account;
    }

    public Task<OnboardingLink> CreateOnboardingLinkAsync(OnboardingLinkRequest request, CancellationToken cancellationToken = default)
    {
        Check();
        lock (LinkRequests)
        {
            LinkRequests.Add(request);
        }

        return inner.CreateOnboardingLinkAsync(request, cancellationToken);
    }

    public async Task<ConnectedAccountStatus> GetAccountStatusAsync(string connectedAccountId, CancellationToken cancellationToken = default)
    {
        Check();
        var status = await inner.GetAccountStatusAsync(connectedAccountId, cancellationToken);
        if (OnStatusRead is { } hook)
        {
            await hook();
        }

        return status;
    }

    public async Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken = default)
    {
        Check();
        lock (CheckoutRequests)
        {
            CheckoutRequests.Add(request);
        }

        if (OnCheckoutRequested is { } hook)
        {
            await hook(request);
        }

        return await inner.CreateCheckoutAsync(request, cancellationToken);
    }

    public async Task ExpireCheckoutAsync(string connectedAccountId, string checkoutId, CancellationToken cancellationToken = default)
    {
        Check();
        await inner.ExpireCheckoutAsync(connectedAccountId, checkoutId, cancellationToken);
        if (OnCheckoutClosed is { } hook)
        {
            await hook(checkoutId);
        }
    }

    public Task<CheckoutState> GetCheckoutStateAsync(string connectedAccountId, string checkoutId, CancellationToken cancellationToken = default)
    {
        Check();
        return inner.GetCheckoutStateAsync(connectedAccountId, checkoutId, cancellationToken);
    }

    public PaymentNotification ReadWebhook(ReadOnlyMemory<byte> payload, string? signatureHeader) =>
        inner.ReadWebhook(payload, signatureHeader);

    public SignedNotification NotifyCheckoutCompleted(string checkoutId) => _simulator.NotifyCheckoutCompleted(checkoutId);

    public SignedNotification NotifyCheckoutExpired(string checkoutId) => _simulator.NotifyCheckoutExpired(checkoutId);

    public void SetAccountStatus(string connectedAccountId, bool chargesEnabled, bool detailsSubmitted) =>
        _simulator.SetAccountStatus(connectedAccountId, chargesEnabled, detailsSubmitted);

    public SignedNotification NotifyAccountUpdated(string connectedAccountId) => _simulator.NotifyAccountUpdated(connectedAccountId);

    private void Check()
    {
        if (Fault is { } error)
        {
            throw new PaymentException(error, "Made to fail by the test.");
        }
    }
}
