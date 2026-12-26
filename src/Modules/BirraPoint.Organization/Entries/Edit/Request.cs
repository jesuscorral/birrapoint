using BirraPoint.Common.Modules;
using BirraPoint.Organization.Entries.Shared;
using BuildingBlocks.Identity;
using FluentValidation;

namespace BirraPoint.Organization.Entries.Edit;

/// <summary>Replaces one of the caller's beers (FR-267), based on the version they loaded (FR-268). Null when the account
/// has no such beer.</summary>
internal sealed record Request(
    Guid EntryId,
    int? Version,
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
    IReadOnlyList<string?>? CollaboratorEmails) : IBeerFields, ICommand<EntryResponse?>;

internal sealed class Validator : AbstractValidator<Request>
{
    public Validator(ICurrentUser currentUser, TimeProvider timeProvider)
    {
        RuleFor(c => c.Version).NotNull();
        Include(new BeerValidator(currentUser, timeProvider));
    }
}
