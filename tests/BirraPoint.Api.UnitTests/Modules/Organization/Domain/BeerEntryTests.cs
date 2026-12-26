using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Errors;

namespace BirraPoint.Api.UnitTests.Modules.Organization.Domain;

/// <summary>What a brewer may do to a registered beer (US63, US64; FR-266 to FR-272).</summary>
public sealed class BeerEntryTests
{
    private static readonly Guid Category = Guid.NewGuid();
    private static readonly string[] Friends = ["amiga@brew.example", "nueva@brew.example"];
    private static readonly string[] ChangedFields = ["beerName", "styleCode", "collaboratorEmails"];

    private static BeerEntry Entry()
    {
        var entry = new BeerEntry
        {
            CompetitionId = Guid.NewGuid(),
            ParticipantId = Guid.NewGuid(),
            BeerName = "Lupulo Feroz",
            StyleCode = "21A",
            BlindCode = "ABC123",
            CompetitionCategoryId = Category,
            AbvPercent = 6.2m,
            NotValidForBos = true,
        };
        entry.Collaborators.Add(new EntryCollaborator { BeerEntryId = entry.Id, Email = "Amiga@brew.example" });
        entry.Collaborators.Add(new EntryCollaborator { BeerEntryId = entry.Id, Email = "vieja@brew.example" });
        return entry;
    }

    private static BeerData Data() => new(
        "Lupulo Manso", Category, "21B", 6.2m, null, null, null, null, null, null, null, Friends);

    [Fact]
    public void AnEditReplacesTheFieldsKeepsTheBlindCodeAndNamesOnlyWhatChanged()
    {
        var entry = Entry();
        var kept = entry.Collaborators.First();

        var changed = entry.Edit(Data());

        Assert.Equal(ChangedFields, changed);
        Assert.Equal(("Lupulo Manso", "21B", "ABC123", 1), (entry.BeerName, entry.StyleCode, entry.BlindCode, entry.Version));
        Assert.Equal(2, entry.Collaborators.Count);
        Assert.Contains(kept, entry.Collaborators);
        Assert.Contains(entry.Collaborators, c => c.Email == "nueva@brew.example" && c.BeerEntryId == entry.Id);
    }

    [Fact]
    public void EveryEditGrowsTheVersionAlsoWithoutChanges()
    {
        var entry = Entry();
        entry.Edit(Data());

        Assert.Empty(entry.Edit(Data()));
        Assert.Equal(2, entry.Version);
    }

    [Fact]
    public void WithdrawingIsFinalDropsTheBestOfShowMarkAndRepeatsAsNothing()
    {
        var entry = Entry();

        Assert.True(entry.Withdraw());
        Assert.False(entry.Withdraw());

        Assert.Equal((BeerEntryStatus.Withdrawn, false), (entry.Status, entry.NotValidForBos));
        var refused = Assert.Throws<OrganizationException>(() => entry.Edit(Data()));
        Assert.Equal(OrganizationError.EntryLocked, refused.ErrorType);
        Assert.Equal("withdrawn", refused.Extensions["reason"]);
    }

    [Theory]
    [InlineData("Registered", "Open", false, null)]
    [InlineData("Registered", "Full", false, null)]
    [InlineData("Registered", "Closed", false, "registration-closed")]
    [InlineData("Registered", "Upcoming", false, "registration-closed")]
    [InlineData("Registered", "Open", true, "at-table")]
    [InlineData("Registered", "Closed", true, "registration-closed")]
    [InlineData("Withdrawn", "Closed", false, "withdrawn")]
    public void TheReasonABeerCannotBeChanged(string status, string registration, bool atTable, string? expected) =>
        Assert.Equal(expected, EntryLock.ReasonFor(
            Enum.Parse<BeerEntryStatus>(status), Enum.Parse<RegistrationState>(registration), atTable));
}
