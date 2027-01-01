using BirraPoint.Common.Messaging.RabbitMq;
using BirraPoint.Common.Persistence;
using MassTransit;
using MassTransit.Configuration;
using MassTransit.EntityFrameworkCoreIntegration;
using MassTransit.SqlTransport;
using MassTransit.SqlTransport.PostgreSql;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace BirraPoint.Common.Messaging;

/// <summary>A consumer a module asked the one bus to host (see <see cref="MessagingServiceCollectionExtensions.AddBirraPointConsumer{TConsumer}"/>).</summary>
internal sealed record ConsumerRegistration(Type ConsumerType, Type? DefinitionType = null);

public static class MessagingServiceCollectionExtensions
{
    private const string TransportSchema = "transport";

    /// <summary>Lets a module declare a consumer from its <c>AddServices</c>; the host registers every declared
    /// consumer with the one bus when it calls <see cref="AddBirraPointMessaging"/>, which therefore runs after the
    /// module list. The consumer's own dependencies are the module's to register.</summary>
    public static IServiceCollection AddBirraPointConsumer<TConsumer>(this IServiceCollection services)
        where TConsumer : class, IConsumer
    {
        return Register(services, typeof(TConsumer), null);
    }

    /// <summary>Like <see cref="AddBirraPointConsumer{TConsumer}"/>, with a <see cref="ConsumerDefinition{TConsumer}"/> that
    /// configures the consumer's receive endpoint, for example to pin its queue name.</summary>
    public static IServiceCollection AddBirraPointConsumer<TConsumer, TDefinition>(this IServiceCollection services)
        where TConsumer : class, IConsumer
        where TDefinition : class, IConsumerDefinition<TConsumer>
    {
        return Register(services, typeof(TConsumer), typeof(TDefinition));
    }

