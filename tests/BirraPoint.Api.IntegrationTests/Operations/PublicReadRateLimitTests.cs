using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.TestHost;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace BirraPoint.Api.IntegrationTests.Operations;

/// <summary>The per-client limit on the anonymous reads and the client address behind the proxies (FR-192).</summary>
public sealed class PublicReadRateLimitTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const int PermitLimit = 3;

    // The two proxies a visitor's address is followed by in X-Forwarded-For; the third is the connecting peer.
    private const string Proxies = "100.64.0.1, 10.0.0.2";

    [Fact]
    public async Task AClientOverTheLimitGets429WithRetryAfter()
    {
        using var client = ClientFor(clientIpHops: 3);
        var forwardedFor = $"203.0.113.10, {Proxies}";
        await ExhaustAsync(client, forwardedFor);

        using var rejected = await ListAsync(client, forwardedFor);

        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.True(rejected.Headers.RetryAfter?.Delta > TimeSpan.Zero, "A Retry-After in seconds is required.");
        var problem = await rejected.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("urn:birrapoint:rate-limited", problem.GetProperty("type").GetString());
    }

    [Fact]
    public async Task VisitorsBehindTheSameProxiesHaveSeparateQuotas()
    {
        using var client = ClientFor(clientIpHops: 3);
        await ExhaustAsync(client, $"203.0.113.20, {Proxies}");

        using var other = await ListAsync(client, $"203.0.113.21, {Proxies}");

        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
    }

    [Fact]
    public async Task AForgedForwardedForDoesNotResetTheQuota()
    {
        using var client = ClientFor(clientIpHops: 3);
        await ExhaustAsync(client, $"203.0.113.30, {Proxies}");

        using var forged = await ListAsync(client, $"198.51.100.99, 203.0.113.30, {Proxies}");

        Assert.Equal(HttpStatusCode.TooManyRequests, forged.StatusCode);
    }

    [Fact]
    public async Task WithTheDefaultSingleHopOnlyTheRightmostAddressCounts()
    {
        using var client = ClientFor(clientIpHops: null);
        await ExhaustAsync(client, "198.51.100.1, 203.0.113.40");

        using var forged = await ListAsync(client, "198.51.100.2, 203.0.113.40");
        using var other = await ListAsync(client, "203.0.113.41");

        Assert.Equal(HttpStatusCode.TooManyRequests, forged.StatusCode);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
    }

    [Fact]
    public async Task IPv6AddressesOfTheSame64PrefixShareAQuota()
    {
        using var client = ClientFor(clientIpHops: 3);
        await ExhaustAsync(client, $"2001:db8:1:1::1, {Proxies}");

        using var samePrefix = await ListAsync(client, $"2001:db8:1:1:ffff::2, {Proxies}");
        using var otherPrefix = await ListAsync(client, $"2001:db8:1:2::1, {Proxies}");

        Assert.Equal(HttpStatusCode.TooManyRequests, samePrefix.StatusCode);
        Assert.Equal(HttpStatusCode.OK, otherPrefix.StatusCode);
    }

    private HttpClient ClientFor(int? clientIpHops) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimiting:PublicRead:PermitLimit", $"{PermitLimit}");
            builder.UseSetting("RateLimiting:PublicRead:WindowSeconds", "600");
            if (clientIpHops is not null)
            {
                builder.UseSetting("ForwardedHeaders:ClientIpHops", $"{clientIpHops}");
            }

            builder.ConfigureTestServices(services => services.AddSingleton<IStartupFilter>(new ProxyPeerStartupFilter()));
        }).CreateClient();

    private static async Task ExhaustAsync(HttpClient client, string forwardedFor)
    {
        for (var i = 0; i < PermitLimit; i++)
        {
            using var response = await ListAsync(client, forwardedFor);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    private static async Task<HttpResponseMessage> ListAsync(HttpClient client, string forwardedFor)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/public/competitions");
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>The test server has no connection address; this gives every request the last proxy's one.</summary>
    private sealed class ProxyPeerStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, pipeline) =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.3");
                return pipeline(context);
            });
            next(app);
        };
    }
}
