using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Errors;
using BirraPoint.Organization.Integration;
using BirraPoint.Organization.JudgeApplications.Shared;
using BirraPoint.Organization.Persistence;
using BuildingBlocks.Identity;
using FluentValidation;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BirraPoint.Organization.JudgeApplications.Submit;

internal sealed class Handler(
    OrganizationDbContext dbContext, ICurrentUser currentUser, TimeProvider timeProvider,
    IConflictOfInterestChecker conflictChecker, BosFlagRecalculator bosFlagRecalculator)
    : IRequestHandler<Request, Response?>
{
    private const int DisplayNameMaxLength = 200; // matches JudgeApplicationConfiguration.DisplayName

    public async Task<Response?> Handle(Request request, CancellationToken cancellationToken)
    {
        var competitionId = await dbContext.Competitions
            .AsNoTracking()
            .Where(c => c.Slug == request.Slug && c.State != CompetitionState.Draft)
            .Select(c => (Guid?)c.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (competitionId is null)
        {
            return null;
        }

        var applicant = Applicant();

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var competition = (await dbContext.LockCompetitionAsync(competitionId.Value, cancellationToken))!;

        // The profile is shared by the account's applications in every competition, which the competition lock does not
        // order.
        var profileKey = "organization.judge-profile:" + applicant.KeycloakUserId;
        await dbContext.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({profileKey}))", cancellationToken);

        var application = await dbContext.JudgeApplications.SingleOrDefaultAsync(
            a => a.CompetitionId == competition.Id && a.KeycloakUserId == applicant.KeycloakUserId, cancellationToken);
        if (application is not null && application.Status != JudgeApplicationStatus.Withdrawn)
        {
            throw new OrganizationException(OrganizationError.AlreadyApplied, "There is already an application for this competition.");
        }

        await EnsureRegistrationTakesJudgesAsync(competition, cancellationToken);

        var now = timeProvider.GetUtcNow();
        var data = new JudgeData(
            Clean(request.BjcpRank), Clean(request.BjcpId), Clean(request.PreferredCategory), Clean(request.Preferences),
            AllergiesBody.ToDeclaration(request.Allergies, now));
        if (application is null)
        {
            application = new JudgeApplication(competition.Id, applicant, data, now);
            dbContext.JudgeApplications.Add(application);
        }
        else
        {
            application.Resubmit(applicant, data, now);
        }

        await SaveProfileAsync(applicant.KeycloakUserId, data, cancellationToken);
        var (judgeId, ownedBefore) = await AcceptIfAlreadyAJudgeAsync(application, now, cancellationToken);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new OrganizationException(OrganizationError.AlreadyApplied, "There is already an application for this competition.");
        }

        // Linking changes which beers the judge owns (FR-248), and with that their Best of Show flags (FR-226).
        if (judgeId is { } id)
        {
            var ownedAfter = await conflictChecker.GetEntriesOwnedByJudgesAsync(competition.Id, [id], cancellationToken);
            await bosFlagRecalculator.RecalculateAsync(
                competition.Id, ownedBefore.Concat(ownedAfter[id]).ToHashSet(), cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        return new Response(application.Id, application.Status);
    }

    private ApplicantAccount Applicant()
    {
        var email = currentUser.Email?.Trim();
        if (string.IsNullOrEmpty(email))
        {
            throw new ValidationException([new ValidationFailure("Email", "The account has no email address.")]);
        }

        var name = currentUser.Name?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            name = email.Split('@')[0];
        }

        return new ApplicantAccount(
            currentUser.Sub, email, name.Length > DisplayNameMaxLength ? name[..DisplayNameMaxLength] : name);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task EnsureRegistrationTakesJudgesAsync(Competition competition, CancellationToken cancellationToken)
    {
        var registrationState = await dbContext.RegistrationStateAsync(competition, timeProvider, cancellationToken);
        if (!registrationState.IsWindowOpen())
        {
            throw OrganizationException.RegistrationClosed(registrationState, "Registration is not open to judges.");
        }
    }

    private async Task SaveProfileAsync(string sub, JudgeData data, CancellationToken cancellationToken)
    {
        var profile = await dbContext.JudgeProfiles.SingleOrDefaultAsync(p => p.KeycloakUserId == sub, cancellationToken);
        if (profile is null)
        {
            dbContext.JudgeProfiles.Add(new JudgeProfile(sub, data));
        }
        else
        {
            profile.Update(data);
        }
    }

    /// <summary>A person the organizer had already added is accepted from the start: by account, or by an email the
    /// token proves.</summary>
    private async Task<(Guid? JudgeId, IReadOnlySet<Guid> OwnedBefore)> AcceptIfAlreadyAJudgeAsync(
        JudgeApplication application, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var judge = await dbContext.FindByAccountAsync(application, cancellationToken);
        if (judge is null && currentUser.EmailVerified)
        {
            judge = await dbContext.FindByEmailAsync(application, withoutAccountOnly: true, cancellationToken);
        }

        if (judge is null)
        {
            return (null, new HashSet<Guid>());
        }

        var owned = await conflictChecker.GetEntriesOwnedByJudgesAsync(
            application.CompetitionId, [judge.Id], cancellationToken);
        application.AcceptAsExistingJudge(now);
        judge.LinkTo(application);
        return (judge.Id, owned[judge.Id]);
    }
}
