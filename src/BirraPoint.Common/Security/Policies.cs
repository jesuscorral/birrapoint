namespace BirraPoint.Common.Security;

/// <summary>Authorization and rate-limit policy names modules attach to their endpoints; the host defines what they mean.</summary>
public static class Policies
{
    /// <summary>Realm role <c>ORGANIZER</c>.</summary>
    public const string Organizer = "ORGANIZER";

    /// <summary>Realm role <c>JUDGE</c>.</summary>
    public const string Judge = "JUDGE";

    /// <summary>Realm role <c>BREWER</c>.</summary>
    public const string Brewer = "BREWER";

    /// <summary>Rate-limit policy of the notify-judges endpoint (FR-065).</summary>
    public const string NotifyJudgesRateLimit = "NotifyJudges";

    /// <summary>Rate-limit policy of the role grant endpoint (FR-197).</summary>
    public const string GrantRoleRateLimit = "GrantRole";

    /// <summary>Rate-limit policy of connecting and refreshing the payment account.</summary>
    public const string PaymentAccountRateLimit = "PaymentAccount";

    /// <summary>Rate-limit policy of the anonymous public reads (FR-192).</summary>
    public const string PublicReadRateLimit = "PublicRead";
}
