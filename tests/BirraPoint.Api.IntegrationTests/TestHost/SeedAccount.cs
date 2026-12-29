namespace BirraPoint.Api.IntegrationTests.TestHost;

/// <summary>The account of a seeded brewer or judge. It follows the address, so the same address on both sides is the same
/// person: judges and brewers are compared by account (FR-248, FR-335).</summary>
internal static class SeedAccount
{
    /// <summary>The part before the @: also the <c>sub</c> that the <c>NewAccount</c> helpers pair with it.</summary>
    public static string For(string email) => email.Split('@')[0];
}
