using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Entries.Shared;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.JudgeApplications.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Audit;
using BuildingBlocks.Identity;
using MediatR;

namespace BirraPoint.Organization.Entries.Withdraw;

internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, IEntryTableAssignments tableAssignments,
    IAuditWriter auditWriter, TimeProvider timeProvider)
    : IRequestHandler<Request, bool>
{
    public async Task<bool> Handle(Request request, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        if (await dbContext.LockOwnEntryAsync(currentUser.Sub, request.EntryId, cancellationToken) is not var (competition, entry))
        {
            return false;
        }

        // Pressed twice: nothing to do, whatever the competition's state is by now.
        if (entry.Status == BeerEntryStatus.Withdrawn)
        {
            return true;
        }

        // Its page could still be paid, and it is paid together with the other beers of the form (FR-303).
        var status = entry.StatusAt(timeProvider.GetUtcNow());
        if (status == BeerEntryStatus.PendingPayment)
        {
            throw OrganizationException.EntryLocked(EntryLock.PaymentPending);
        }

        var registration = await dbContext.RegistrationStateAsync(competition, timeProvider, cancellationToken);
        var seated = await tableAssignments.GetByEntryAsync(competition.Id, [entry.Id], cancellationToken);
        if (EntryLock.ReasonFor(status, registration, seated.ContainsKey(entry.Id)) is { } reason)
        {
            throw OrganizationException.EntryLocked(reason);
        }

        entry.Withdraw();
        auditWriter.Record("BeerEntryWithdrawn", nameof(BeerEntry), entry.Id.ToString());
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
