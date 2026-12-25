using BirraPoint.Contracts.Organization;
using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Errors;

namespace BirraPoint.Api.UnitTests.Modules.Organization.Domain;

/// <summary>The moves of a judge application: sending, withdrawing, sending again and the organizer's decision
/// (FR-217, FR-219 to FR-222).</summary>
public sealed class JudgeApplicationTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly ApplicantAccount Account = new("judge-sub", "ana@judges.example", "Ana");
    private static readonly JudgeData Data = new("Certified", "E1234", "IPA", "No sours");

    private static JudgeApplication NewApplication() => new(Guid.NewGuid(), Account, Data, Now);

    private static JudgeApplicationStatus Status(string name) => Enum.Parse<JudgeApplicationStatus>(name);

    private static JudgeApplication InStatus(JudgeApplicationStatus status)
    {
        var application = NewApplication();
        switch (status)
        {
            case JudgeApplicationStatus.Accepted or JudgeApplicationStatus.Rejected:
                application.Decide(status, CompetitionState.Active, Now);
                break;
            case JudgeApplicationStatus.Withdrawn:
                application.Withdraw();
                break;
        }

        application.ClearDomainEvents();
        return application;
    }

    [Fact]
    public void ANewApplicationIsPendingWithTheAccountAndItsData()
    {
        var application = NewApplication();

        Assert.Equal(JudgeApplicationStatus.Pending, application.Status);
        Assert.Equal("judge-sub", application.KeycloakUserId);
        Assert.Equal("ana@judges.example", application.Email);
        Assert.Equal("Ana", application.DisplayName);
        Assert.Equal("Certified", application.BjcpRank);
        Assert.Equal(Now, application.SubmittedAt);
        Assert.Null(application.DecidedAt);
        Assert.Empty(application.DomainEvents);
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Accepted")]
    [InlineData("Rejected")]
    public void OnlyAWithdrawnApplicationCanBeSentAgain(string statusName)
    {
        var status = Status(statusName);
        var application = InStatus(status);

        var error = Assert.Throws<OrganizationException>(() => application.Resubmit(Account, Data, Now));

        Assert.Equal(OrganizationError.AlreadyApplied, error.ErrorType);
        Assert.Equal(status, application.Status);
    }

    [Fact]
    public void SendingAWithdrawnApplicationAgainMakesItPendingWithTheNewData()
    {
        var application = InStatus(JudgeApplicationStatus.Withdrawn);
        var later = Now.AddDays(1);

        application.Resubmit(Account with { DisplayName = "Ana R." }, Data with { BjcpRank = "National" }, later);

        Assert.Equal(JudgeApplicationStatus.Pending, application.Status);
        Assert.Equal("National", application.BjcpRank);
        Assert.Equal("Ana R.", application.DisplayName);
        Assert.Equal(later, application.SubmittedAt);
        Assert.Null(application.DecidedAt);
    }

    [Theory]
    [InlineData("Accepted")]
    [InlineData("Rejected")]
    [InlineData("Withdrawn")]
    public void OnlyAPendingApplicationCanBeWithdrawn(string statusName)
    {
        var status = Status(statusName);
        var application = InStatus(status);

        var error = Assert.Throws<OrganizationException>(application.Withdraw);

        Assert.Equal(OrganizationError.InvalidStateTransition, error.ErrorType);
    }

    [Theory]
    [InlineData(CompetitionState.Draft)]
    [InlineData(CompetitionState.Active)]
    public void ADecisionIsStampedAndAnnouncedOnce(CompetitionState state)
    {
        var application = NewApplication();

        Assert.True(application.Decide(JudgeApplicationStatus.Accepted, state, Now));
        Assert.False(application.Decide(JudgeApplicationStatus.Accepted, state, Now.AddMinutes(1)));

        Assert.Equal(JudgeApplicationStatus.Accepted, application.Status);
        Assert.Equal(Now, application.DecidedAt);
        Assert.Equal([new JudgeApplicationDecided(application.Id, Now)], application.DomainEvents);
    }

    [Theory]
    [InlineData("Accepted", "Rejected")]
    [InlineData("Rejected", "Accepted")]
    public void ADecisionCanBeChangedBeforeTheEvaluation(string fromName, string toName)
    {
        var (from, to) = (Status(fromName), Status(toName));
        var application = InStatus(from);

        Assert.True(application.Decide(to, CompetitionState.Active, Now.AddMinutes(1)));

        Assert.Equal(to, application.Status);
        Assert.Single(application.DomainEvents);
    }

    [Theory]
    [InlineData(CompetitionState.InEvaluation)]
    [InlineData(CompetitionState.Finalized)]
    public void EveryDecisionIsRefusedOnceTheEvaluationStarts(CompetitionState state)
    {
        var application = InStatus(JudgeApplicationStatus.Accepted);

        var error = Assert.Throws<OrganizationException>(() => application.Decide(JudgeApplicationStatus.Accepted, state, Now));

        Assert.Equal(OrganizationError.SelectionFrozen, error.ErrorType);
    }

    [Fact]
    public void AWithdrawnApplicationCannotBeDecided()
    {
        var application = InStatus(JudgeApplicationStatus.Withdrawn);

        var error = Assert.Throws<OrganizationException>(
            () => application.Decide(JudgeApplicationStatus.Accepted, CompetitionState.Active, Now));

        Assert.Equal(OrganizationError.InvalidStateTransition, error.ErrorType);
    }

    [Fact]
    public void AnApplicationOfAnAlreadyAddedJudgeIsAcceptedWithoutAnnouncingADecision()
    {
        var application = NewApplication();

        application.AcceptAsExistingJudge(Now);

        Assert.Equal(JudgeApplicationStatus.Accepted, application.Status);
        Assert.Equal(Now, application.DecidedAt);
        Assert.Empty(application.DomainEvents);
    }

    [Fact]
    public void AJudgeOfAnotherAccountCannotBeLinkedToAnApplication()
    {
        var application = NewApplication();
        var judge = new Judge
        {
            CompetitionId = application.CompetitionId,
            Email = application.Email,
            DisplayName = "Other",
            KeycloakUserId = "another-sub",
        };

        Assert.Throws<InvalidOperationException>(() => judge.LinkTo(application));

        Assert.Equal("another-sub", judge.KeycloakUserId);
    }
}
