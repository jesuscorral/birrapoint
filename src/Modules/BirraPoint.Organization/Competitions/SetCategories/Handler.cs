using BirraPoint.Organization.Competitions.Shared;
using BirraPoint.Organization.Competitions.Shared.Dtos;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Competitions.SetCategories;

internal sealed class Handler(OrganizationDbContext dbContext, ICurrentUser currentUser)
    : IRequestHandler<Request, CompetitionCategoriesDto?>
{
    public async Task<CompetitionCategoriesDto?> Handle(Request request, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // The same row lock a registration takes, so no beer can join a category while it is being removed.
        var competition = await dbContext.LockOwnedCompetitionAsync(request.CompetitionId, currentUser.Sub, cancellationToken);

        if (competition is null)
        {
            return null;
        }

        var current = await dbContext.CompetitionCategories
            .Include(category => category.Styles)
            .Where(category => category.CompetitionId == competition.Id)
            .ToListAsync(cancellationToken);

        var inUse = await dbContext.BeerEntries
            .Where(e => e.CompetitionId == competition.Id && e.CompetitionCategoryId != null && e.Status == BeerEntryStatus.Registered)
            .Select(e => new { CategoryId = e.CompetitionCategoryId!.Value, e.StyleCode })
            .Distinct()
            .ToListAsync(cancellationToken);

        var categories = competition.SetCategories(
            [.. request.Categories.Select(item => new CategoryDraft(item.Name, item.DisplayOrder, item.StyleCodes))],
            current,
            [.. inUse.Select(use => new CategoryStyleUse(use.CategoryId, use.StyleCode))]);

        // A withdrawn beer does not hold a category; it keeps its style and loses the link (FR-272).
        var removed = current.Except(categories).ToList();
        var removedIds = removed.Select(category => (Guid?)category.Id).ToList();
        var withdrawn = await dbContext.BeerEntries
            .Where(e => e.CompetitionId == competition.Id && e.Status == BeerEntryStatus.Withdrawn
                && removedIds.Contains(e.CompetitionCategoryId))
            .ToListAsync(cancellationToken);
        foreach (var entry in withdrawn)
        {
            entry.CompetitionCategoryId = null;
        }

        dbContext.CompetitionCategories.RemoveRange(removed);
        dbContext.CompetitionCategories.AddRange(categories.Except(current));

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await CompetitionCategoryProjection.LoadAsync(dbContext, competition.Id, cancellationToken);
    }
}
