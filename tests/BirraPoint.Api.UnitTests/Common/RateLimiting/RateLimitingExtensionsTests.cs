using System.Security.Claims;
using System.Text.Json;
using BirraPoint.Common.Security;
using BirraPoint.Host.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace BirraPoint.Api.UnitTests.Common.RateLimiting;

/// <summary>
/// Drives the real rate-limiter middleware registered by <see cref="RateLimitingExtensions.ConfigureRateLimiting"/>
/// in-process (no host, no network): each request is a <see cref="DefaultHttpContext"/> carrying the
/// endpoint metadata that <c>RequireRateLimiting</c> would attach.
/// </summary>
public sealed class RateLimitingExtensionsTests
{
    private const int DefaultPermitLimit = 10;
    private const int DefaultWindowSeconds = 60;

    private static ServiceProvider BuildServices(Dictionary<string, string?>? settings = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings ?? []).Build());
        services.ConfigureRateLimiting();
        return services.BuildServiceProvider();
    }

    private static RequestDelegate BuildPipeline(IServiceProvider services)
    {
        var app = new ApplicationBuilder(services);
        app.UseRateLimiter();
        app.Run(context =>
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            return Task.CompletedTask;
        });
        return app.Build();
    }

    private static async Task<int> SendAsync(RequestDelegate pipeline, IServiceProvider services, string? sub, string? policy)
        => (await SendForContextAsync(pipeline, services, sub, policy)).Response.StatusCode;

    private static async Task<DefaultHttpContext> SendForContextAsync(
        RequestDelegate pipeline, IServiceProvider services, string? sub, string? policy)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.Response.Body = new MemoryStream();
        if (sub is not null)
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", sub)], "Test"));
        }

        var metadata = policy is null
            ? new EndpointMetadataCollection()
            : new EndpointMetadataCollection(new EnableRateLimitingAttribute(policy));
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, metadata, "test-endpoint"));

        await pipeline(context);
        return context;
    }

    [Fact]
    public void RejectedRequestsGet429()
    {
        using var services = BuildServices();

        var options = services.GetRequiredService<IOptions<RateLimiterOptions>>().Value;

        Assert.Equal(StatusCodes.Status429TooManyRequests, options.RejectionStatusCode);
    }

    [Fact]
    public async Task ConfiguredPermitLimitIsHonored()
    {
        await using var services = BuildServices(new() { ["RateLimiting:GrantRole:PermitLimit"] = "1" });
        var pipeline = BuildPipeline(services);

        Assert.Equal(StatusCodes.Status200OK,
            await SendAsync(pipeline, services, "account-a", Policies.GrantRoleRateLimit));
        Assert.Equal(StatusCodes.Status429TooManyRequests,
            await SendAsync(pipeline, services, "account-a", Policies.GrantRoleRateLimit));
    }

    [Fact]
    public async Task ConfiguredPermitLimitAboveDefaultAllowsMoreRequests()
    {
        await using var services = BuildServices(new() { ["RateLimiting:GrantRole:PermitLimit"] = "15" });
        var pipeline = BuildPipeline(services);

        for (var i = 0; i < 15; i++)
        {
            Assert.Equal(StatusCodes.Status200OK,
                await SendAsync(pipeline, services, "account-a", Policies.GrantRoleRateLimit));
        }
    }

    [Fact]
    public async Task RejectionIsAnRfc7807RateLimitedProblemWithRetryAfter()
    {
        await using var services = BuildServices(new() { ["RateLimiting:GrantRole:PermitLimit"] = "1" });
        var pipeline = BuildPipeline(services);
        await SendAsync(pipeline, services, "account-a", Policies.GrantRoleRateLimit);

        var rejected = await SendForContextAsync(pipeline, services, "account-a", Policies.GrantRoleRateLimit);

        Assert.Equal(StatusCodes.Status429TooManyRequests, rejected.Response.StatusCode);
        Assert.StartsWith("application/problem+json", rejected.Response.ContentType, StringComparison.Ordinal);
        Assert.True(int.TryParse(rejected.Response.Headers.RetryAfter.ToString(), out var retryAfter));
        Assert.InRange(retryAfter, 1, DefaultWindowSeconds);

        rejected.Response.Body.Position = 0;
        using var body = await JsonDocument.ParseAsync(rejected.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("urn:birrapoint:rate-limited", body.RootElement.GetProperty("type").GetString());
        Assert.Equal(StatusCodes.Status429TooManyRequests, body.RootElement.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task RequestsWithoutASubClaimShareNoBucketAndAreNotThrottled()
    {
        await using var services = BuildServices(new() { ["RateLimiting:GrantRole:PermitLimit"] = "1" });
        var pipeline = BuildPipeline(services);

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(StatusCodes.Status200OK,
                await SendAsync(pipeline, services, sub: null, Policies.GrantRoleRateLimit));
        }
    }

    [Fact]
    public async Task DefaultsAreTenRequestsPerMinuteWhenUnconfigured()
    {
        await using var services = BuildServices();

        var settings = services.GetRequiredService<IOptions<GrantRoleRateLimitOptions>>().Value;

        Assert.Equal(DefaultPermitLimit, settings.PermitLimit);
        Assert.Equal(DefaultWindowSeconds, settings.WindowSeconds);
    }

    [Fact]
    public async Task GrantRoleAllowsThePermitLimitThenRejectsTheNextRequestInTheSameWindow()
    {
        await using var services = BuildServices();
        var pipeline = BuildPipeline(services);

        var statuses = new List<int>();
        for (var i = 0; i < DefaultPermitLimit + 1; i++)
        {
            statuses.Add(await SendAsync(pipeline, services, "account-a", Policies.GrantRoleRateLimit));
        }

        Assert.All(statuses.Take(DefaultPermitLimit), s => Assert.Equal(StatusCodes.Status200OK, s));
        Assert.Equal(StatusCodes.Status429TooManyRequests, statuses[^1]);
    }

    [Fact]
    public async Task GrantRoleBudgetIsPartitionedPerAccount()
    {
        await using var services = BuildServices();
        var pipeline = BuildPipeline(services);

        for (var i = 0; i < DefaultPermitLimit; i++)
        {
            await SendAsync(pipeline, services, "account-a", Policies.GrantRoleRateLimit);
        }
        Assert.Equal(StatusCodes.Status429TooManyRequests,
            await SendAsync(pipeline, services, "account-a", Policies.GrantRoleRateLimit));

        // A different account must not be throttled by account-a's usage.
        Assert.Equal(StatusCodes.Status200OK,
            await SendAsync(pipeline, services, "account-b", Policies.GrantRoleRateLimit));
    }

    [Fact]
    public async Task EndpointsWithoutARateLimitPolicyAreNeverThrottled()
    {
        await using var services = BuildServices();
        var pipeline = BuildPipeline(services);

        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(StatusCodes.Status200OK, await SendAsync(pipeline, services, "account-a", policy: null));
        }
    }
}
