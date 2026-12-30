using BirraPoint.Common.Messaging;
using BirraPoint.Common.Security;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Keycloak.Admin;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BirraPoint.Organization.Accounts.Jobs;

/// <summary>
/// Deletes the account of an erased person, or only its judge and brewer roles when it is an organizer's. The bus gives up
/// after some attempts and this must not (FR-353), so while Keycloak fails the message is published again for later. Once
/// it is done it comes back when no token can be valid, to forget the account id. Every step can be repeated.
/// </summary>
internal sealed partial class CloseErasedAccountConsumer(
    OrganizationDbContext dbContext, IKeycloakAdminClient keycloak, IOutboxPublisher background, TimeProvider timeProvider,
    ILogger<CloseErasedAccountConsumer> logger)
    : IConsumer<CloseErasedAccount>
{
    private static readonly TimeSpan NextTry = TimeSpan.FromMinutes(5);

    private static readonly string[] ErasedRoles = [Policies.Judge, Policies.Brewer];

    public async Task Consume(ConsumeContext<CloseErasedAccount> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var cancellationToken = context.CancellationToken;
        var erasure = await dbContext.AccountErasures.SingleOrDefaultAsync(e => e.Id == context.Message.ErasureId, cancellationToken);
        if (erasure?.KeycloakUserId is not { } account)
        {
            return;
        }

        if (erasure.AccountClosedAt is null)
        {
            if (!await TryCloseAsync(erasure, account, cancellationToken))
            {
                await background.PublishAsync(context.Message, NextTry, cancellationToken);
                await dbContext.SaveChangesAsync(cancellationToken);
                return;
            }

            erasure.AccountClosed(timeProvider.GetUtcNow());
        }

        if (erasure.ForgetAccount(timeProvider.GetUtcNow()) is { } left)
        {
            await background.PublishAsync(context.Message, left, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<bool> TryCloseAsync(AccountErasure erasure, string account, CancellationToken cancellationToken)
    {
        try
        {
            // The role can be newer than the token that the person used to erase (FR-352).
            if (!erasure.KeepsAccount && await keycloak.HasRealmRoleAsync(account, Policies.Organizer, cancellationToken))
            {
                erasure.KeepAccount();
            }

            await (erasure.KeepsAccount
                ? keycloak.RemoveRealmRolesAsync(account, ErasedRoles, cancellationToken)
                : keycloak.DeleteUserAsync(account, cancellationToken));
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The message of the exception can carry the address of the user, so only its type is logged (FR-361).
            LogNotClosed(erasure.Id, exception.GetType().Name);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The account of erasure {ErasureId} could not be closed ({Reason}). It is tried again later.")]
    private partial void LogNotClosed(Guid erasureId, string reason);
}
