using BirraPoint.Common.Domain;
using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Errors;

namespace BirraPoint.Organization.Domain;

/// <summary>
/// One account's application to judge one competition, with its own copy of the judge data (FR-216, ADR-0051). It is
/// kept apart from <see cref="Judge"/>, which only ever means an accepted judge. Moves: Pending to Accepted, Rejected or
/// Withdrawn; Accepted and Rejected swap until the evaluation starts; Withdrawn goes back to Pending by applying again.
/// </summary>
internal class JudgeApplication : Entity
{
    // For EF Core only.
    private JudgeApplication()
    {
    }

    public JudgeApplication(Guid competitionId, ApplicantAccount applicant, JudgeData data, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(applicant);
        CompetitionId = competitionId;
        KeycloakUserId = applicant.KeycloakUserId;
        Send(applicant, data, now);
    }

    public Guid CompetitionId { get; private set; }

    public string KeycloakUserId { get; private set; } = string.Empty;

    public string Email { get; private set; } = string.Empty;

    public string DisplayName { get; private set; } = string.Empty;

    public string? BjcpRank { get; private set; }

    public string? BjcpId { get; private set; }

    public string? PreferredCategory { get; private set; }

    public string? Preferences { get; private set; }

    public AllergyDeclaration? Allergies { get; private set; }

    public JudgeApplicationStatus Status { get; private set; }

    public DateTimeOffset SubmittedAt { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    /// <summary>Whether the judges of the competition are already chosen: the evaluation has started (FR-221).</summary>
    public static bool SelectionClosed(CompetitionState competitionState) =>
        competitionState is not (CompetitionState.Draft or CompetitionState.Active);

    /// <summary>Sends a withdrawn application again; any other one already counts (FR-217).</summary>
    public void Resubmit(ApplicantAccount applicant, JudgeData data, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(applicant);
        if (Status != JudgeApplicationStatus.Withdrawn)
        {
            throw new OrganizationException(OrganizationError.AlreadyApplied, "There is already an application for this competition.");
        }

        Send(applicant, data, now);
    }

    /// <summary>Corrects or clears the declaration of a pending or accepted application until the evaluation starts
    /// (FR-255).</summary>
    public void SetAllergies(AllergyDeclaration? allergies, CompetitionState competitionState)
    {
        if (SelectionClosed(competitionState))
        {
            throw new OrganizationException(
                OrganizationError.SelectionFrozen, "The judges are chosen: the evaluation of this competition has started.");
        }

        if (Status is not (JudgeApplicationStatus.Pending or JudgeApplicationStatus.Accepted))
        {
            throw new OrganizationException(
                OrganizationError.InvalidStateTransition, $"An application in status {Status} cannot be corrected.");
        }

        Allergies = allergies;
    }

    /// <summary>Only a pending application can be withdrawn (FR-219).</summary>
    public void Withdraw()
    {
        if (Status != JudgeApplicationStatus.Pending)
        {
            throw new OrganizationException(
                OrganizationError.InvalidStateTransition, $"An application in status {Status} cannot be withdrawn.");
        }

        Status = JudgeApplicationStatus.Withdrawn;
    }

    /// <summary>The organizer's decision (FR-220, FR-221). Returns <c>false</c> when it is the current one, so nothing
    /// changes and nothing is announced. The selection is frozen once the evaluation starts.</summary>
    public bool Decide(JudgeApplicationStatus decision, CompetitionState competitionState, DateTimeOffset now)
    {
        if (decision is not (JudgeApplicationStatus.Accepted or JudgeApplicationStatus.Rejected))
        {
            throw new ArgumentOutOfRangeException(nameof(decision), decision, "A decision accepts or rejects.");
        }

        if (SelectionClosed(competitionState))
        {
            throw new OrganizationException(
                OrganizationError.SelectionFrozen, "The judges are chosen: the evaluation of this competition has started.");
        }

        if (Status == JudgeApplicationStatus.Withdrawn)
        {
            throw new OrganizationException(OrganizationError.InvalidStateTransition, "The application was withdrawn.");
        }

        if (Status == decision)
        {
            return false;
        }

        Status = decision;
        DecidedAt = ToMicroseconds(now);
        Raise(new JudgeApplicationDecided(Id, DecidedAt.Value));
        return true;
    }

    /// <summary>Leaves the row without the person (FR-349). While the judges are still being chosen it also stops counting
    /// (FR-356).</summary>
    public void Erase(CompetitionState competitionState)
    {
        if (!SelectionClosed(competitionState) && Status is JudgeApplicationStatus.Pending or JudgeApplicationStatus.Accepted)
        {
            Status = JudgeApplicationStatus.Withdrawn;
        }

        KeycloakUserId = ErasedIdentity.NewAccountId();
        Email = ErasedIdentity.NewEmail();
        DisplayName = ErasedIdentity.JudgeName;
        BjcpRank = null;
        BjcpId = null;
        PreferredCategory = null;
        Preferences = null;
        Allergies = null;
    }

    private void Send(ApplicantAccount applicant, JudgeData data, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(data);
        Email = applicant.Email;
        DisplayName = applicant.DisplayName;
        BjcpRank = data.BjcpRank;
        BjcpId = data.BjcpId;
        PreferredCategory = data.PreferredCategory;
        Preferences = data.Preferences;
        Allergies = data.Allergies;
        Status = JudgeApplicationStatus.Pending;
        SubmittedAt = ToMicroseconds(now);
        DecidedAt = null;
    }

    /// <summary>Postgres <c>timestamptz</c> keeps microseconds: the value read back must equal the one published in the
    /// decision message.</summary>
    private static DateTimeOffset ToMicroseconds(DateTimeOffset value) => value.AddTicks(-(value.Ticks % 10));
}
