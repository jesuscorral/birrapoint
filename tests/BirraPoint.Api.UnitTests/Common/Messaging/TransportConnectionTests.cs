using BirraPoint.Common.Messaging;
using MassTransit;
using MassTransit.SqlTransport.PostgreSql;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace BirraPoint.Api.UnitTests.Common.Messaging;

/// <summary>The transport connects with the application's own credentials and prefers the direct endpoint, because
/// LISTEN/NOTIFY cannot go through a pooler (R-108-3, R-108-4).</summary>
public sealed class TransportConnectionTests
{
    private const string Pooled = "Host=pooled.example;Port=5432;Database=app;Username=u1;Password=p1";
    private const string Direct = "Host=direct.example;Port=5433;Database=app;Username=u2;Password=p2";

    private static SqlTransportOptions Configure(Dictionary<string, string?> values)
    {
        var options = new SqlTransportOptions();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        MessagingServiceCollectionExtensions.ConfigureTransportConnection(options, configuration);
        return options;
    }

    [Fact]
    public void DirectConnectionStringWinsWhenSet()
    {
        var options = Configure(new() { ["ConnectionStrings:db"] = Pooled, ["ConnectionStrings:dbDirect"] = Direct });

        Assert.Equal("direct.example", options.Host);
        Assert.Equal(5433, options.Port);
        Assert.Equal("u2", options.Username);
        Assert.Equal("p2", options.AdminPassword);
        Assert.Equal("transport", options.Schema);
    }

    [Fact]
    public void FallsBackToTheDbConnectionStringWhenNoDirectOneIsSet()
    {
        var options = Configure(new() { ["ConnectionStrings:db"] = Pooled });

        Assert.Equal("pooled.example", options.Host);
        Assert.Equal("u1", options.Username);
        Assert.Equal("p1", options.Password);
    }

    [Fact]
    public void KeepsEveryOtherConnectionStringKeyTheLibraryBuildsItsConnectionFrom()
    {
        var options = Configure(new() { ["ConnectionStrings:dbDirect"] = Direct + ";SSL Mode=VerifyFull;Timeout=7" });

        var builder = PostgresSqlTransportConnection.CreateBuilder(options);

        Assert.Equal(SslMode.VerifyFull, builder.SslMode);
        Assert.Equal(7, builder.Timeout);
    }

    [Fact]
    public void ThrowsWhenNeitherIsConfigured() =>
        Assert.Throws<InvalidOperationException>(() => Configure([]));
}
