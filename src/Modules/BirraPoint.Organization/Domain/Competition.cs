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
    public Competition(CompetitionDetails details, string createdByUserId, Guid? organizerId, bool canCharge = false)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(createdByUserId);

        SetPrice(details.PricePerBeerCents, canCharge, hasBeers: false);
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

    /// <summary>In euro cents; null when registering is free (FR-289).</summary>
    public int? PricePerBeerCents { get; private set; }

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
    /// <paramref name="slug"/> are resolved by the caller, which knows the categories and the slugs already taken. With a
    /// price, the organizer's account must be able to charge (FR-290).
    /// </summary>
    public void Publish(bool hasCategoryWithStyles, string slug, bool canCharge = false)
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
        if (PricePerBeerCents is not null && !canCharge)
        {
            throw PaymentAccountRequired();
        }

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

    /// <summary>Replaces the details (a full replace, as the wizard's PUT is); only while the setup is editable. Whether
    /// the organizer's account can charge and whether any beer holds a place matter only when the price changes.</summary>
    public void Update(CompetitionDetails details, bool canCharge = false, bool hasBeers = false)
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

        SetPrice(details.PricePerBeerCents, canCharge, hasBeers);
        Apply(details);
    }

    /// <summary>
    /// The categories (with their styles) after replacing the competition's current ones (a full replace); only while the
    /// setup is editable. A category that keeps its name keeps its identity, so the beers registered in it stay there; a
    /// category or style with beers cannot be lost (FR-250). The caller removes the current categories that are not
    /// returned and adds the new ones.
    /// </summary>
    public IReadOnlyList<CompetitionCategory> SetCategories(
        IReadOnlyList<CategoryDraft> categories,
        IReadOnlyCollection<CompetitionCategory>? current = null,
        IReadOnlyCollection<CategoryStyleUse>? inUse = null)
    {
        ArgumentNullException.ThrowIfNull(categories);

        if (!IsSetupEditable)
        {
            throw new OrganizationException(
                OrganizationError.InvalidStateTransition,
                $"Categories cannot be edited while the competition is in state {State}.");
        }

        var byName = (current ?? []).ToDictionary(c => c.Name, StringComparer.Ordinal);
        EnsureNothingInUseIsLost(categories, byName, inUse ?? []);

        var result = new List<CompetitionCategory>(categories.Count);
        foreach (var draft in categories)
        {
            var category = byName.GetValueOrDefault(draft.Name)
                ?? new CompetitionCategory { CompetitionId = Id, Name = draft.Name };
            category.DisplayOrder = draft.DisplayOrder;

            var wanted = draft.StyleCodes.ToHashSet(StringComparer.Ordinal);
            foreach (var style in category.Styles.Where(s => !wanted.Contains(s.StyleCode)).ToList())
            {
                category.Styles.Remove(style);
            }

            wanted.ExceptWith(category.Styles.Select(s => s.StyleCode));
            foreach (var styleCode in draft.StyleCodes.Where(wanted.Contains))
            {
                category.Styles.Add(new CompetitionCategoryStyle
                {
                    CompetitionCategoryId = category.Id,
                    StyleCode = styleCode,
                    CompetitionId = Id,
                });
            }

            result.Add(category);
        }

        return result;
    }

    private static void EnsureNothingInUseIsLost(
        IReadOnlyList<CategoryDraft> categories,
        Dictionary<string, CompetitionCategory> current,
        IReadOnlyCollection<CategoryStyleUse> inUse)
    {
        var kept = categories.ToDictionary(c => c.Name, c => c.StyleCodes, StringComparer.Ordinal);
        var lost = current.Values
            .Where(category => inUse.Any(use => use.CategoryId == category.Id
                && !(kept.TryGetValue(category.Name, out var styles) && styles.Contains(use.StyleCode, StringComparer.Ordinal))))
            .Select(category => category.Name)
            .Order(StringComparer.Ordinal)
            .ToList();

        if (lost.Count > 0)
        {
            throw new OrganizationException(
                OrganizationError.CategoryInUse,
                $"These categories have registered beers and cannot be removed or lose their styles: {string.Join(", ", lost)}.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["categories"] = lost });
        }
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

    private void SetPrice(int? cents, bool canCharge, bool hasBeers)
    {
        var price = cents is 0 ? null : cents;
        if (price == PricePerBeerCents)
        {
            return;
        }

        // Everyone pays the same (FR-291).
        if (hasBeers)
        {
            throw new OrganizationException(
                OrganizationError.PriceLocked, "The price cannot change once there are beers registered or waiting for payment.");
        }

        if (price is not null && !canCharge)
        {
            throw PaymentAccountRequired();
        }

        PricePerBeerCents = price;
    }

    private static OrganizationException PaymentAccountRequired() => new(
        OrganizationError.PaymentAccountRequired, "A price needs a connected Stripe account that can charge.");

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
