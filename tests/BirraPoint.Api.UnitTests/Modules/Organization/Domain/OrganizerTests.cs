using BirraPoint.Organization.Domain;

namespace BirraPoint.Api.UnitTests.Modules.Organization.Domain;

/// <summary>The connected account of an organizer (FR-277, FR-281).</summary>
public sealed class OrganizerTests
{
    private static Organizer New() => new() { KeycloakUserId = "kc-1", Email = "a@b.example", FirstName = "Ada", LastName = "Lovelace" };

    [Fact]
    public void ANewAccountCannotChargeYet()
    {
        var organizer = New();

        organizer.ConnectStripeAccount("acct_1");

        Assert.Equal("acct_1", organizer.StripeAccountId);
        Assert.False(organizer.StripeDetailsSubmitted);
        Assert.False(organizer.StripeChargesEnabled);
    }

    [Fact]
    public void AnAccountIsNeverReplaced()
    {
        var organizer = New();
        organizer.ConnectStripeAccount("acct_1");

        Assert.Throws<InvalidOperationException>(() => organizer.ConnectStripeAccount("acct_2"));
        Assert.Equal("acct_1", organizer.StripeAccountId);
    }

    [Fact]
    public void AStatusNeedsAnAccount() =>
        Assert.Throws<InvalidOperationException>(() => New().UpdateStripeStatus(detailsSubmitted: true, chargesEnabled: true));

    [Fact]
    public void TellsWhetherTheAbilityToChargeChanged()
    {
        var organizer = New();
        organizer.ConnectStripeAccount("acct_1");

        Assert.False(organizer.UpdateStripeStatus(detailsSubmitted: true, chargesEnabled: false));
        Assert.True(organizer.UpdateStripeStatus(detailsSubmitted: true, chargesEnabled: true));
        Assert.False(organizer.UpdateStripeStatus(detailsSubmitted: true, chargesEnabled: true));
        Assert.True(organizer.UpdateStripeStatus(detailsSubmitted: true, chargesEnabled: false));
    }
}
