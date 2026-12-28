using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.TestHost;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Api.IntegrationTests.Modules.Organization.PaymentAccounts;

/// <summary>Accounts, requests and reads shared by the payment account and webhook tests.</summary>
internal static class PaymentAccountApi
{
    public const string StatusPath = "/api/v1/me/organizer/stripe";

    internal sealed record Account(string Sub, string Email, bool EmailVerified = true);

    internal sealed record Stored(Guid Id, string? AccountId, bool DetailsSubmitted, bool ChargesEnabled);

    internal static Account NewAccount() => new($"organizer-{Guid.NewGuid():N}", $"organizer-{Guid.NewGuid():N}@club.example");

    internal static HttpClient ClientFor(ApiFactory factory, Account account, params string[] roles)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwtIssuer.IssueToken(
            account.Sub, account.Email, account.EmailVerified, name: null, roles.Length == 0 ? ["ORGANIZER"] : roles));
        return client;
    }

    internal static Task<HttpResponseMessage> ConnectAsync(HttpClient client) =>
        client.PostAsync(Urls.Rel(StatusPath + "/onboarding"), null, TestContext.Current.CancellationToken);

    internal static Task<HttpResponseMessage> RefreshAsync(HttpClient client) =>
        client.PostAsync(Urls.Rel(StatusPath + "/refresh"), null, TestContext.Current.CancellationToken);

    internal static async Task ConnectOkAsync(HttpClient client)
    {
        using var response = await ConnectAsync(client);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    internal static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

    /// <summary>The whole body, so that a field that should not be there is seen.</summary>
    internal static async Task<string> GetStatusAsync(HttpClient client) =>
        await client.GetStringAsync(Urls.Rel(StatusPath), TestContext.Current.CancellationToken);

    internal static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string urn, bool? retryable = null)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await JsonAsync(response);
        Assert.Equal("urn:birrapoint:" + urn, problem.GetProperty("type").GetString());
        if (retryable is { } expected)
        {
            Assert.Equal(expected, problem.GetProperty("retryable").GetBoolean());
        }
    }

    internal static async Task<Stored> StoredAsync(ApiFactory factory, Account account)
    {
        await using var db = TestDb.Connect(factory.ConnectionString);
        return await db.Organizers.AsNoTracking()
            .Where(o => o.Email == account.Email)
            .Select(o => new Stored(o.Id, o.StripeAccountId, o.StripeDetailsSubmitted, o.StripeChargesEnabled))
            .SingleAsync(TestContext.Current.CancellationToken);
    }

    internal static async Task<List<(string Action, string Actor, string Data)>> AuditAsync(ApiFactory factory, Guid organizerId)
    {
        await using var db = TestDb.Connect(factory.ConnectionString);
        var rows = await db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityId == organizerId.ToString())
            .OrderBy(a => a.OccurredAt)
            .ToListAsync(TestContext.Current.CancellationToken);
        return [.. rows.Select(a => (a.Action, a.ActorUserId, a.DataJson))];
    }
}
