using BirraPoint.Common.Domain;

namespace BirraPoint.Organization.Domain;

/// <summary>That an account was erased, and when (FR-360). It never has the erased data: the account id stays only while it
/// is needed to close the account and to refuse its last tokens (FR-353), and is then forgotten.</summary>
internal class AccountErasure : Entity
{
    /// <summary>Longer than any access token lives.</summary>
    public static readonly TimeSpan TokenGrace = TimeSpan.FromHours(1);

    // For EF Core only.
    private AccountErasure()
    {
    }

    public AccountErasure(string keycloakUserId, bool keepsAccount, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keycloakUserId);
        KeycloakUserId = keycloakUserId;
        KeepsAccount = keepsAccount;
        ErasedAt = now;
        Raise(new AccountErased(Id));
    }

    public string? KeycloakUserId { get; private set; }

    /// <summary>The account is also an organizer's: only its judge and brewer roles go (FR-352).</summary>
    public bool KeepsAccount { get; private set; }

    public DateTimeOffset ErasedAt { get; private set; }

    /// <summary>When Keycloak confirmed that the account, or its roles, are gone.</summary>
    public DateTimeOffset? AccountClosedAt { get; private set; }

    /// <summary>Who the audit log names instead of the person.</summary>
    public string Actor => ErasedIdentity.AccountPrefix + Id.ToString("N");

    /// <summary>The account turned out to be an organizer's when it was about to be deleted.</summary>
    public void KeepAccount() => KeepsAccount = true;

    public void AccountClosed(DateTimeOffset now) => AccountClosedAt ??= now;

    /// <summary>Forgets the account id once no token of it can be valid. Returns how long is left until then, or null when
    /// it is forgotten.</summary>
    public TimeSpan? ForgetAccount(DateTimeOffset now)
    {
        if (AccountClosedAt is not { } closedAt)
        {
            throw new InvalidOperationException("The account is not closed yet.");
        }

        var left = closedAt + TokenGrace - now;
        if (left > TimeSpan.Zero)
        {
            return left;
        }

        KeycloakUserId = null;
        return null;
    }
}
