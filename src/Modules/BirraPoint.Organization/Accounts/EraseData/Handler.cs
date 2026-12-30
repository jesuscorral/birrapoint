using BirraPoint.Organization.Accounts.Shared;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Entries.Shared;
using BirraPoint.Organization.EntryPayments.Shared;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Accounts.EraseData;

/// <summary>
/// Erases the caller's personal data in one transaction, or refuses and changes nothing (FR-354, FR-355). The pages of
/// their pending payments are closed before it, so nobody waits for the provider while rows are locked. The locks are taken
/// in the order of the forms: competitions, then the account's own. A form that got in first can have added a competition
/// that is not locked: then it starts again.
/// </summary>
internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, ErasureScope scope, PaymentCanceller canceller,
    PersonEraser eraser, TimeProvider timeProvider)
    : IRequestHandler<Request, Unit>
{
    private const int Rounds = 5;

    public async Task<Unit> Handle(Request request, CancellationToken cancellationToken)
    {
        for (var round = 0; round < Rounds; round++)
        {
            var known = await scope.ReadAsync(currentUser.Sub, cancellationToken);
            await EnsureNotBlockedAsync(known, cancellationToken);
            var closedPages = await ClosePagesAsync(cancellationToken);
            if (await TryEraseAsync([.. known.Select(p => p.CompetitionId)], closedPages, cancellationToken))
            {
                return Unit.Value;
            }

            // What was read before the locks must not be reused.
            dbContext.ChangeTracker.Clear();
        }

        throw new OrganizationException(OrganizationError.ConcurrentEdit, "The account is being used at the same time.");
    }

    private async Task<bool> TryEraseAsync(
        IReadOnlyList<Guid> competitionIds, IReadOnlyDictionary<Guid, string?> closedPages, CancellationToken cancellationToken)
    {
        var sub = currentUser.Sub;
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        foreach (var id in competitionIds.Order())
        {
            await dbContext.LockCompetitionAsync(id, cancellationToken);
        }

        await dbContext.LockJudgeProfileAsync(sub, cancellationToken);
        await dbContext.LockBrewerProfileAsync(sub, cancellationToken);

        // Pressed twice: the first one did it.
        if (await dbContext.IsErasedAsync(sub, cancellationToken))
        {
            return true;
        }

        var participations = await scope.ReadAsync(sub, cancellationToken);
        if (participations.Any(p => !competitionIds.Contains(p.CompetitionId)))
        {
            // Explicit, because the scope goes on with another transaction.
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        await EnsureNotBlockedAsync(participations, cancellationToken);
        var keepsAccount = await scope.KeepsAccountAsync(sub, currentUser.Roles, cancellationToken);
        await eraser.EraseAsync(
            new ErasedPerson(sub, currentUser.Email, keepsAccount), participations, closedPages, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task EnsureNotBlockedAsync(IReadOnlyList<Participation> participations, CancellationToken cancellationToken)
    {
        var blocks = await scope.BlockedByAsync(participations, cancellationToken);
        if (blocks.Count > 0)
        {
            throw OrganizationException.ErasureBlocked(blocks);
        }
    }

    /// <summary>The page that each pending payment had when it was closed. A payment made just before is also cancelled: its
    /// notification will leave it to be returned (FR-318).</summary>
    private async Task<Dictionary<Guid, string?>> ClosePagesAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var pending = await dbContext.PaymentsOf(currentUser.Sub)
            .AsNoTracking()
            .Where(p => p.Status == EntryPaymentStatus.Pending)
            .ToListAsync(cancellationToken);
        var closed = new Dictionary<Guid, string?>();
        foreach (var payment in pending.Where(p => p.StatusAt(now) == EntryPaymentStatus.Pending))
        {
            await canceller.ClosePageAsync(payment, cancellationToken);
            closed[payment.Id] = payment.CheckoutId;
        }

        return closed;
    }
}
