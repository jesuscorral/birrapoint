using BirraPoint.Common.Persistence;
using BirraPoint.Organization.Domain;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.Persistence;

/// <summary>The <c>organization</c> schema: competitions, categories, participants, entries, judges, invitations, judge applications and profiles, and
/// the two import pipelines (FR-076-FR-080). References to other modules
/// (<c>StyleCode</c>) are plain values validated through their contracts, never foreign keys (FR-093).</summary>
internal sealed class OrganizationDbContext(DbContextOptions<OrganizationDbContext> options, SharedTransaction? sharedTransaction = null)
    : BirraPointDbContext(options, DbSchemas.Organization, sharedTransaction)
{
    public DbSet<Competition> Competitions => Set<Competition>();

    public DbSet<Organizer> Organizers => Set<Organizer>();

    public DbSet<StripeWebhookEvent> StripeWebhookEvents => Set<StripeWebhookEvent>();

    public DbSet<CompetitionCategory> CompetitionCategories => Set<CompetitionCategory>();

    public DbSet<CompetitionCategoryStyle> CompetitionCategoryStyles => Set<CompetitionCategoryStyle>();

    public DbSet<Participant> Participants => Set<Participant>();

    public DbSet<BrewerProfile> BrewerProfiles => Set<BrewerProfile>();

    public DbSet<BeerEntry> BeerEntries => Set<BeerEntry>();

    public DbSet<EntryPayment> EntryPayments => Set<EntryPayment>();

    public DbSet<EntryCollaborator> EntryCollaborators => Set<EntryCollaborator>();

    public DbSet<BeerImportBatch> BeerImportBatches => Set<BeerImportBatch>();

    public DbSet<BeerImportRow> BeerImportRows => Set<BeerImportRow>();

    public DbSet<Judge> Judges => Set<Judge>();

    public DbSet<JudgeApplication> JudgeApplications => Set<JudgeApplication>();

    public DbSet<JudgeProfile> JudgeProfiles => Set<JudgeProfile>();

    public DbSet<Invitation> Invitations => Set<Invitation>();

    public DbSet<JudgeImportBatch> JudgeImportBatches => Set<JudgeImportBatch>();

    public DbSet<JudgeImportRow> JudgeImportRows => Set<JudgeImportRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        ApplyConfigurationsOf(modelBuilder, "BirraPoint.Organization.Persistence");
    }
}
