using BirraPoint.Common.Modules;
using BirraPoint.Organization.Domain;
using BuildingBlocks.Identity;
using FluentValidation;

namespace BirraPoint.Organization.Entries.Register;

internal sealed record BrewerBody(string? FullName, string? AcceMemberNumber, DateOnly? DateOfBirth, string? Phone);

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
    IReadOnlyList<string?>? CollaboratorEmails);

internal sealed record ConsentBody(bool Accepted, string? Version);

/// <summary>One registration form (FR-235 to FR-244). Returns null for an unknown slug.</summary>
internal sealed record Request(
    string? Slug,
    Guid SubmissionId,
    BrewerBody? Brewer,
    IReadOnlyList<BeerBody>? Beers,
    ConsentBody? Consent) : ICommand<Response?>;

/// <summary>The checks that need no stored data. Whether each category and style are offered by the competition is
/// decided by the handler, under the competition's lock.</summary>
internal sealed class Validator : AbstractValidator<Request>
{
    public Validator(ICurrentUser currentUser, TimeProvider timeProvider)
    {
        RuleFor(c => c.SubmissionId).NotEmpty();

        RuleFor(c => c.Brewer).NotNull();
        When(c => c.Brewer is not null, () =>
        {
            RuleFor(c => c.Brewer!.FullName).NotEmpty().MaximumLength(EntryRules.FullNameMaxLength);
            RuleFor(c => c.Brewer!.AcceMemberNumber).MaximumLength(EntryRules.AcceMemberNumberMaxLength);
            RuleFor(c => c.Brewer!.Phone).MaximumLength(EntryRules.PhoneMaxLength);
        });

        RuleFor(c => c.Beers)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(beers => beers!.Count <= EntryRules.MaxBeersPerForm)
            .WithMessage($"A form takes at most {EntryRules.MaxBeersPerForm} beers.");
        RuleForEach(c => c.Beers).NotNull().SetValidator(new BeerValidator(currentUser, timeProvider));

        RuleFor(c => c.Consent).NotNull();
        When(c => c.Consent is not null, () =>
        {
            RuleFor(c => c.Consent!.Accepted).Equal(true).WithMessage("The privacy text must be accepted.");
            RuleFor(c => c.Consent!.Version)
                .Equal(PrivacyText.CurrentVersion)
                .WithMessage("The privacy text has changed: reload the page and accept it again.");
        });
    }

    private sealed class BeerValidator : AbstractValidator<BeerBody>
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
}
