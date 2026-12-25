using BirraPoint.Common.Modules;
using BirraPoint.Contracts.Catalog;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Import.Shared.Dtos;
using BirraPoint.Organization.Persistence;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Import.EditBeerRow;

/// <summary>Full-replace editable row shape (contracts/rest-api.md §Entry Import) — mirrors
/// <see cref="BeerImportRowDataDto"/> minus the read-only raw <c>Category</c>/<c>Style</c> cell text,
/// which stays whatever the file originally parsed.</summary>
internal sealed record Body(
    string? ParticipantName,
    string? ParticipantEmail,
    string? AcceMemberNumber,
    DateOnly? DateOfBirth,
    string? Phone,
    Guid? CompetitionCategoryId,
    string? StyleCode,
    DateTimeOffset? SubmittedAt,
    decimal? AbvPercent,
    DateOnly? BrewDate,
    DateOnly? BottlingDate,
    string? Malts,
    string? Hops,
    string? Yeast,
    string? OtherIngredients,
    string? EntryInstructions,
    string? BeerName);

/// <summary>Returns null when not found or not owned by the caller — endpoint maps that to a plain 404.</summary>
internal sealed record Request(Guid CompetitionId, Guid ImportId, int RowNumber, Body Row)
    : ICommand<BeerImportRowDto?>;

/// <summary>
/// ParticipantName/AbvPercent/SubmittedAt have no "unresolved" resolution workflow the way
/// category/style do (data-model.md §BeerImportRow) — a missing/malformed value here is simply a bad
/// request, mirroring SubmitEvaluationCommandValidator's NotNull checks. ParticipantEmail and the
/// category/style references are deliberately NOT required here: an incomplete edit is allowed to
/// save (Status recomputes to Invalid) so the organizer can make partial progress across several
/// saves on the Mapping &amp; Correction screen.
/// </summary>
internal sealed class Validator : AbstractValidator<Request>
{
    public Validator(OrganizationDbContext dbContext, IStyleCatalog styleCatalog)
    {
        RuleFor(c => c.Row).NotNull();

        When(c => c.Row is not null, () =>
        {
            RuleFor(c => c.Row.ParticipantName).NotEmpty().MaximumLength(EntryRules.FullNameMaxLength);
            RuleFor(c => c.Row.ParticipantEmail).MaximumLength(EntryRules.EmailMaxLength);
            RuleFor(c => c.Row.AcceMemberNumber).MaximumLength(EntryRules.AcceMemberNumberMaxLength);
            RuleFor(c => c.Row.Phone).MaximumLength(EntryRules.PhoneMaxLength);
            RuleFor(c => c.Row.AbvPercent).NotNull().InclusiveBetween(EntryRules.MinAbvPercent, EntryRules.MaxAbvPercent);
            RuleFor(c => c.Row.SubmittedAt).NotNull();
            RuleFor(c => c.Row.Malts).MaximumLength(EntryRules.TextMaxLength);
            RuleFor(c => c.Row.Hops).MaximumLength(EntryRules.TextMaxLength);
            RuleFor(c => c.Row.Yeast).MaximumLength(EntryRules.TextMaxLength);
            RuleFor(c => c.Row.OtherIngredients).MaximumLength(EntryRules.TextMaxLength);
            RuleFor(c => c.Row.EntryInstructions).MaximumLength(EntryRules.TextMaxLength);
            RuleFor(c => c.Row.BeerName).MaximumLength(EntryRules.BeerNameMaxLength);

            RuleFor(c => c)
                .MustAsync(async (command, cancellationToken) =>
                    command.Row.CompetitionCategoryId is null
                    || await dbContext.CompetitionCategories.AnyAsync(
                        category => category.Id == command.Row.CompetitionCategoryId && category.CompetitionId == command.CompetitionId,
                        cancellationToken))
                .WithName(nameof(Body.CompetitionCategoryId))
                .WithMessage("CompetitionCategoryId does not belong to this competition.");

            RuleFor(c => c)
                .MustAsync(async (command, cancellationToken) =>
                    string.IsNullOrEmpty(command.Row.StyleCode)
                    || (await styleCatalog.GetByCodesAsync([command.Row.StyleCode], cancellationToken)).ContainsKey(command.Row.StyleCode))
                .WithName(nameof(Body.StyleCode))
                .WithMessage(c => $"Style code '{c.Row.StyleCode}' does not exist in the BJCP 2021 catalog.");
        });
    }
}
