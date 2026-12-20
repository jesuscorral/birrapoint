using System.Net;
using System.Text.Json;
using BirraPoint.Api.IntegrationTests.TestHost;

namespace BirraPoint.Api.IntegrationTests.Modules.Publication.Dispatch.Features.GetResultsArchive;

public sealed class GetResultsArchiveApiTests(ApiFactory factory) : DispatchApiTestBase(factory), IClassFixture<ApiFactory>
{
    [Fact]
    public async Task GetResultsArchiveBeforeThePipelineCompletesReturns202WithStatus()
    {
        using var organizer = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var competitionId = await CreateCompetitionAsync(organizer, "Pending");

        // A pipeline whose archive step is Running is never advanced by anything here (no message is on its way), which keeps
        // the "not ready yet" state deterministic for the lifetime of this test.
        await SeedPipelineAsync(competitionId, sheetsStatus: "Completed", archiveStatus: "Running");

        var response = await GetResultsArchiveAsync(organizer, competitionId);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal("Running", document.RootElement.GetProperty("status").GetString());
    }

    // rest-api.md §Results: a competition whose pipeline has not started reports Pending, never a distinct "unknown" state.
    [Fact]
    public async Task GetResultsArchiveWithoutAPipelineReturns202Pending()
    {
        using var organizer = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var competitionId = await CreateCompetitionAsync(organizer, "NoPipeline");

        var response = await GetResultsArchiveAsync(organizer, competitionId);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal("Pending", document.RootElement.GetProperty("status").GetString());
    }

    // The failed stage is reported as such, so the organizer is not left polling for ever.
    [Fact]
    public async Task GetResultsArchiveWithAFailedArchiveStepReturns202Failed()
    {
        using var organizer = OrganizerClient($"organizer-{Guid.NewGuid():N}");
        var competitionId = await CreateCompetitionAsync(organizer, "FailedArchive");
        await SeedPipelineAsync(competitionId, sheetsStatus: "Completed", archiveStatus: "Failed");

        var response = await GetResultsArchiveAsync(organizer, competitionId);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal("Failed", document.RootElement.GetProperty("status").GetString());
    }
}
