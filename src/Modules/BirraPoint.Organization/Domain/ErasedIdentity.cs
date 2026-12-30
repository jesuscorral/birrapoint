namespace BirraPoint.Organization.Domain;

/// <summary>What stands in the rows of a person who erased their data (ADR-0058). The values are random and different in
/// each row, so they satisfy the unique indexes and link nothing.</summary>
internal static class ErasedIdentity
{
    public const string JudgeName = "Juez anónimo";

    public const string ParticipantName = "Participante eliminado";

    /// <summary>No Keycloak id has it: they are plain Guids.</summary>
    public const string AccountPrefix = "erased:";

    /// <summary><c>.invalid</c> never resolves (RFC 2606), should anything ever write to it.</summary>
    private const string EmailDomain = "@erased.invalid";

    public static string NewAccountId() => $"{AccountPrefix}{Guid.NewGuid():N}";

    public static string NewEmail() => $"{Guid.NewGuid():N}{EmailDomain}";

    public static bool Is(string accountId)
    {
        ArgumentNullException.ThrowIfNull(accountId);
        return accountId.StartsWith(AccountPrefix, StringComparison.Ordinal);
    }

    /// <summary>The address to show: none for an erased person.</summary>
    public static string VisibleEmail(string accountId, string email) => Is(accountId) ? string.Empty : email;
}
