namespace BuildingBlocks.Keycloak.Admin.Tests;

/// <summary>
/// The client against a real Keycloak (needs Docker), pinning the Admin REST behaviour the
/// fake-handler tests can only assume: least-privilege service account and role lookup through
/// the user-scoped endpoints.
/// </summary>
public sealed class KeycloakAdminClientContainerTests(KeycloakFixture keycloak) : IClassFixture<KeycloakFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GrantRealmRoleGrantsItAndRepeatingSucceeds()
    {
        var userId = await keycloak.CreateUserWithoutRolesAsync();
        var client = keycloak.CreateClient();

        await client.GrantRealmRoleAsync(userId, KeycloakFixture.GrantableRole, Ct);
        await client.GrantRealmRoleAsync(userId, KeycloakFixture.GrantableRole, Ct);

        Assert.Single(await keycloak.RealmRolesOfAsync(userId), role => role == KeycloakFixture.GrantableRole);
    }

    [Fact]
    public async Task GrantRealmRoleKeepsTheRolesAlreadyHeld()
    {
        var userId = await keycloak.CreateUserWithoutRolesAsync();
        var client = keycloak.CreateClient();
        await client.GrantRealmRoleAsync(userId, KeycloakFixture.GrantableRole, Ct);
        var before = await keycloak.RealmRolesOfAsync(userId);

        await client.GrantRealmRoleAsync(userId, KeycloakFixture.OtherGrantableRole, Ct);

        Assert.Equal(
            before.Append(KeycloakFixture.OtherGrantableRole).Order(StringComparer.Ordinal),
            (await keycloak.RealmRolesOfAsync(userId)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task GrantRealmRoleOfAnUnknownRoleThrowsNamingTheRole()
    {
        var userId = await keycloak.CreateUserWithoutRolesAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => keycloak.CreateClient().GrantRealmRoleAsync(userId, "NO_SUCH_ROLE", Ct));

        Assert.Contains("NO_SUCH_ROLE", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GrantRealmRoleToAnUnknownUserThrows() =>
        await Assert.ThrowsAsync<HttpRequestException>(
            () => keycloak.CreateClient().GrantRealmRoleAsync(Guid.NewGuid().ToString(), KeycloakFixture.GrantableRole, Ct));

    [Fact]
    public async Task RemoveRealmRolesKeepsTheOthersAndRepeatingSucceeds()
    {
        var userId = await keycloak.CreateUserWithoutRolesAsync();
        var client = keycloak.CreateClient();
        await client.GrantRealmRoleAsync(userId, KeycloakFixture.GrantableRole, Ct);
        await client.GrantRealmRoleAsync(userId, KeycloakFixture.OtherGrantableRole, Ct);

        await client.RemoveRealmRolesAsync(userId, [KeycloakFixture.GrantableRole], Ct);
        await client.RemoveRealmRolesAsync(userId, [KeycloakFixture.GrantableRole], Ct);

        Assert.False(await client.HasRealmRoleAsync(userId, KeycloakFixture.GrantableRole, Ct));
        Assert.True(await client.HasRealmRoleAsync(userId, KeycloakFixture.OtherGrantableRole, Ct));
        var roles = await keycloak.RealmRolesOfAsync(userId);
        Assert.DoesNotContain(KeycloakFixture.GrantableRole, roles);
        Assert.Contains(KeycloakFixture.OtherGrantableRole, roles);
    }

    [Fact]
    public async Task DeleteUserRemovesTheAccountAndRepeatingSucceeds()
    {
        var userId = await keycloak.CreateUserWithoutRolesAsync();
        var client = keycloak.CreateClient();

        await client.DeleteUserAsync(userId, Ct);
        await client.DeleteUserAsync(userId, Ct);

        Assert.False(await client.HasRealmRoleAsync(userId, KeycloakFixture.GrantableRole, Ct));
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GrantRealmRoleAsync(userId, KeycloakFixture.GrantableRole, Ct));
    }

    [Fact]
    public async Task WrongClientSecretIsRejected()
    {
        var client = keycloak.CreateClient(secret: "not-the-secret");

        await Assert.ThrowsAsync<HttpRequestException>(
            () => client.GrantRealmRoleAsync(Guid.NewGuid().ToString(), KeycloakFixture.GrantableRole, Ct));
    }
}
