using BirraPoint.Common.Domain;
using BirraPoint.Organization.Errors;

namespace BirraPoint.Organization.Domain;

/// <summary>Sample under evaluation. Created by a brewer's registration with its blind code (FR-013).</summary>
internal class BeerEntry : Entity
{
    public Guid CompetitionId { get; set; }

    public Guid ParticipantId { get; set; }

    /// <summary>Never serialized into judge-facing DTOs (BR-01/FR-019). The form requires it; null
    /// only in a beer that came from the retired import.</summary>
    public string? BeerName { get; set; }

    public required string StyleCode { get; set; }

    /// <summary>System-generated at registration; unique per competition.</summary>
    public required string BlindCode { get; set; }

    /// <summary>The category it was registered in. Null only once a withdrawn beer's category is removed.</summary>
    public Guid? CompetitionCategoryId { get; set; }

    /// <summary>When the registration form was accepted.</summary>
    public DateTimeOffset SubmittedAt { get; set; }

    public decimal AbvPercent { get; set; }

    public DateOnly? BrewDate { get; set; }

    public DateOnly? BottlingDate { get; set; }

    public string? Malts { get; set; }

    public string? Hops { get; set; }

    public string? Yeast { get; set; }

    public string? OtherIngredients { get; set; }

    /// <summary>Judge-facing — the one deliberate exception to BR-01/FR-019 alongside BlindCode/StyleCode.</summary>
    public string? EntryInstructions { get; set; }

    /// <summary>True while an accepted judge owns or collaborated on the entry (FR-018, FR-226).</summary>
    public bool NotValidForBos { get; set; }

    public BeerEntryStatus Status { get; set; }

    /// <summary>The payment it waits for or was registered with; null when free.</summary>
    public Guid? PaymentId { get; set; }

    /// <summary>Until when it holds its place while waiting for payment (FR-299).</summary>
    public DateTimeOffset? ReservedUntil { get; set; }

    /// <summary>The registration form that created the entry (FR-243); null only in a beer that came
    /// from the retired import.</summary>
    public Guid? SubmissionId { get; set; }

    public ICollection<EntryCollaborator> Collaborators { get; set; } = [];

    /// <summary>Grows with each edit by the brewer, so a change based on older data is refused (FR-268).</summary>
    public int Version { get; private set; }

    /// <summary>Past its time limit a beer waiting for payment is expired, even if nothing has marked it yet (FR-299).</summary>
    public BeerEntryStatus StatusAt(DateTimeOffset now) =>
        Status == BeerEntryStatus.PendingPayment && !(ReservedUntil > now) ? BeerEntryStatus.Expired : Status;

    /// <summary>Replaces what the brewer gave (FR-267) and returns the names of the fields that changed. Collaborators
    /// that stay keep their row; the caller adds the new ones.</summary>
    public IReadOnlyList<string> Edit(BeerData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (Status is BeerEntryStatus.Withdrawn or BeerEntryStatus.Expired)
        {
            throw OrganizationException.EntryLocked(Status == BeerEntryStatus.Expired ? EntryLock.Expired : EntryLock.Withdrawn);
        }

        var changed = new List<string>();
        void Note(bool differs, string field)
        {
            if (differs)
            {
                changed.Add(field);
            }
        }

        Note(!string.Equals(BeerName, data.BeerName, StringComparison.Ordinal), "beerName");
        Note(CompetitionCategoryId != data.CategoryId, "categoryId");
        Note(!string.Equals(StyleCode, data.StyleCode, StringComparison.Ordinal), "styleCode");
        Note(AbvPercent != data.AbvPercent, "abvPercent");
        Note(BrewDate != data.BrewDate, "brewDate");
        Note(BottlingDate != data.BottlingDate, "bottlingDate");
        Note(!string.Equals(Malts, data.Malts, StringComparison.Ordinal), "malts");
        Note(!string.Equals(Hops, data.Hops, StringComparison.Ordinal), "hops");
        Note(!string.Equals(Yeast, data.Yeast, StringComparison.Ordinal), "yeast");
        Note(!string.Equals(OtherIngredients, data.OtherIngredients, StringComparison.Ordinal), "otherIngredients");
        Note(!string.Equals(EntryInstructions, data.EntryInstructions, StringComparison.Ordinal), "entryInstructions");

        BeerName = data.BeerName;
        CompetitionCategoryId = data.CategoryId;
        StyleCode = data.StyleCode;
        AbvPercent = data.AbvPercent;
        BrewDate = data.BrewDate;
        BottlingDate = data.BottlingDate;
        Malts = data.Malts;
        Hops = data.Hops;
        Yeast = data.Yeast;
        OtherIngredients = data.OtherIngredients;
        EntryInstructions = data.EntryInstructions;
        Note(ReplaceCollaborators(data.CollaboratorEmails), "collaboratorEmails");

        Version++;
        return changed;
    }

    /// <summary>Its payment was confirmed, in time or late (FR-309, FR-317).</summary>
    public void ConfirmPayment()
    {
        if (Status is not (BeerEntryStatus.PendingPayment or BeerEntryStatus.Expired))
        {
            throw new InvalidOperationException("Only a beer that waits for payment, or whose time ended, is registered by it.");
        }

        Status = BeerEntryStatus.Registered;
    }

    /// <summary>Its payment ended without registering it. A beer in any other state stays as it is.</summary>
    public void ExpirePayment()
    {
        if (Status == BeerEntryStatus.PendingPayment)
        {
            Status = BeerEntryStatus.Expired;
        }
    }

    /// <summary>Takes the beer out of the competition for good (FR-271). False when it already was.</summary>
    public bool Withdraw()
    {
        if (Status == BeerEntryStatus.Withdrawn)
        {
            return false;
        }

        Status = BeerEntryStatus.Withdrawn;
        NotValidForBos = false;
        return true;
    }

    /// <summary>Deletes what the brewer wrote, which can identify them (FR-351). The blind code, the category, the style and
    /// the alcohol stay with the scores. The collaborators must be loaded.</summary>
    public void EraseTexts()
    {
        BeerName = null;
        BrewDate = null;
        BottlingDate = null;
        Malts = null;
        Hops = null;
        Yeast = null;
        OtherIngredients = null;
        EntryInstructions = null;
        Collaborators.Clear();
        Version++;
    }

    private bool ReplaceCollaborators(IReadOnlyList<string> emails)
    {
        var wanted = emails.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var removed = Collaborators.Where(c => !wanted.Contains(c.Email)).ToList();
        foreach (var collaborator in removed)
        {
            Collaborators.Remove(collaborator);
        }

        var present = Collaborators.Select(c => c.Email).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = emails.Where(email => !present.Contains(email)).ToList();
        foreach (var email in added)
        {
            Collaborators.Add(new EntryCollaborator { BeerEntryId = Id, Email = email });
        }

        return removed.Count > 0 || added.Count > 0;
    }
}
