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
        var competition = await dbContext.Competitions
            .FirstOrDefaultAsync(c => c.Id == request.CompetitionId && c.CreatedByUserId == currentUser.Sub, cancellationToken);

        if (competition is null)
        {
            return null;
        }

        var categories = competition.SetCategories(
            [.. request.Categories.Select(item => new CategoryDraft(item.Name, item.DisplayOrder, item.StyleCodes))]);

        var existingCategories = await dbContext.CompetitionCategories
            .Where(category => category.CompetitionId == competition.Id)
            .ToListAsync(cancellationToken);

        dbContext.CompetitionCategories.RemoveRange(existingCategories);

        dbContext.CompetitionCategories.AddRange(categories);

        await dbContext.SaveChangesAsync(cancellationToken);

        return await CompetitionCategoryProjection.LoadAsync(dbContext, competition.Id, cancellationToken);
    }
}
