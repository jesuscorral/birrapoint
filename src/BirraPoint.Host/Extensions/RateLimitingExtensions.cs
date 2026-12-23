using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using BirraPoint.Common.Security;
using BirraPoint.Host.Common.Errors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace BirraPoint.Host.Extensions;

/// <summary>Bound from <c>RateLimiting:NotifyJudges</c> (FR-065).</summary>
internal sealed class NotifyJudgesRateLimitOptions
{
    public const string SectionName = "RateLimiting:NotifyJudges";

    public int PermitLimit { get; set; } = RateLimitingExtensions.DefaultPermitLimit;

    public int WindowSeconds { get; set; } = (int)RateLimitingExtensions.DefaultWindow.TotalSeconds;
}

/// <summary>Bound from <c>RateLimiting:PublicRead</c> (FR-192).</summary>
internal sealed class PublicReadRateLimitOptions
{
    public const string SectionName = "RateLimiting:PublicRead";

    public int PermitLimit { get; set; } = 120;

    public int WindowSeconds { get; set; } = 60;
}

internal static class RateLimitingExtensions
{
    public const string NotifyJudgesPolicy = Policies.NotifyJudgesRateLimit;
    public const int DefaultPermitLimit = 2;
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromSeconds(30);

    public static IServiceCollection ConfigureRateLimiting(this IServiceCollection services)
    {
        services.AddOptions<NotifyJudgesRateLimitOptions>()
            .BindConfiguration(NotifyJudgesRateLimitOptions.SectionName)
            .Validate(o => o.PermitLimit > 0 && o.WindowSeconds > 0,
                "RateLimiting:NotifyJudges PermitLimit and WindowSeconds must be positive.");

        services.AddOptions<PublicReadRateLimitOptions>()
            .BindConfiguration(PublicReadRateLimitOptions.SectionName)
            .Validate(o => o.PermitLimit > 0 && o.WindowSeconds > 0,
                "RateLimiting:PublicRead PermitLimit and WindowSeconds must be positive.");

        // Only the endpoints that name a policy are limited.
        // The NotifyJudges window is partitioned per organizer (JWT `sub`) so one organizer can never
        // throttle another. The endpoint requires ORGANIZER, so `sub` is always present there;
        // a request without one is not throttled (it is rejected by authorization anyway).
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = WriteRateLimitedProblemAsync;

            options.AddPolicy(NotifyJudgesPolicy, context =>
            {
                var sub = context.User.FindFirst("sub")?.Value;
                if (string.IsNullOrEmpty(sub))
                {
                    return RateLimitPartition.GetNoLimiter(string.Empty);
                }

                var settings = context.RequestServices.GetRequiredService<IOptions<NotifyJudgesRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(
                    sub,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = settings.PermitLimit,
                        Window = TimeSpan.FromSeconds(settings.WindowSeconds),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0,
                    });
            });

            // Anonymous callers have no identity, so the window is partitioned per client address (FR-192).
            options.AddPolicy(Policies.PublicReadRateLimit, context =>
            {
                var settings = context.RequestServices.GetRequiredService<IOptions<PublicReadRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(
                    ClientPartition(context.Connection.RemoteIpAddress),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = settings.PermitLimit,
                        Window = TimeSpan.FromSeconds(settings.WindowSeconds),
                        QueueLimit = 0,
                    });
            });
        });

        return services;
    }

    /// <summary>An IPv4 address counts by itself and an IPv6 one by its /64, which a single client controls whole.</summary>
    private static string ClientPartition(IPAddress? address)
    {
        if (address is null)
        {
            return "unknown";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6
            ? Convert.ToHexString(address.GetAddressBytes(), 0, 8)
            : address.ToString();
    }

    private static async ValueTask WriteRateLimitedProblemAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var (urn, status, title) = HostErrorCatalog.Entries[HostError.RateLimited];
        var response = context.HttpContext.Response;
        response.StatusCode = status;

        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                .ToString(CultureInfo.InvariantCulture);
        }

        var problem = new ProblemDetails
        {
            Type = urn,
            Title = title,
            Status = status,
            Detail = "Too many requests. Wait before retrying.",
        };

        await response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json", cancellationToken);
    }
}
