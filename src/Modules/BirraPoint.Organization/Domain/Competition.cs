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

    /// <summary>Public identifier (FR-184): null while Draft, set by <see cref="Publish"/> and never changed afterwards.</summary>
    public string? Slug { get; private set; }

    /// <summary>
    /// The only way from Draft to Active (FR-183, FR-184): needs a registration window and a category with at least one
    /// style, and gives the competition its public identifier. <paramref name="hasCategoryWithStyles"/> and
    /// <paramref name="slug"/> are resolved by the caller, which knows the categories and the slugs already taken.
    /// </summary>
    public void Publish(bool hasCategoryWithStyles, string slug)
    {
        ArgumentException.ThrowIfNullOrEmpty(slug);

        if (State != CompetitionState.Draft)
        {
            throw InvalidTransition(CompetitionState.Active);
        }

        var missing = MissingRegistrationDates(StartRegistration, EndRegistration);
        if (!hasCategoryWithStyles)
        {
            missing.Add("categories");
        }

        EnsureNothingMissing(missing);

        Slug = slug;
        MoveTo(CompetitionState.Active);
    }

    /// <summary>
    /// Moves a published competition to the next state (FR-006); leaving Draft is <see cref="Publish"/>. Finalizing also needs every tasting table closed; <paramref name="openTableIds"/> are
    /// the tables still open, loaded by the caller when finalizing (it is ignored for the other transitions).
    /// </summary>
    public void ChangeState(CompetitionState target, IReadOnlyCollection<Guid> openTableIds)
    {
        ArgumentNullException.ThrowIfNull(openTableIds);

        if (target == CompetitionState.Active || !ForwardTransitions.TryGetValue(State, out var next) || next != target)
        {
            throw InvalidTransition(target);
        }

        if (target == CompetitionState.Finalized && openTableIds.Count > 0)
        {
            throw new OrganizationException(
                OrganizationError.TablesStillOpen,
                "Competition has tasting tables that are not closed.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["openTableIds"] = openTableIds });
        }

        MoveTo(target);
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

        // A published competition keeps its registration window (FR-185).
        if (State == CompetitionState.Active)
        {
            EnsureNothingMissing(MissingRegistrationDates(details.StartRegistration, details.EndRegistration));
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

    private static List<string> MissingRegistrationDates(DateOnly? start, DateOnly? end)
    {
        var missing = new List<string>();
        if (start is null)
        {
            missing.Add("registrationStart");
        }

        if (end is null)
        {
            missing.Add("registrationEnd");
        }

        return missing;
    }

    private static void EnsureNothingMissing(List<string> missing)
    {
        if (missing.Count > 0)
        {
            throw new OrganizationException(
                OrganizationError.PublicationIncomplete,
                "The competition lacks data a published competition needs.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["missing"] = missing });
        }
    }

    private OrganizationException InvalidTransition(CompetitionState target) =>
        new(OrganizationError.InvalidStateTransition, $"Cannot transition from {State} to {target}.");

    private void MoveTo(CompetitionState target)
    {
        State = target;
        Raise(new CompetitionStateChanged(Id, target));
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
