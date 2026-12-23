namespace BirraPoint.Organization.PublicCompetitions.Shared;

internal static class PublicLogo
{
    /// <summary>The logo is an address the organizer typed: only an <c>https</c> one is handed to visitors.</summary>
    public static string? HttpsOnly(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal) ? url : null;
}
