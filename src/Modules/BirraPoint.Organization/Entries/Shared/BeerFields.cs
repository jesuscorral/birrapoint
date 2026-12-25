using BirraPoint.Organization.Domain;
using BuildingBlocks.Identity;
using FluentValidation;

namespace BirraPoint.Organization.Entries.Shared;

/// <summary>What a brewer gives about one beer, on the registration form and when editing it (FR-267).</summary>
internal interface IBeerFields
{
    string? BeerName { get; }
    Guid? CategoryId { get; }
    string? StyleCode { get; }
    decimal? AbvPercent { get; }
    DateOnly? BrewDate { get; }
    DateOnly? BottlingDate { get; }
    string? Malts { get; }
    string? Hops { get; }
    string? Yeast { get; }
    string? OtherIngredients { get; }
    string? EntryInstructions { get; }
    IReadOnlyList<string?>? CollaboratorEmails { get; }
}

internal sealed record BeerBody(
    string? BeerName,
    Guid? CategoryId,
    string? StyleCode,
    decimal? AbvPercent,
    DateOnly? BrewDate,
    DateOnly? BottlingDate,
    string? Malts,
    string? Hops,
    string? Yeast,
    string? OtherIngredients,
    string? EntryInstructions,
    IReadOnlyList<string?>? CollaboratorEmails) : IBeerFields;

/// <summary>The rules of one beer that need no stored data (FR-237, FR-238).</summary>
internal sealed class BeerValidator : AbstractValidator<IBeerFields>
{
    public BeerValidator(ICurrentUser currentUser, TimeProvider timeProvider)
    {
        RuleFor(b => b.BeerName).NotEmpty().MaximumLength(EntryRules.BeerNameMaxLength);
        // NotEmpty on a nullable Guid rejects only null, so the empty id is refused on its own.
        RuleFor(b => b.CategoryId).NotNull().NotEqual(Guid.Empty);
        RuleFor(b => b.StyleCode).NotEmpty();
        RuleFor(b => b.AbvPercent)
            .NotNull()
            .InclusiveBetween(EntryRules.MinAbvPercent, EntryRules.MaxAbvPercent)
            .Must(abv => abv is null || decimal.Round(abv.Value, 2) == abv.Value)
            .WithMessage("The alcohol content takes at most two decimals.");

        RuleFor(b => b.BrewDate)
            .Must(date => date is null || date <= RegistrationWindow.Today(timeProvider))
            .WithMessage("The brewing date cannot be in the future.");
        RuleFor(b => b.BottlingDate)
            .Must((beer, date) => date is null || beer.BrewDate is null || date >= beer.BrewDate)
            .WithMessage("The bottling date cannot be before the brewing date.");

        RuleFor(b => b.Malts).MaximumLength(EntryRules.TextMaxLength);
        RuleFor(b => b.Hops).MaximumLength(EntryRules.TextMaxLength);
        RuleFor(b => b.Yeast).MaximumLength(EntryRules.TextMaxLength);
        RuleFor(b => b.OtherIngredients).MaximumLength(EntryRules.TextMaxLength);
        RuleFor(b => b.EntryInstructions).MaximumLength(EntryRules.TextMaxLength);

        RuleForEach(b => b.CollaboratorEmails)
            .Must(email => string.IsNullOrWhiteSpace(email)
                || (email.Trim().Length <= EntryRules.EmailMaxLength && EntryRules.IsWellFormedEmail(email.Trim())))
            .WithMessage("This is not a valid email address.");
        RuleFor(b => b.CollaboratorEmails)
            .Must(emails => EntryRules.NormalizeCollaborators(emails, [currentUser.Email]).Count <= EntryRules.MaxCollaboratorsPerBeer)
            .WithMessage($"A beer takes at most {EntryRules.MaxCollaboratorsPerBeer} collaborators.");
    }
}
