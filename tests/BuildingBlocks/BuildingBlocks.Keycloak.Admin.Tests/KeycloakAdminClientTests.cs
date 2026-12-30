using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace BuildingBlocks.Keycloak.Admin.Tests;

/// <summary>The role grant for an account whose default realm roles do not include it, with a fake handler. The role name is a
/// caller-supplied argument.</summary>
public sealed class KeycloakAdminClientTests
{
    private const string JudgeRoleName = "JUDGE";
    private const string Authority = "https://fake-issuer.test/realms/birrapoint";
    private const string UserId = "11111111-1111-1111-1111-111111111111";
    private const string RoleMappingsPath = $"/admin/realms/birrapoint/users/{UserId}/role-mappings/realm";
    private const string OtherRole = """[{"id":"role-organizer-id","name":"ORGANIZER"}]""";

    private static readonly JsonElement JudgeRole =
        JsonDocument.Parse("""{"id":"role-judge-id","name":"JUDGE"}""").RootElement;

    private static KeycloakAdminClient BuildClient(RecordingHandler handler)
    {
        var options = Options.Create(new KeycloakAdminOptions
        {
            Authority = Authority,
            AdminClientId = "admin-client",
            AdminClientSecret = "some-secret",
        });

        var httpClient = handler.Own(new HttpClient(handler, disposeHandler: false));
        return new KeycloakAdminClient(httpClient, options);
    }

    private static RecordingHandler HandlerWith(string available, string assigned = "[]", HttpStatusCode grant = HttpStatusCode.NoContent)
    {
        var handler = new RecordingHandler();
        handler.When(HttpMethod.Post, "/realms/birrapoint/protocol/openid-connect/token", TokenResponse);
        handler.When(HttpMethod.Get, $"{RoleMappingsPath}/available", _ => JsonResponse(HttpStatusCode.OK, available));
        handler.When(HttpMethod.Get, RoleMappingsPath, _ => JsonResponse(HttpStatusCode.OK, assigned));
        handler.When(HttpMethod.Post, RoleMappingsPath, _ => JsonResponse(grant, string.Empty));
        return handler;
    }

    [Fact]
    public async Task TheRoleIsAssignedWithItsIdAndName()
    {
        using var handler = HandlerWith(available: $"[{JudgeRole.GetRawText()}]");

        await BuildClient(handler).GrantRealmRoleAsync(UserId, JudgeRoleName, CancellationToken.None);

        var assignment = handler.Requests.Single(r => r.Method == HttpMethod.Post && r.Path == RoleMappingsPath);
        using var assignedRoles = JsonDocument.Parse(assignment.Body!);
        var assignedRole = Assert.Single(assignedRoles.RootElement.EnumerateArray());
        // Keycloak's role-mappings endpoint requires the role representation's "id", not just its "name".
        Assert.Equal("JUDGE", assignedRole.GetProperty("name").GetString());
        Assert.Equal("role-judge-id", assignedRole.GetProperty("id").GetString());
        Assert.Equal("Bearer fake-admin-token", assignment.Authorization);
    }

    [Fact]
    public async Task ARoleTheUserAlreadyHasIsNotAssignedAgain()
    {
        using var handler = HandlerWith(available: OtherRole, assigned: $"[{JudgeRole.GetRawText()}]");

        await BuildClient(handler).GrantRealmRoleAsync(UserId, JudgeRoleName, CancellationToken.None);

        Assert.DoesNotContain(handler.Requests, r => r.Method == HttpMethod.Post && r.Path == RoleMappingsPath);
    }

    [Fact]
    public async Task ARoleMissingFromTheRealmThrowsInsteadOfSilentlyDoingNothing()
    {
        using var handler = HandlerWith(available: OtherRole, assigned: OtherRole);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => BuildClient(handler).GrantRealmRoleAsync(UserId, JudgeRoleName, CancellationToken.None));

