using Microsoft.AspNetCore.HttpOverrides;

namespace BirraPoint.Host.Extensions;

internal static class ForwardedHeadersExtensions
{
    private const string ClientIpHopsKey = "ForwardedHeaders:ClientIpHops";

    /// <summary>
    /// Takes scheme, host and client address from the <c>X-Forwarded-*</c> headers. Every proxy appends the address it got
    /// the request from, so the client's is <c>ForwardedHeaders:ClientIpHops</c> entries from the right of
    /// <c>X-Forwarded-For</c> (1 unless configured) and whatever the client sent stays to the left, unread (FR-192, ADR-0053).
    /// Scheme and host take only the nearest proxy's value. Known proxies and networks are cleared because the clouds'
    /// internal ranges are not stable values; the API only accepts traffic from inside the environment.
    /// </summary>
    public static IApplicationBuilder UseProxyForwardedHeaders(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var clientIpHops = app.Configuration.GetValue(ClientIpHopsKey, 1);
        if (clientIpHops < 1)
        {
            throw new InvalidOperationException($"{ClientIpHopsKey} must be positive.");
        }

        // Two passes because the two groups of headers have different limits.
        app.UseForwardedHeaders(Options(ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost, forwardLimit: 1));
        return app.UseForwardedHeaders(Options(ForwardedHeaders.XForwardedFor, clientIpHops));
    }

    private static ForwardedHeadersOptions Options(ForwardedHeaders headers, int forwardLimit)
    {
        var options = new ForwardedHeadersOptions { ForwardedHeaders = headers, ForwardLimit = forwardLimit };
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        return options;
    }
}
