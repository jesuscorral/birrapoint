using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace BuildingBlocks.Identity;

internal sealed class CurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    private ClaimsPrincipal Principal =>
        httpContextAccessor.HttpContext?.User
        ?? throw new InvalidOperationException("ICurrentUser was accessed outside an HTTP request.");

    public string Sub =>
        Principal.FindFirst("sub")?.Value
        ?? throw new InvalidOperationException("Authenticated principal has no 'sub' claim.");

    public string? Email => Principal.FindFirst("email")?.Value;

    public bool EmailVerified => bool.TryParse(Principal.FindFirst("email_verified")?.Value, out var verified) && verified;

    public string? Name => Principal.FindFirst("name")?.Value;

    public string? GivenName => Principal.FindFirst("given_name")?.Value;

    public string? FamilyName => Principal.FindFirst("family_name")?.Value;

    [SuppressMessage("Major Code Smell", "S2365:Properties should not make collection or array copies",
        Justification = "Public API of the block; projects the few role claims of one request.")]
    public IReadOnlyList<string> Roles =>
        [.. Principal.FindAll(ClaimTypes.Role).Select(claim => claim.Value)];
}
