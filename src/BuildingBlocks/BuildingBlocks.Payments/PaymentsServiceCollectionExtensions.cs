using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace BuildingBlocks.Payments;

/// <summary>Registers the <see cref="IPaymentGateway"/>.</summary>
public static class PaymentsServiceCollectionExtensions
{
    /// <summary>The longest one attempt against the provider can take.</summary>
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Reads <see cref="PaymentsOptions"/> from <paramref name="configuration"/> (the root) and registers the gateway they
    /// select; without keys, one whose calls fail with <see cref="PaymentError.NotConfigured"/>. Wrong settings stop the
    /// host at start. <paramref name="isProduction"/> refuses the simulated provider and test keys; elsewhere live keys are
    /// refused. <see cref="IPaymentSimulator"/> resolves only with the simulated provider.
    /// </summary>
    public static IServiceCollection AddPayments(this IServiceCollection services, IConfiguration configuration, bool isProduction)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IValidateOptions<PaymentsOptions>>(new PaymentsOptionsValidator(isProduction));
        services.AddOptions<PaymentsOptions>()
            .Configure(options =>
            {
                options.Provider = configuration["Payments:Provider"];
                options.SecretKey = configuration["Stripe:SecretKey"];
                options.WebhookSecret = configuration["Stripe:WebhookSecret"];
            })
            .ValidateOnStart();
        services.TryAddSingleton(Create);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, PaymentsModeLog>());
        // Null unless the simulated provider is in use.
        services.TryAddSingleton<IPaymentSimulator>(provider => (provider.GetRequiredService<IPaymentGateway>() as IPaymentSimulator)!);
        return services;
    }

    private static IPaymentGateway Create(IServiceProvider provider)
    {
        var options = provider.GetRequiredService<IOptions<PaymentsOptions>>().Value;
        var time = provider.GetRequiredService<TimeProvider>();
        var mode = PaymentsModes.Of(options);
        if (mode == PaymentsMode.Simulated)
        {
            var secret = string.IsNullOrWhiteSpace(options.WebhookSecret) ? SimulatedPaymentGateway.DefaultWebhookSecret : options.WebhookSecret;
            return new SimulatedPaymentGateway(secret, time);
        }

        if (mode == PaymentsMode.Disabled)
        {
            return new DisabledPaymentGateway();
        }

        // Its own client, so that no host-wide resilience handler adds retries on top of the provider's.
#pragma warning disable CA2000 // Lives as long as the singleton gateway, which disposes the client and its handler.
        var httpClient = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) })
        {
            Timeout = AttemptTimeout,
        };
#pragma warning restore CA2000
        return new StripePaymentGateway(options.SecretKey!.Trim(), options.WebhookSecret!.Trim(), httpClient, time);
    }
}