        Assert.Contains("\"JUDGE\"", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARefusedAssignmentPropagates()
    {
        using var handler = HandlerWith(available: $"[{JudgeRole.GetRawText()}]", grant: HttpStatusCode.Forbidden);

        await Assert.ThrowsAsync<HttpRequestException>(
            () => BuildClient(handler).GrantRealmRoleAsync(UserId, JudgeRoleName, CancellationToken.None));
    }

    private const string UserPath = $"/admin/realms/birrapoint/users/{UserId}";

    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task DeletingAUserSucceedsAlsoWhenItIsAlreadyGone(HttpStatusCode answer)
    {
        using var handler = HandlerWith(available: "[]");
        handler.When(HttpMethod.Delete, UserPath, _ => JsonResponse(answer, string.Empty));

        await BuildClient(handler).DeleteUserAsync(UserId, CancellationToken.None);

        Assert.Equal("Bearer fake-admin-token", handler.Requests.Single(r => r.Method == HttpMethod.Delete).Authorization);
    }

    [Fact]
    public async Task ARefusedDeletionPropagates()
    {
        using var handler = HandlerWith(available: "[]");
        handler.When(HttpMethod.Delete, UserPath, _ => JsonResponse(HttpStatusCode.Forbidden, string.Empty));

        await Assert.ThrowsAsync<HttpRequestException>(() => BuildClient(handler).DeleteUserAsync(UserId, CancellationToken.None));
    }

    [Fact]
    public async Task OnlyTheNamedRolesTheUserHasAreRemoved()
    {
        using var handler = HandlerWith(
            available: "[]", assigned: $$"""[{{JudgeRole.GetRawText()}},{"id":"role-organizer-id","name":"ORGANIZER"}]""");
        handler.When(HttpMethod.Delete, RoleMappingsPath, _ => JsonResponse(HttpStatusCode.NoContent, string.Empty));

        await BuildClient(handler).RemoveRealmRolesAsync(UserId, [JudgeRoleName, "BREWER"], CancellationToken.None);

        using var removed = JsonDocument.Parse(handler.Requests.Single(r => r.Method == HttpMethod.Delete).Body!);
        Assert.Equal("role-judge-id", Assert.Single(removed.RootElement.EnumerateArray()).GetProperty("id").GetString());
    }

    [Fact]
    public async Task NothingIsSentWhenTheUserHasNoneOfTheRoles()
    {
        using var handler = HandlerWith(available: "[]", assigned: OtherRole);

        await BuildClient(handler).RemoveRealmRolesAsync(UserId, [JudgeRoleName], CancellationToken.None);

        Assert.DoesNotContain(handler.Requests, r => r.Method == HttpMethod.Delete);
    }

    [Fact]
    public void MissingAuthorityOrClientCredentialsFailAtConstructionNamingTheSetting()
    {
        using var httpClient = new HttpClient();

        var ex = Assert.Throws<InvalidOperationException>(
            () => new KeycloakAdminClient(httpClient, Options.Create(new KeycloakAdminOptions { AdminClientId = "c", AdminClientSecret = "s" })));

        Assert.Contains("Authority", ex.Message, StringComparison.Ordinal);
    }

    private static Task<HttpResponseMessage> TokenResponse(HttpRequestMessage _) =>
        JsonResponse(HttpStatusCode.OK, """{"access_token":"fake-admin-token"}""");

    private static Task<HttpResponseMessage> JsonResponse(HttpStatusCode statusCode, string json)
    {
        var response = new HttpResponseMessage(statusCode);
        if (!string.IsNullOrEmpty(json))
        {
            response.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        return Task.FromResult(response);
    }

    /// <summary>Records every request (method, path, body) in call order and dispatches to a registered stub by method+path.</summary>
    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly List<IDisposable> _owned = [];

        public T Own<T>(T disposable)
            where T : IDisposable
        {
            _owned.Add(disposable);
            return disposable;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _owned.ForEach(d => d.Dispose());
            }

            base.Dispose(disposing);
        }

        private readonly Dictionary<(HttpMethod Method, string Path), Func<HttpRequestMessage, Task<HttpResponseMessage>>> _stubs = [];

        public List<(HttpMethod Method, string Path, string? Body, string? Authorization)> Requests { get; } = [];

        public void When(HttpMethod method, string path, Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) =>
            _stubs[(method, path)] = respond;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.Method, path, body, request.Headers.Authorization?.ToString()));

            if (!_stubs.TryGetValue((request.Method, path), out var respond))
            {
                throw new InvalidOperationException($"No stub registered for {request.Method} {path}.");
            }

            return await respond(request);
        }
    }
}
