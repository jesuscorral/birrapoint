using BirraPoint.Common.Domain;
using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Errors;

namespace BirraPoint.Organization.Domain;

/// <summary>
/// A competition and its lifecycle: <c>Draft → Active → InEvaluation → Finalized</c>, forward-only and skip-free (FR-006).
/// The aggregate owns that state machine, the capability gate on finalizing (every tasting table closed) and the
/// wizard's edit gates (details and categories are editable while Draft or Active; data-model.md §Competition state
/// gates). Facts held by other modules (the open tables) are loaded by the handler and passed in.
/// </summary>
internal class Competition : Entity
{
    private static readonly Dictionary<CompetitionState, CompetitionState> ForwardTransitions = new()
    {
        [CompetitionState.Draft] = CompetitionState.Active,
        [CompetitionState.Active] = CompetitionState.InEvaluation,
        [CompetitionState.InEvaluation] = CompetitionState.Finalized,
    };

    // For EF Core only.
    private Competition()
    {
    }

    /// <summary>A new Draft competition owned by the organizer with the given Keycloak subject.</summary>
    public Competition(CompetitionDetails details, string createdByUserId, Guid? organizerId)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(createdByUserId);

        Apply(details);
        CreatedByUserId = createdByUserId;
        OrganizerId = organizerId;
    }

    public string Name { get; private set; } = string.Empty;

    public string Venue { get; private set; } = string.Empty;

    public DateOnly StartDate { get; private set; }

    /// <summary>Must be >= StartDate (DB check constraint).</summary>
    public DateOnly EndDate { get; private set; }

    public string? Description { get; private set; }

    public string? LogoUrl { get; private set; }

    public int? EntryLimit { get; private set; }

    public DateOnly? StartRegistration { get; private set; }

    /// <summary>Must be >= StartRegistration when both set (DB check constraint).</summary>
    public DateOnly? EndRegistration { get; private set; }

    public CompetitionState State { get; private set; } = CompetitionState.Draft;

    /// <summary>Keycloak subject of the organizer.</summary>
    public string CreatedByUserId { get; private set; } = string.Empty;

    /// <summary>
    /// FK to the owning <see cref="Organizer"/> row (one organizer, many competitions). Nullable
    /// and populated only going forward by the Create slice: the existing
    /// <see cref="CreatedByUserId"/> claim-based ownership check stays the source of truth for
    /// pre-existing rows and every current authorization call site; this FK is additive.
    /// </summary>
    public Guid? OrganizerId { get; private set; }

    /// <summary>
    /// Moves to the next state (FR-006). Finalizing also needs every tasting table closed; <paramref name="openTableIds"/> are
    /// the tables still open, loaded by the caller when finalizing (it is ignored for the other transitions).
    /// </summary>
    public void ChangeState(CompetitionState target, IReadOnlyCollection<Guid> openTableIds)
    {
        ArgumentNullException.ThrowIfNull(openTableIds);

        if (!ForwardTransitions.TryGetValue(State, out var next) || next != target)
        {
            throw new OrganizationException(
                OrganizationError.InvalidStateTransition,
                $"Cannot transition from {State} to {target}.");
        }

        if (target == CompetitionState.Finalized && openTableIds.Count > 0)
        {
            throw new OrganizationException(
                OrganizationError.TablesStillOpen,
                "Competition has tasting tables that are not closed.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["openTableIds"] = openTableIds });
        }

        State = target;
        Raise(new CompetitionStateChanged(Id, target));
        if (target == CompetitionState.Finalized)
        {
            Raise(new CompetitionFinalizedEvent(Id));
        }
    }

    /// <summary>Replaces the details (a full replace, as the wizard's PUT is); only while the setup is editable.</summary>
    public void Update(CompetitionDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);

        if (!IsSetupEditable)
        {
            throw new OrganizationException(
                OrganizationError.InvalidStateTransition,
                $"Competition cannot be edited while in state {State}.");
        }

        Apply(details);
    }

    /// <summary>
    /// The categories (with their styles) that replace the competition's current ones (a full replace); only while the setup
    /// is editable. The caller removes the existing categories and adds the ones returned.
    /// </summary>
    public IReadOnlyList<CompetitionCategory> SetCategories(IReadOnlyList<CategoryDraft> categories)
    {
        ArgumentNullException.ThrowIfNull(categories);

        if (!IsSetupEditable)
        {
            throw new OrganizationException(
                OrganizationError.InvalidStateTransition,
                $"Categories cannot be edited while the competition is in state {State}.");
        }

        var built = new List<CompetitionCategory>(categories.Count);
        foreach (var draft in categories)
        {
            var category = new CompetitionCategory
            {
                CompetitionId = Id,
                Name = draft.Name,
                DisplayOrder = draft.DisplayOrder,
            };

            foreach (var styleCode in draft.StyleCodes)
            {
                category.Styles.Add(new CompetitionCategoryStyle
                {
                    CompetitionCategoryId = category.Id,
                    StyleCode = styleCode,
                    CompetitionId = Id,
                });
            }

            built.Add(category);
        }

        return built;
    }

    private bool IsSetupEditable => State is CompetitionState.Draft or CompetitionState.Active;

    private void Apply(CompetitionDetails details)
    {
        Name = details.Name;
        Venue = details.Venue;
        StartDate = details.StartDate;
        EndDate = details.EndDate;
        Description = details.Description;
        LogoUrl = details.LogoUrl;
        EntryLimit = details.EntryLimit;
        StartRegistration = details.StartRegistration;
        EndRegistration = details.EndRegistration;
    }
}
