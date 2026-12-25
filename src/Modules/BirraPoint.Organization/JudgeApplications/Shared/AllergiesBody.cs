using BirraPoint.Organization.Domain;
using FluentValidation;

namespace BirraPoint.Organization.JudgeApplications.Shared;

internal sealed record AllergyConsentBody(bool Accepted, string? Version);

/// <summary>The allergies as sent by a judge (contracts/rest-api.md §Judge applications). Allergens arrive as text so an
/// unknown one is a validation error. No message repeats what was sent: it is health data (FR-260).</summary>
internal sealed record AllergiesBody(IReadOnlyList<string?>? Allergens, string? Other, AllergyConsentBody? Consent)
{
    private bool DeclaresSomething => Allergens is { Count: > 0 } || !string.IsNullOrWhiteSpace(Other);

    /// <summary>Call after validation. <c>null</c> when nothing is declared.</summary>
    public static AllergyDeclaration? ToDeclaration(AllergiesBody? body, DateTimeOffset now)
    {
        if (body is null)
        {
            return null;
        }

        var version = body.Consent is { Accepted: true } consent ? consent.Version : null;
        return AllergyDeclaration.Create(
            (body.Allergens ?? []).Select(name => Enum.Parse<Allergen>(name!)), body.Other, version, now);
    }

    internal sealed class Validator : AbstractValidator<AllergiesBody>
    {
        private static readonly HashSet<string> Names = new(Enum.GetNames<Allergen>(), StringComparer.Ordinal);

        public Validator()
        {
            RuleFor(a => a.Allergens)
                .Must(allergens => allergens is null
                    || (allergens.All(name => name is not null && Names.Contains(name))
                        && allergens.Distinct(StringComparer.Ordinal).Count() == allergens.Count))
                .WithMessage("Each allergen must be one of the list, once.");
            RuleFor(a => a.Other)
                .Must(other => other is null || other.Trim().Length <= AllergyDeclaration.OtherMaxLength)
                .WithMessage($"The text takes at most {AllergyDeclaration.OtherMaxLength} characters.");

            When(a => a.DeclaresSomething, () =>
            {
                RuleFor(a => a.Consent)
                    .Must(consent => consent is { Accepted: true })
                    .OverridePropertyName("Consent.Accepted")
                    .WithMessage("Declaring allergies needs your consent.");
                RuleFor(a => a.Consent)
                    .Must(consent => consent is null || string.Equals(consent.Version, AllergyConsentText.CurrentVersion, StringComparison.Ordinal))
                    .OverridePropertyName("Consent.Version")
                    .WithMessage("The consent text has changed: reload the page and accept it again.");
            });
        }
    }
}
