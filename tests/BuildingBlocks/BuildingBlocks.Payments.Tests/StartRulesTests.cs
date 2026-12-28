using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BuildingBlocks.Payments.Tests;

/// <summary>Which settings let a host start, what runs without keys, and what is never written out (FR-210 to FR-212).</summary>
public sealed class StartRulesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ServiceProvider Build(
        bool production, string? provider = null, string? secretKey = null, string? webhookSecret = null, ILoggerProvider? logs = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Payments:Provider"] = provider,
                ["Stripe:SecretKey"] = secretKey,
                ["Stripe:WebhookSecret"] = webhookSecret,
            })
            .Build();
        var services = new ServiceCollection();
        if (logs is not null)
        {
            services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
        }

        return services.AddPayments(configuration, production).BuildServiceProvider();
    }

    // What the host does with ValidateOnStart when it starts.
    private static void Start(ServiceProvider provider) => provider.GetRequiredService<IStartupValidator>().Validate();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithoutKeysTheHostStartsAndOnlyUsingPaymentsFails(bool production)
    {
        using var provider = Build(production, secretKey: "", webhookSecret: " ");
        Start(provider);
        var gateway = provider.GetRequiredService<IPaymentGateway>();

        var errors = new[]
        {
            await Assert.ThrowsAsync<PaymentException>(() => gateway.CreateConnectedAccountAsync(new ConnectedAccountRequest(), Token)),
            await Assert.ThrowsAsync<PaymentException>(() => gateway.CreateCheckoutAsync(TestData.Checkout(), Token)),
            await Assert.ThrowsAsync<PaymentException>(() => gateway.ExpireCheckoutAsync("acct_1", "cs_1", Token)),
            await Assert.ThrowsAsync<PaymentException>(() => gateway.GetCheckoutStateAsync("acct_1", "cs_1", Token)),
            Assert.Throws<PaymentException>(() => gateway.ReadWebhook("{}"u8.ToArray(), "t=1,v1=a")),
        };

        Assert.All(errors, error => Assert.Equal(PaymentError.NotConfigured, error.Error));
        Assert.Null(provider.GetService<IPaymentSimulator>());
    }

    [Theory]
    [InlineData(false, "sk_test_secret", "whsec_x")]
    [InlineData(true, "sk_live_secret", "whsec_x")]
    [InlineData(true, "rk_live_secret", "whsec_x")]
    public void TheRightKeysForThePlaceUseStripe(bool production, string secretKey, string webhookSecret)
    {
        using var provider = Build(production, secretKey: secretKey, webhookSecret: webhookSecret);
        Start(provider);

        Assert.IsType<StripePaymentGateway>(provider.GetRequiredService<IPaymentGateway>());
    }

    [Theory]
    [InlineData(false, null, "sk_test_secret", null, "Stripe:WebhookSecret")]
    [InlineData(false, null, null, "whsec_secret", "Stripe:SecretKey")]
    [InlineData(false, null, "sk_live_secret", "whsec_secret", "Stripe:SecretKey")]
    [InlineData(false, null, "rk_live_secret", "whsec_secret", "Stripe:SecretKey")]
    [InlineData(true, null, "sk_test_secret", "whsec_secret", "Stripe:SecretKey")]
    [InlineData(true, null, "rk_test_secret", "whsec_secret", "Stripe:SecretKey")]
    [InlineData(true, "Simulated", null, null, "Payments:Provider")]
    [InlineData(false, "Simulated", "sk_live_secret", null, "Stripe:SecretKey")]
    [InlineData(false, "Paypal_secret", null, null, "Payments:Provider")]
    [InlineData(false, null, "pk_test_secret", "whsec_secret", "Stripe:SecretKey")]
    [InlineData(true, null, "pk_live_secret", "whsec_secret", "Stripe:SecretKey")]
    [InlineData(false, null, "whsec_secret", "sk_test_secret", "Stripe:SecretKey")]
    [InlineData(false, null, "sk_test_secret", "sk_test_secret", "Stripe:WebhookSecret")]
    public void WrongSettingsStopTheStartNamingTheSettingAndNotItsValue(
        bool production, string? paymentProvider, string? secretKey, string? webhookSecret, string setting)
    {
        using var logs = new CapturingLoggerProvider();
        using var provider = Build(production, paymentProvider, secretKey, webhookSecret, logs);

        var exception = Assert.Throws<OptionsValidationException>(() => Start(provider));

        Assert.Contains(setting, exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("_secret", exception.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(logs.Messages, message => message.Contains("_secret", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheSimulatedProviderWorksOutsideProductionAndLogsNothingSensitive()
    {
        using var logs = new CapturingLoggerProvider();
        using var provider = Build(production: false, provider: "simulated", webhookSecret: TestData.WebhookSecret, logs: logs);
        Start(provider);
        var gateway = provider.GetRequiredService<IPaymentGateway>();
        var simulator = provider.GetRequiredService<IPaymentSimulator>();
        var account = await gateway.CreateConnectedAccountAsync(new ConnectedAccountRequest(), Token);
        await gateway.CreateOnboardingLinkAsync(
            new OnboardingLinkRequest(account.Id, new Uri("https://a.example/r"), new Uri("https://a.example/b")), Token);
        var session = await gateway.CreateCheckoutAsync(TestData.Checkout(account.Id), Token);
        var signed = simulator.NotifyCheckoutCompleted(session.Id);

        gateway.ReadWebhook(signed.Payload, signed.SignatureHeader);
        Assert.Throws<PaymentException>(() => gateway.ReadWebhook(signed.Payload, "t=1,v1=bad"));

        Assert.DoesNotContain(logs.Messages, message =>
            message.Contains(TestData.WebhookSecret, StringComparison.Ordinal)
            || message.Contains(signed.SignatureHeader, StringComparison.Ordinal)
            || message.Contains(session.Id, StringComparison.Ordinal));
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider, ILogger
    {
        public List<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add($"{formatter(state, exception)} {exception}");

        public void Dispose()
        {
        }
    }
}
