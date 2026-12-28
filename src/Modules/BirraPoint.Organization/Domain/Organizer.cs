using BirraPoint.Common.Domain;

namespace BirraPoint.Organization.Domain;

/// <summary>
/// Account-level profile for a competition organizer; identity lives in Keycloak (Principle VII).
/// Lazily resolved/created on first authenticated action via <see cref="Identity.IOrganizerResolver"/>
/// — unlike <see cref="Judge"/>, no row can pre-exist before that first login, since organizers are
/// self-registered rather than invited. One Organizer owns many <see cref="Competition"/> rows.
/// </summary>
internal class Organizer : Entity
{
    /// <summary>Keycloak subject (JWT `sub`); set at resolution time, never null once created.</summary>
    public required string KeycloakUserId { get; set; }

    public required string Email { get; set; }

    public required string FirstName { get; set; }

    public required string LastName { get; set; }

    /// <summary>The connected Stripe account, one for all the organizer's competitions (FR-277). Never sent to the
    /// browser (FR-280).</summary>
    public string? StripeAccountId { get; private set; }

    /// <summary>Last known status in Stripe (FR-281).</summary>
    public bool StripeDetailsSubmitted { get; private set; }

    public bool StripeChargesEnabled { get; private set; }

    public bool CanCharge => StripeAccountId is not null && StripeChargesEnabled;

    public void ConnectStripeAccount(string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        if (StripeAccountId is not null)
        {
            throw new InvalidOperationException("The organizer already has a connected account.");
        }

        StripeAccountId = accountId;
    }

    /// <summary>True when the ability to charge changed.</summary>
    public bool UpdateStripeStatus(bool detailsSubmitted, bool chargesEnabled)
    {
        if (StripeAccountId is null)
        {
            throw new InvalidOperationException("The organizer has no connected account.");
        }

        var changed = StripeChargesEnabled != chargesEnabled;
        StripeDetailsSubmitted = detailsSubmitted;
        StripeChargesEnabled = chargesEnabled;
        return changed;
    }
}
