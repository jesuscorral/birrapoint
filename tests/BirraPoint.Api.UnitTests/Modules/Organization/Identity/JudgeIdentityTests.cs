using BirraPoint.Organization.Domain;
using BirraPoint.Organization.Identity;

namespace BirraPoint.Api.UnitTests.Modules.Organization.Identity;

/// <summary>Who the caller is among the judge records (FR-225): the account first, and the email only for a judge the
/// organizer added who has no account id yet, and only when the token proves that email.</summary>
public sealed class JudgeIdentityTests
{
    private const string Sub = "judge-sub";
    private const string Email = "ana@judges.example";

    private static Judge NewJudge(string email, string? keycloakUserId, Guid? competitionId = null) => new()
    {
        CompetitionId = competitionId ?? Guid.NewGuid(),
        Email = email,
        KeycloakUserId = keycloakUserId,
        DisplayName = "Ana",
    };

    private static bool Matches(Judge judge, string? verifiedEmail) => JudgeIdentity.Matches(Sub, verifiedEmail).Compile()(judge);

    [Fact]
    public void AnApplicantIsMatchedByAccountWhateverTheEmail()
    {
        Assert.True(Matches(NewJudge("old@judges.example", Sub), verifiedEmail: null));
    }

    [Fact]
    public void AnAddedJudgeWithoutAccountIsMatchedByAVerifiedEmailOnly()
    {
        var judge = NewJudge(Email, keycloakUserId: null);

        Assert.True(Matches(judge, Email));
        Assert.False(Matches(judge, verifiedEmail: null));
    }

    [Fact]
    public void AJudgeOfAnotherAccountIsNeverMatchedByEmail()
    {
        Assert.False(Matches(NewJudge(Email, "another-sub"), Email));
    }

    [Fact]
    public void ARecordIsNotLinkedInACompetitionWhereTheAccountAlreadyHasOne()
    {
        var competitionId = Guid.NewGuid();
        var mine = NewJudge("new@judges.example", Sub, competitionId);
        var leftover = NewJudge(Email, keycloakUserId: null, competitionId);
        var elsewhere = NewJudge(Email, keycloakUserId: null);

        var records = JudgeIdentity.Own(Sub, [mine, leftover, elsewhere]);

        Assert.Equal([mine, elsewhere], records);
    }
}
