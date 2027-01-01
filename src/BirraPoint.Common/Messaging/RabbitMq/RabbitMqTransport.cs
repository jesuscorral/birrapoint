using System.Net.Security;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace BirraPoint.Common.Messaging.RabbitMq;

/// <summary>The bus on RabbitMQ (ADR-0059): the same consumers, queue names, outbox, inbox and retries as on PostgreSQL.</summary>
internal static class RabbitMqTransport
{
    public static void AddServices(IServiceCollection services)
    {
        services.AddSingleton<BrokerRecovery>();
        services.AddHostedService(provider => provider.GetRequiredService<BrokerRecovery>());
        services.AddSendObserver(provider => provider.GetRequiredService<BrokerRecovery>());
        services.AddReceiveEndpointObserver(provider => provider.GetRequiredService<BrokerRecovery>());
    }

    /// <summary>Makes the one bus use RabbitMQ.</summary>
    /// <param name="configurator">The one bus.</param>
    /// <param name="address">Address of the broker.</param>
    /// <param name="messageTypes">Every message with a consumer.</param>
    public static void Use(IBusRegistrationConfigurator configurator, Uri address, IReadOnlyCollection<Type> messageTypes)
    {
        // Without the broker the application still serves and saves, so it stays ready to receive traffic (FR-397).
        configurator.ConfigureHealthCheckOptions(health => health.MinimalFailureStatus = HealthStatus.Degraded);
        configurator.UsingRabbitMq((context, bus) =>
        {
            bus.Host(address, "birrapoint", host =>
            {
                if (string.Equals(address.Scheme, "amqps", StringComparison.Ordinal))
                {
                    host.UseSsl(CheckCertificate);
                }
            });
            foreach (var messageType in messageTypes)
            {
                // The library takes an internal type for a temporary one, whose exchange a restart of the broker deletes.
                bus.Publish(messageType, exchange =>
                {
                    exchange.Durable = true;
                    exchange.AutoDelete = false;
                });
            }

            // What the outbox staged for the PostgreSQL transport is plain JSON; this lets it leave through the broker after a change.
            bus.UseRawJsonDeserializer(RawSerializerOptions.AddTransportHeaders | RawSerializerOptions.CopyHeaders);
            bus.ConfigureSend(send => send.UseFilter(new MandatoryDelayFilter()));
            bus.ConfigureEndpoints(context);
        });
    }

    /// <summary>The library accepts a certificate of an unknown authority unless told otherwise (FR-404).</summary>
    internal static void CheckCertificate(IRabbitMqSslConfigurator ssl) =>
        ssl.EnforcePolicyErrors(
            SslPolicyErrors.RemoteCertificateChainErrors | SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateNotAvailable);
}
