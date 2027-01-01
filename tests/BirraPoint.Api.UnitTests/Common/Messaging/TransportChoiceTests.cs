using System.Net.Security;
using BirraPoint.Common.Messaging;
using BirraPoint.Common.Messaging.RabbitMq;
using MassTransit;
using Microsoft.Extensions.Configuration;

namespace BirraPoint.Api.UnitTests.Common.Messaging;

/// <summary>Which transport the bus uses and what stops the start (FR-394, FR-404).</summary>
public sealed class TransportChoiceTests
{
    private const string Secret = "s3cret-value";

    private static TransportChoice Read(string? type, string? address, bool isProduction = false) =>
        TransportChoice.From(
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Messaging:Transport:Type"] = type,
                ["ConnectionStrings:rabbitmq"] = address,
            }).Build(),
            isProduction);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Postgres")]
    public void TheDatabaseIsTheDefault(string? type) => Assert.Null(Read(type, "amqp://ignored").RabbitMq);

    [Theory]
    [InlineData("RabbitMq")]
    [InlineData("rabbitmq")]
    public void RabbitMqTakesItsAddress(string type) =>
        Assert.Equal("broker.example", Read(type, $"amqps://user:{Secret}@broker.example/vh").RabbitMq!.Host);

    [Theory]
    [InlineData("Kafka", "amqp://h", "Kafka")]
    [InlineData("1", "amqp://h", "Postgres or RabbitMq")]
    [InlineData("RabbitMq", null, "ConnectionStrings:rabbitmq")]
    [InlineData("RabbitMq", " ", "ConnectionStrings:rabbitmq")]
    [InlineData("RabbitMq", "broker.example", "amqp")]
    [InlineData("RabbitMq", "https://user:s3cret-value@broker.example", "amqp")]
    public void AWrongSettingStopsTheStartSayingWhatIsWrong(string type, string? address, string expected)
    {
        var problem = Assert.Throws<InvalidOperationException>(() => Read(type, address));

        Assert.Contains(expected, problem.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ProductionOnlyAcceptsAnEncryptedConnection()
    {
        var problem = Assert.Throws<InvalidOperationException>(() => Read("RabbitMq", $"amqp://user:{Secret}@broker.example", isProduction: true));

        Assert.Contains("amqps", problem.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, problem.Message, StringComparison.Ordinal);
        Assert.NotNull(Read("RabbitMq", "amqps://broker.example", isProduction: true).RabbitMq);
    }

    [Fact]
    public void EveryProblemOfTheCertificateIsEnforced()
    {
        var ssl = new FakeSsl();
        RabbitMqTransport.CheckCertificate(ssl);

        Assert.Equal(SslPolicyErrors.None, ssl.Acceptable);
    }

    [Theory]
    [InlineData(0.001, "m_delay_short")]
    [InlineData(300, "m_delay_short")]
    [InlineData(301, "m_delay_long")]
    public void AMessageWaitsInTheQueueOfItsLength(double seconds, string queue) =>
        Assert.Equal(queue, DelayQueues.For("m", TimeSpan.FromSeconds(seconds)));

    private sealed class FakeSsl : IRabbitMqSslConfigurator
    {
        public SslPolicyErrors Acceptable { get; private set; } = SslPolicyErrors.RemoteCertificateChainErrors;

        public System.Security.Authentication.SslProtocols Protocol { get; set; }

        public string? ServerName { get; set; }

        public string? CertificatePath { get; set; }

        public string? CertificatePassphrase { get; set; }

        public System.Security.Cryptography.X509Certificates.X509Certificate? Certificate { get; set; }

        public bool UseCertificateAsAuthenticationIdentity { get; set; }

        public LocalCertificateSelectionCallback? CertificateSelectionCallback { get; set; }

        public RemoteCertificateValidationCallback? CertificateValidationCallback { get; set; }

        public void AllowPolicyErrors(SslPolicyErrors policyErrors) => Acceptable |= policyErrors;

        public void EnforcePolicyErrors(SslPolicyErrors policyErrors) => Acceptable &= ~policyErrors;
    }
}
