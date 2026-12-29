using BirraPoint.Common.Persistence;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.JudgeApplications.Shared;

/// <summary>The judge record an application stands for: the one of its account (FR-328).</summary>
internal static class ApplicantJudges
{
    public static Task<Judge?> FindByAccountAsync(
        this OrganizationDbContext dbContext, JudgeApplication application, CancellationToken cancellationToken) =>
        dbContext.Judges.FirstOrDefaultAsync(
            j => j.CompetitionId == application.CompetitionId && j.KeycloakUserId == application.KeycloakUserId,
            cancellationToken);

    /// <summary>The address is unique among the judges of a competition, and two accounts can carry the same one.</summary>
    public static Task<bool> IsEmailTakenAsync(
        this OrganizationDbContext dbContext, JudgeApplication application, CancellationToken cancellationToken)
    {
        // Case-insensitive, evaluated in PostgreSQL (see LikePattern).
        var email = LikePattern.Escape(application.Email);
        return dbContext.Judges.AnyAsync(
            j => j.CompetitionId == application.CompetitionId && EF.Functions.ILike(j.Email, email, LikePattern.EscapeCharacter),
            cancellationToken);
    }

    /// <summary>The judge of the application, locked until the transaction ends: a table being saved with them waits, or is
    /// waited for (FR-221).</summary>
    public static async Task<Judge?> LockByAccountAsync(
        this OrganizationDbContext dbContext, JudgeApplication application, CancellationToken cancellationToken)
    {
        // Lock first, read afterwards: EF cannot materialize a judge from FromSql, as it expects other column names for
        // the allergy declaration than the ones mapped.
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM organization.\"Judges\" WHERE \"CompetitionId\" = {application.CompetitionId} AND \"KeycloakUserId\" = {application.KeycloakUserId} FOR UPDATE",
            cancellationToken);
        return await dbContext.FindByAccountAsync(application, cancellationToken);
    }
}
