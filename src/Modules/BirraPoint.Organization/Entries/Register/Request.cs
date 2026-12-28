using BirraPoint.Common.Modules;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Entries.Shared;
using BuildingBlocks.Identity;
using FluentValidation;

namespace BirraPoint.Organization.Entries.Register;

internal sealed record BrewerBody(string? FullName, string? AcceMemberNumber, DateOnly? DateOfBirth, string? Phone);

internal sealed record ConsentBody(bool Accepted, string? Version);

/// <summary>One registration form (FR-235 to FR-244). Returns null for an unknown slug.</summary>
/// <remarks><c>PricePerBeerCents</c> is the price the brewer saw. It only serves to refuse the form when it is no longer the
/// current one; the amount never comes from it (FR-294).</remarks>
internal sealed record Request(
    string? Slug,
    Guid SubmissionId,
    BrewerBody? Brewer,
    IReadOnlyList<BeerBody>? Beers,
    ConsentBody? Consent,
    int? PricePerBeerCents = null) : ICommand<Response?>;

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
}
