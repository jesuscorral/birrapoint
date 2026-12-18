using BirraPoint.Common.Persistence;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Common.Messaging;

/// <summary>The <c>messaging</c> schema: MassTransit's outbox and inbox tables, shared by every module (ADR-0045,
/// R-108-2). It takes part in the scope's unit of work like any module context (FR-096), so a publish staged here
/// commits with whichever context saves. No module maps these tables.</summary>
public sealed class MessagingDbContext(DbContextOptions<MessagingDbContext> options, SharedTransaction? sharedTransaction = null)
    : BirraPointDbContext(options, DbSchemas.Messaging, sharedTransaction)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();
    }
}

public sealed class MessagingDbContextDesignTimeFactory : DesignTimeDbContextFactory<MessagingDbContext>
{
    protected override MessagingDbContext Create(DbContextOptions<MessagingDbContext> options) => new(options);
}