    /// <summary>Lets a module publish a message with a delay (FR-410). Like the consumers, before <see cref="AddBirraPointMessaging"/>.</summary>
    public static IServiceCollection AddDelayedMessage<T>(this IServiceCollection services)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddSingleton(new DelayedMessageRegistration(typeof(T)));
    }

    private static IServiceCollection Register(IServiceCollection services, Type consumer, Type? definition)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(d => d.ServiceType == typeof(IOutboxPublisher)))
        {
            throw new InvalidOperationException(
                $"{consumer.Name} was added after {nameof(AddBirraPointMessaging)}; declare consumers before it.");
        }

        services.AddSingleton(new ConsumerRegistration(consumer, definition));
        return services;
    }

    /// <summary>
    /// Registers the one MassTransit bus of the application (ADR-0045, R-108-2..R-108-6): its transport (see
    /// <see cref="TransportChoice"/>, read now), which is RabbitMQ or the PostgreSQL SQL transport
    /// over <c>ConnectionStrings:dbDirect</c> or else <c>ConnectionStrings:db</c> (read when first needed, so test hosts can override
    /// it), the shared <see cref="MessagingDbContext"/> as bus outbox and consumer inbox, the retry policy and <see cref="IOutboxPublisher"/>. Call it after the modules registered their consumers.
    /// </summary>
    public static IServiceCollection AddBirraPointMessaging(this IServiceCollection services, IConfiguration configuration, bool isProduction = false)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<IValidateOptions<MessagingOptions>, MessagingOptionsValidator>();
        services.AddOptions<MessagingOptions>().Bind(configuration.GetSection(MessagingOptions.SectionName)).ValidateOnStart();

        services.AddBirraPointDbContext<MessagingDbContext>();
        services.TryAddScoped<IOutboxPublisher, OutboxPublisher>();

        services.AddOptions<MassTransitHostOptions>().Configure<IOptions<MessagingOptions>>(
            (host, messaging) => host.WaitUntilStarted = messaging.Value.WaitUntilStarted);

        var transport = TransportChoice.From(configuration, isProduction);
        services.AddSingleton(transport);
        services.AddSingleton<DelayedMessages>();
        if (transport.RabbitMq is null)
        {
            services.AddOptions<SqlTransportOptions>().Configure<IConfiguration>(ConfigureTransportConnection);
            services.TryAddTransient<ISqlTransportDatabaseMigrator, PostgresDatabaseMigrator>();
            services.AddHostedService<TransportInfrastructureHostedService>();
        }
        else
        {
            RabbitMqTransport.AddServices(services);
        }

        var consumers = services
            .Where(d => d.ServiceType == typeof(ConsumerRegistration))
            .Select(d => (ConsumerRegistration)d.ImplementationInstance!)
            .Select(r => (r.ConsumerType, r.DefinitionType))
            .ToList();
        services.AddSingleton(new MessagingTopology(transport, [.. consumers.Select(c => QueueOf(c.ConsumerType, c.DefinitionType))]));

        services.AddMassTransit(x =>
        {
            x.AddEntityFrameworkOutbox<MessagingDbContext>(o =>
            {
                // The library caches the lock statement per entity type in a static dictionary, which another outbox
                // context with the same entity types in the process (test hosts) would poison with its own schema.
                o.LockStatementProvider = new PostgresLockStatementProvider(enableSchemaCaching: false);
                o.UseBusOutbox();

                // The consumer outbox runs on the scope's shared connection: Read Committed like the slices, not the
                // library's Repeatable Read, which every module write in a consumer would otherwise inherit (R-108-3).
                o.IsolationLevel = System.Data.IsolationLevel.ReadCommitted;
            });

            foreach (var (consumer, definition) in consumers)
            {
                x.AddConsumer(consumer, definition);
            }

            x.AddConfigureEndpointsCallback((ctx, _, cfg) =>
            {
                var retry = ctx.GetRequiredService<IOptions<MessagingOptions>>().Value.Retry;

                // The final fault is logged once by the library (R-FAULT: queue, message id, message and consumer type,
                // never the body), after the last retry (FR-126).
                cfg.UseMessageRetry(r => r.Exponential(retry.RetryLimit, retry.MinInterval, retry.MaxInterval, retry.Delta));
                cfg.UseEntityFrameworkOutbox<MessagingDbContext>(ctx);
            });
            if (transport.RabbitMq is { } address)
            {
                RabbitMqTransport.Use(x, address, [.. consumers.SelectMany(c => MessagesOf(c.ConsumerType)).Distinct()]);
            }
            else
            {
                UsePostgres(x);
            }
        });

        // The library reads these when its services start, so the settings stay bindable late (test hosts override
        // configuration after Program ran). Registered after AddMassTransit: later configuration wins.
        services.AddOptions<OutboxDeliveryServiceOptions>().Configure<IOptions<MessagingOptions>>((delivery, messaging) =>
        {
            if (messaging.Value.Outbox.QueryDelay is { } delay)
            {
                delivery.QueryDelay = delay;
            }
        });
        services.AddOptions<InboxCleanupServiceOptions<MessagingDbContext>>().Configure<IOptions<MessagingOptions>>((cleanup, messaging) =>
        {
            cleanup.DuplicateDetectionWindow = messaging.Value.Inbox.DuplicateDetectionWindow;
            if (messaging.Value.Outbox.QueryDelay is { } delay)
            {
                cleanup.QueryDelay = delay;
            }
        });

        return services;
    }

    private static IEnumerable<Type> MessagesOf(Type consumer) =>
        consumer.GetInterfaces().Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IConsumer<>)).Select(i => i.GetGenericArguments()[0]);

    private static string QueueOf(Type consumer, Type? definition)
    {
        var type = definition ?? typeof(DefaultConsumerDefinition<>).MakeGenericType(consumer);
        return Activator.CreateInstance(type) is IConsumerDefinition instance
            ? instance.GetEndpointName(DefaultEndpointNameFormatter.Instance)
            : throw new InvalidOperationException($"{type.Name} is not a consumer definition.");
    }

    private static void UsePostgres(IBusRegistrationConfigurator x)
    {
        x.AddSqlConfigureEndpointsCallback((ctx, _, endpoint) =>
        {
            if (ctx.GetRequiredService<IOptions<MessagingOptions>>().Value.Transport.PollingInterval is { } polling)
            {
                endpoint.PollingInterval = polling;
            }
        });
        x.UsingPostgres((ctx, cfg) =>
        {
            var transport = ctx.GetRequiredService<IOptions<MessagingOptions>>().Value.Transport;
            if (transport.MaintenanceInterval is not null || transport.EffectiveQueueCleanupInterval is not null)
            {
                cfg.UsePostgres(ctx, host =>
                {
                    if (transport.MaintenanceInterval is { } maintenance)
                    {
                        host.MaintenanceInterval = maintenance;
                    }

                    if (transport.EffectiveQueueCleanupInterval is { } cleanup)
                    {
                        host.QueueCleanupInterval = cleanup;
                    }
                });
            }

            cfg.ConfigureEndpoints(ctx);
        });
    }

    /// <summary>Transport credentials are the application's own: parsed from the connection string, no extra secret
    /// (R-108-3). The direct (non-pooled) endpoint is preferred because <c>LISTEN</c> cannot go through a pooler (R-108-4).</summary>
    internal static void ConfigureTransportConnection(SqlTransportOptions options, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("dbDirect")
            ?? configuration.GetConnectionString("db")
            ?? throw new InvalidOperationException("ConnectionStrings:db is not configured.");
        var csb = new NpgsqlConnectionStringBuilder(connectionString);

        // The library builds its connection from this string first and applies the fields below on top, so passing
        // it whole keeps every other key (SSL Mode, Timeout, ...) the infrastructure set on it (R-108-3).
        options.ConnectionString = connectionString;
        options.Host = csb.Host;
        options.Port = csb.Port;
        options.Database = csb.Database;
        options.Schema = TransportSchema;
        options.Role = TransportSchema;
        options.Username = csb.Username;
        options.Password = csb.Password;
        options.AdminUsername = csb.Username;
        options.AdminPassword = csb.Password;
    }
}
