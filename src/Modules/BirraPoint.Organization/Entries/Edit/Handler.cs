using BirraPoint.Contracts.Catalog;
using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Entries.Shared;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.Integration;
using BirraPoint.Organization.JudgeApplications.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Audit;
using BuildingBlocks.Identity;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Entries.Edit;

internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, IStyleCatalog styleCatalog,
    IEntryTableAssignments tableAssignments, BosFlagRecalculator bosFlagRecalculator, IAuditWriter auditWriter,
    TimeProvider timeProvider)
    : IRequestHandler<Request, EntryResponse?>
{
    public async Task<EntryResponse?> Handle(Request request, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        if (await dbContext.LockOwnEntryAsync(currentUser.Sub, request.EntryId, cancellationToken) is not var (competition, entry))
        {
            return null;
        }

        var registration = await dbContext.RegistrationStateAsync(competition, timeProvider, cancellationToken);
        var seated = await tableAssignments.GetByEntryAsync(competition.Id, [entry.Id], cancellationToken);
        if (EntryLock.ReasonFor(entry.StatusAt(timeProvider.GetUtcNow()), registration, seated.ContainsKey(entry.Id)) is { } reason)
        {
            throw OrganizationException.EntryLocked(reason);
        }

        if (entry.Version != request.Version)
        {
            throw new OrganizationException(OrganizationError.ConcurrentEdit, "This beer changed since it was loaded.");
        }

        var offered = await dbContext.OfferedStylesAsync(competition.Id, cancellationToken);
        var failures = offered.Check(request, string.Empty).ToList();
        if (failures.Count > 0)
        {
            throw new ValidationException(failures);
        }

        var participantEmail = await dbContext.Participants
            .Where(p => p.Id == entry.ParticipantId)
            .Select(p => p.Email)
            .SingleAsync(cancellationToken);
        var before = entry.Collaborators.ToList();
        var changed = entry.Edit(BeerInput.From(request, [currentUser.Email, participantEmail]));

        // New rows carry their key already, so they are added explicitly or they would be taken for existing ones.
        dbContext.EntryCollaborators.AddRange(entry.Collaborators.Except(before));

        // Field names only: the values can hold other people's addresses (FR-274).
        auditWriter.Record("BeerEntryEdited", nameof(BeerEntry), entry.Id.ToString(), after: new { ChangedFields = changed });
        await dbContext.SaveChangesAsync(cancellationToken);

        // The collaborators decide the Best of Show mark (FR-270).
        await bosFlagRecalculator.RecalculateAsync(competition.Id, [entry.Id], cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var views = await dbContext.EntryViewsAsync(
            styleCatalog, tableAssignments, competition.Id, registration, [entry], timeProvider.GetUtcNow(), cancellationToken);
        return views[0];
    }
}
