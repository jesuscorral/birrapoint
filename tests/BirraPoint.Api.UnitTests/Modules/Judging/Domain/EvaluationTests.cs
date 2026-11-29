using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Errors;

namespace BirraPoint.Api.UnitTests.Modules.Judging.Domain;

/// <summary>
/// The evaluation aggregate owns the submission rules (FR-022, FR-023, FR-024, FR-025, FR-029, FR-030, FR-034): strictly
/// sequential samples, section caps, comment length, sheet lock after submit, adjustment only while a discrepancy
/// involves the judge, and the organizer correction. The precondition chain around a stored row (idempotent replay,
/// table and competition gates) needs a transaction against Postgres and is covered by the integration tests.
/// </summary>
public sealed class EvaluationTests
{
    private const string LongComment = "This comment is long enough to satisfy the minimum length rule.";

    private static readonly DateTimeOffset Now = new(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);

    private static EvaluationScores Scores(int aroma = 10, int appearance = 2, int flavor = 15, int mouthfeel = 4, int overall = 8) =>
        new(aroma, appearance, flavor, mouthfeel, overall);

    private static EvaluationComments Comments(string? aroma = null) =>
        new(aroma ?? LongComment, LongComment, LongComment, LongComment, LongComment);

    private static Evaluation Submitted(Guid? judgeId = null, Guid? beerEntryId = null)
    {
        var entry = beerEntryId ?? Guid.NewGuid();
        var evaluation = new Evaluation(Guid.NewGuid(), judgeId ?? Guid.NewGuid(), entry);
        evaluation.Submit(Scores(), Comments(), null, null, [entry], [], Now);
        return evaluation;
    }

    // ---- Submit: strictly sequential samples (FR-022) ------------------------------------------------

    [Fact]
    public void SubmitAcceptsTheRequestedSampleWhenItIsTheFirstNotYetSubmitted()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var evaluation = new Evaluation(Guid.NewGuid(), Guid.NewGuid(), b);

        evaluation.Submit(Scores(), Comments(), null, null, [a, b, c], [a], Now);

