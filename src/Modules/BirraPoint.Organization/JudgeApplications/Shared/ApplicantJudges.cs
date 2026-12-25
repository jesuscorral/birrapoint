using BirraPoint.Common.Persistence;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Organization.JudgeApplications.Shared;

/// <summary>The judge record an application stands for: the one of its account, or else the one the organizer had added
/// with the same email (FR-224).</summary>
internal static class ApplicantJudges
{
    public static Task<Judge?> FindByAccountAsync(
        this OrganizationDbContext dbContext, JudgeApplication application, CancellationToken cancellationToken) =>
        dbContext.Judges.FirstOrDefaultAsync(
            j => j.CompetitionId == application.CompetitionId && j.KeycloakUserId == application.KeycloakUserId,
            cancellationToken);

    /// <summary>With <paramref name="withoutAccountOnly"/>, a record already tied to another account is left alone.</summary>
    public static Task<Judge?> FindByEmailAsync(
        this OrganizationDbContext dbContext, JudgeApplication application, bool withoutAccountOnly,
        CancellationToken cancellationToken)
    {
        // Case-insensitive, evaluated in PostgreSQL (see LikePattern).
        var email = LikePattern.Escape(application.Email);
        return dbContext.Judges.FirstOrDefaultAsync(
            j => j.CompetitionId == application.CompetitionId
                && (!withoutAccountOnly || j.KeycloakUserId == null)
                && EF.Functions.ILike(j.Email, email, LikePattern.EscapeCharacter),
            cancellationToken);
    }

    /// <summary>Which of the addresses belong to a pending or rejected application: the organizer decides on those, so
    /// adding the address by hand or by roster creates no judge (FR-220).</summary>
    public static async Task<HashSet<string>> ApplicationEmailsAsync(
        this OrganizationDbContext dbContext, Guid competitionId, IEnumerable<string> emails,
        CancellationToken cancellationToken)
    {
        // Case-insensitive, evaluated in PostgreSQL; ILIKE ANY takes the default escape character (see LikePattern).
        var patterns = emails.Select(LikePattern.Escape).ToArray();
        var found = await dbContext.JudgeApplications
            .AsNoTracking()
            .Where(a => a.CompetitionId == competitionId
                && (a.Status == JudgeApplicationStatus.Pending || a.Status == JudgeApplicationStatus.Rejected)
                && patterns.Any(pattern => EF.Functions.ILike(a.Email, pattern)))
            .Select(a => a.Email)
            .ToListAsync(cancellationToken);

        return new HashSet<string>(found, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Every record that would keep a rejected applicant among the judges, locked until the transaction
    /// ends: a table being saved with one of them waits, or is waited for (FR-221).</summary>
    public static async Task<IReadOnlyList<Judge>> LockRecordsAsync(
        this OrganizationDbContext dbContext, JudgeApplication application, CancellationToken cancellationToken)
    {
        var email = LikePattern.Escape(application.Email);
        var ids = await dbContext.Judges
            .AsNoTracking()
            .Where(j => j.CompetitionId == application.CompetitionId
                && (j.KeycloakUserId == application.KeycloakUserId
                    || (j.KeycloakUserId == null && EF.Functions.ILike(j.Email, email, LikePattern.EscapeCharacter))))
            .Select(j => j.Id)
            .ToArrayAsync(cancellationToken);

        if (ids.Length == 0)
        {
            return [];
        }

        // Lock first, read afterwards: EF cannot materialize a judge from FromSql, as it expects other column names for
        // the allergy declaration than the ones mapped.
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM organization.\"Judges\" WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR UPDATE",
            cancellationToken);
        return await dbContext.Judges.Where(j => ids.Contains(j.Id)).ToListAsync(cancellationToken);
    }
}