        Assert.Equal(b, evaluation.BeerEntryId);
    }

    [Fact]
    public void SubmitRejectsTheRequestedSampleWhenItIsNotTheFirstNotYetSubmitted()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var evaluation = new Evaluation(Guid.NewGuid(), Guid.NewGuid(), c);

        var exception = Assert.Throws<JudgingException>(() => evaluation.Submit(Scores(), Comments(), null, null, [a, b, c], [], Now));

        Assert.Equal(JudgingError.OutOfSequence, exception.ErrorType);
    }

    [Fact]
    public void SubmitAcceptsTheFirstSampleWhenNothingHasBeenSubmittedYet()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var evaluation = new Evaluation(Guid.NewGuid(), Guid.NewGuid(), a);

        evaluation.Submit(Scores(), Comments(), null, null, [a, b], [], Now);

        Assert.Equal(EvaluationStatus.Confirmed, evaluation.Status);
    }

    [Fact]
    public void SubmitAcceptsTheLastSampleWhenAllButTheLastAreSubmitted()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var evaluation = new Evaluation(Guid.NewGuid(), Guid.NewGuid(), c);

        evaluation.Submit(Scores(), Comments(), null, null, [a, b, c], [a, b], Now);

        Assert.Equal(c, evaluation.BeerEntryId);
    }

    [Fact]
    public void SubmitRejectsAnySampleWhenEverySampleHasAlreadyBeenSubmitted()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var evaluation = new Evaluation(Guid.NewGuid(), Guid.NewGuid(), a);

        var exception = Assert.Throws<JudgingException>(() => evaluation.Submit(Scores(), Comments(), null, null, [a, b], [a, b], Now));

        Assert.Equal(JudgingError.OutOfSequence, exception.ErrorType);
    }

    [Fact]
    public void SubmitRejectsASampleThatIsNotInTheFixedOrderAtAll()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var evaluation = new Evaluation(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        var exception = Assert.Throws<JudgingException>(() => evaluation.Submit(Scores(), Comments(), null, null, [a, b], [], Now));

        Assert.Equal(JudgingError.OutOfSequence, exception.ErrorType);
    }

    // ---- Submit: what the stored sheet carries ------------------------------------------------------

    [Fact]
    public void SubmitStoresScoresCommentsDescriptorsFeedbackAndTheSubmissionInstant()
    {
        var entry = Guid.NewGuid();
        var evaluation = new Evaluation(Guid.NewGuid(), Guid.NewGuid(), entry);

        evaluation.Submit(Scores(), Comments(), "{\"aroma\":{}}", "Nice beer.", [entry], [], Now);

        Assert.Equal(10, evaluation.AromaScore);
        Assert.Equal(2, evaluation.AppearanceScore);
        Assert.Equal(15, evaluation.FlavorScore);
        Assert.Equal(4, evaluation.MouthfeelScore);
        Assert.Equal(8, evaluation.OverallScore);
        Assert.Equal(LongComment, evaluation.AromaComment);
        Assert.Equal("{\"aroma\":{}}", evaluation.DescriptorsJson);
        Assert.Equal("Nice beer.", evaluation.FeedbackComment);
        Assert.Equal(EvaluationStatus.Confirmed, evaluation.Status);
        Assert.Equal(Now, evaluation.SubmittedAt);
    }

    [Fact]
    public void SubmitOnASheetThatIsAlreadySubmittedIsRejectedAsLocked()
    {
        var entry = Guid.NewGuid();
        var evaluation = Submitted(beerEntryId: entry);

        var exception = Assert.Throws<JudgingException>(() => evaluation.Submit(Scores(), Comments(), null, null, [entry], [], Now));

        Assert.Equal(JudgingError.EvaluationLocked, exception.ErrorType);
    }

    // ---- Submit: score caps 12 / 3 / 20 / 5 / 10 (FR-023, FR-024) -------------------------------------

    [Fact]
    public void SectionCapsAddUpToTheFiftyPointMaximumTotal() =>
        Assert.Equal(
            50,
            Evaluation.AromaMax + Evaluation.AppearanceMax + Evaluation.FlavorMax + Evaluation.MouthfeelMax + Evaluation.OverallMax);

    [Fact]
    public void MaxTotalIsFifty() => Assert.Equal(50, Evaluation.MaxTotal);

    [Fact]
    public void ScoresAtTheirCapsAreAccepted()
    {
        var entry = Guid.NewGuid();
        var evaluation = new Evaluation(Guid.NewGuid(), Guid.NewGuid(), entry);

        evaluation.Submit(Scores(12, 3, 20, 5, 10), Comments(), null, null, [entry], [], Now);

        Assert.Equal(50, evaluation.AromaScore + evaluation.AppearanceScore + evaluation.FlavorScore + evaluation.MouthfeelScore + evaluation.OverallScore);
    }

    [Theory]
    [InlineData("Aroma", -1)]
    [InlineData("Aroma", 13)]
    [InlineData("Appearance", -1)]
    [InlineData("Appearance", 4)]
    [InlineData("Flavor", -1)]
    [InlineData("Flavor", 21)]
    [InlineData("Mouthfeel", -1)]
    [InlineData("Mouthfeel", 6)]
    [InlineData("Overall", -1)]
    [InlineData("Overall", 11)]
    public void ScoresOutsideTheirCapAreRejected(string section, int score)
    {
        var entry = Guid.NewGuid();
        var evaluation = new Evaluation(Guid.NewGuid(), Guid.NewGuid(), entry);
        var scores = section switch
        {
            "Aroma" => Scores(aroma: score),
            "Appearance" => Scores(appearance: score),
            "Flavor" => Scores(flavor: score),
            "Mouthfeel" => Scores(mouthfeel: score),
            _ => Scores(overall: score),
        };

        Assert.ThrowsAny<ArgumentException>(() => evaluation.Submit(scores, Comments(), null, null, [entry], [], Now));
    }

    // ---- Submit: comments of at least 20 characters per section (FR-025) -------------------------------

    [Fact]
    public void CommentOfExactlyTwentyCharactersIsAccepted()
    {
        var entry = Guid.NewGuid();
        var evaluation = new Evaluation(Guid.NewGuid(), Guid.NewGuid(), entry);

        evaluation.Submit(Scores(), Comments(new string('x', 20)), null, null, [entry], [], Now);

        Assert.Equal(20, evaluation.AromaComment.Length);
    }

    [Theory]
    [InlineData("Aroma")]
    [InlineData("Appearance")]
    [InlineData("Flavor")]
    [InlineData("Mouthfeel")]
    [InlineData("Overall")]
    public void CommentUnderTwentyCharactersIsRejectedInEverySection(string section)
    {
        var entry = Guid.NewGuid();
        var evaluation = new Evaluation(Guid.NewGuid(), Guid.NewGuid(), entry);
        var tooShort = new string('x', 19);
        var comments = section switch
        {
            "Aroma" => Comments(tooShort),
            "Appearance" => Comments() with { Appearance = tooShort },
            "Flavor" => Comments() with { Flavor = tooShort },
            "Mouthfeel" => Comments() with { Mouthfeel = tooShort },
            _ => Comments() with { Overall = tooShort },
        };

        Assert.ThrowsAny<ArgumentException>(() => evaluation.Submit(Scores(), comments, null, null, [entry], [], Now));
    }

    // ---- Adjust: only while an open discrepancy involves the judge (FR-030, FR-031, FR-034) ---------------

    [Fact]
    public void AdjustAppliesTheNewScoresAndCommentsWhenTheJudgeIsInvolvedInADiscrepancy()
    {
        var judge = Guid.NewGuid();
        var other = Guid.NewGuid();
        var evaluation = Submitted(judge); // total 39
        var totals = new Dictionary<Guid, int> { [judge] = 39, [other] = 30 };

        evaluation.Adjust(Scores(aroma: 6), Comments("A different comment, long enough to pass."), totals);

        Assert.Equal(6, evaluation.AromaScore);
        Assert.Equal("A different comment, long enough to pass.", evaluation.AromaComment);
    }

    [Fact]
    public void AdjustKeepsTheDescriptorsAndFeedbackOfTheSubmission()
    {
        var judge = Guid.NewGuid();
        var other = Guid.NewGuid();
        var entry = Guid.NewGuid();
        var evaluation = new Evaluation(Guid.NewGuid(), judge, entry);
        evaluation.Submit(Scores(), Comments(), "{\"a\":1}", "Feedback", [entry], [], Now);

        evaluation.Adjust(Scores(aroma: 1), Comments(), new Dictionary<Guid, int> { [judge] = 39, [other] = 20 });

        Assert.Equal("{\"a\":1}", evaluation.DescriptorsJson);
        Assert.Equal("Feedback", evaluation.FeedbackComment);
    }

    [Fact]
    public void AdjustIsRejectedAsLockedWhenTheJudgeIsAloneOnTheSample()
    {
        var judge = Guid.NewGuid();
        var evaluation = Submitted(judge);

        var exception = Assert.Throws<JudgingException>(() =>
            evaluation.Adjust(Scores(aroma: 1), Comments(), new Dictionary<Guid, int> { [judge] = 39 }));

        Assert.Equal(JudgingError.EvaluationLocked, exception.ErrorType);
        Assert.Equal(10, evaluation.AromaScore);
    }

    [Fact]
    public void AdjustIsRejectedAsLockedWhenTotalsAreExactlySevenApart()
    {
        var judge = Guid.NewGuid();
        var evaluation = Submitted(judge);

        var exception = Assert.Throws<JudgingException>(() =>
            evaluation.Adjust(Scores(aroma: 1), Comments(), new Dictionary<Guid, int> { [judge] = 40, [Guid.NewGuid()] = 33 }));

        Assert.Equal(JudgingError.EvaluationLocked, exception.ErrorType);
    }

    [Fact]
    public void AdjustIsRejectedAsLockedForAJudgeBetweenTwoDivergentJudges()
    {
        var low = Guid.NewGuid();
        var mid = Guid.NewGuid();
        var high = Guid.NewGuid();
        var evaluation = Submitted(mid);

        var exception = Assert.Throws<JudgingException>(() =>
            evaluation.Adjust(Scores(aroma: 1), Comments(), new Dictionary<Guid, int> { [low] = 40, [mid] = 45, [high] = 50 }));

        Assert.Equal(JudgingError.EvaluationLocked, exception.ErrorType);
    }

    [Fact]
    public void AdjustIsAllowedForAnOutlierAmongThreeJudges()
    {
        var low = Guid.NewGuid();
        var mid = Guid.NewGuid();
        var high = Guid.NewGuid();
        var evaluation = Submitted(low);

        evaluation.Adjust(Scores(aroma: 1), Comments(), new Dictionary<Guid, int> { [low] = 40, [mid] = 45, [high] = 50 });

        Assert.Equal(1, evaluation.AromaScore);
    }

    [Fact]
    public void AdjustAppliesTheSameCapsAsSubmit()
    {
        var judge = Guid.NewGuid();
        var evaluation = Submitted(judge);

        Assert.ThrowsAny<ArgumentException>(() =>
            evaluation.Adjust(Scores(aroma: 13), Comments(), new Dictionary<Guid, int> { [judge] = 39, [Guid.NewGuid()] = 20 }));
    }

    // ---- Correct: organizer correction (FR-035) -------------------------------------------------------

    [Fact]
    public void CorrectOverwritesScoresAndComments()
    {
        var evaluation = Submitted();

        evaluation.Correct(Scores(5, 1, 10, 2, 4), Comments("Corrected by the organizer, long enough."), null, null);

        Assert.Equal(5, evaluation.AromaScore);
        Assert.Equal(4, evaluation.OverallScore);
        Assert.Equal("Corrected by the organizer, long enough.", evaluation.AromaComment);
    }

    [Fact]
    public void CorrectWithoutDescriptorsOrFeedbackKeepsTheStoredOnes()
    {
        var entry = Guid.NewGuid();
        var evaluation = new Evaluation(Guid.NewGuid(), Guid.NewGuid(), entry);
        evaluation.Submit(Scores(), Comments(), "{\"a\":1}", "Feedback", [entry], [], Now);

        evaluation.Correct(Scores(1, 1, 1, 1, 1), Comments(), null, null);

        Assert.Equal("{\"a\":1}", evaluation.DescriptorsJson);
        Assert.Equal("Feedback", evaluation.FeedbackComment);
    }

    [Fact]
    public void CorrectWithDescriptorsAndFeedbackReplacesTheStoredOnes()
    {
        var evaluation = Submitted();

        evaluation.Correct(Scores(), Comments(), "{\"b\":2}", "New feedback");

        Assert.Equal("{\"b\":2}", evaluation.DescriptorsJson);
        Assert.Equal("New feedback", evaluation.FeedbackComment);
    }

    [Fact]
    public void CorrectIsAllowedWhateverTheSheetState()
    {
        var evaluation = Submitted();
        evaluation.Reopen();

        evaluation.Correct(Scores(aroma: 3), Comments(), null, null);

        Assert.Equal(3, evaluation.AromaScore);
    }

    [Fact]
    public void CorrectAppliesTheSameCommentLengthRuleAsSubmit()
    {
        var evaluation = Submitted();

        Assert.ThrowsAny<ArgumentException>(() => evaluation.Correct(Scores(), Comments("short"), null, null));
    }

    // ---- Reopen / Lock (FR-030, FR-031) ---------------------------------------------------------------

    [Fact]
    public void ReopenHoldsTheSheetAsPendingConsensusAndLockConfirmsItAgain()
    {
        var evaluation = Submitted();

        evaluation.Reopen();
        Assert.Equal(EvaluationStatus.PendingConsensus, evaluation.Status);

        evaluation.Lock();
        Assert.Equal(EvaluationStatus.Confirmed, evaluation.Status);
    }

    // ---- ConsolidatedMean (FR-042) ----------------------------------------------------------------------

    [Fact]
    public void ConsolidatedMeanAveragesTheGivenTotals() => Assert.Equal(35m, Evaluation.ConsolidatedMean([30, 40]));

    [Fact]
    public void ConsolidatedMeanAveragesThreeTotalsToAFractionalResult() => Assert.Equal(33.33m, Evaluation.ConsolidatedMean([30, 40, 30]));

    [Fact]
    public void ConsolidatedMeanHandlesASingleTotal() => Assert.Equal(42m, Evaluation.ConsolidatedMean([42]));

    [Fact]
    public void ConsolidatedMeanIsZeroForNoTotals() => Assert.Equal(0m, Evaluation.ConsolidatedMean([]));
}
