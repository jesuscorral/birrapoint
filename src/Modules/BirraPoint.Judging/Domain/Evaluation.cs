using BirraPoint.Common.Domain;
using BirraPoint.Judging.Errors;

namespace BirraPoint.Judging.Domain;

/// <summary>
/// Immutable once submitted except via an open DiscrepancyAlert involving this judge
/// (FR-030/FR-031/FR-034). The aggregate owns the sheet rules: strictly sequential samples (FR-022), the section score
/// caps and the minimum comment length (FR-023, FR-024, FR-025). The (JudgeId, BeerEntryId) unique index is the
/// idempotency backstop (FR-029, R-07); state only changes through the methods below.
/// </summary>
internal class Evaluation : Entity
{
    /// <summary>Section score caps (FR-023/FR-024). The wire validators use the same constants, so both boundaries
    /// can never drift apart.</summary>
    public const int AromaMax = 12;

    public const int AppearanceMax = 3;

    public const int FlavorMax = 20;

    public const int MouthfeelMax = 5;

    public const int OverallMax = 10;

    /// <summary>The five caps add up to the maximum total (FR-024).</summary>
    public const int MaxTotal = AromaMax + AppearanceMax + FlavorMax + MouthfeelMax + OverallMax;

    /// <summary>Minimum comment length per section (FR-025).</summary>
    public const int MinCommentLength = 20;

    // For EF Core only.
    private Evaluation()
    {
    }

    /// <summary>A blank sheet for one judge and sample at a table; <see cref="Submit"/> fills and locks it.</summary>
    public Evaluation(Guid tastingTableId, Guid judgeId, Guid beerEntryId)
    {
        TastingTableId = tastingTableId;
        JudgeId = judgeId;
        BeerEntryId = beerEntryId;
    }

    public Guid TastingTableId { get; private set; }

    public Guid JudgeId { get; private set; }

    public Guid BeerEntryId { get; private set; }

    /// <summary>0–12 (FR-024).</summary>
    public int AromaScore { get; private set; }

    /// <summary>0–3 (FR-024).</summary>
    public int AppearanceScore { get; private set; }

    /// <summary>0–20 (FR-024).</summary>
    public int FlavorScore { get; private set; }

    /// <summary>0–5 (FR-024).</summary>
    public int MouthfeelScore { get; private set; }

    /// <summary>0–10 (FR-024).</summary>
    public int OverallScore { get; private set; }

    public string AromaComment { get; private set; } = string.Empty;

    public string AppearanceComment { get; private set; } = string.Empty;

    public string FlavorComment { get; private set; } = string.Empty;

    public string MouthfeelComment { get; private set; } = string.Empty;

    public string OverallComment { get; private set; } = string.Empty;

    /// <summary>Session 2026-09-21: structured tasting-sheet descriptors (jsonb, camelCase
    /// System.Text.Json-serialized EvaluationDescriptorsDto) — additive support data alongside the
    /// five scores/comments above, never fed into <see cref="Total"/>. Null means none were filled;
    /// every field within the serialized shape is itself optional too (see EvaluationDescriptorsDto's
    /// own doc comment).</summary>
    public string? DescriptorsJson { get; private set; }

    /// <summary>Session 2026-09-21: holistic free-text feedback (the paper sheet's bottom "Feedback"
    /// box) — distinct from the five per-section comments above, and unlike them, optional with no
    /// minimum length.</summary>
    public string? FeedbackComment { get; private set; }

    /// <summary>DB-computed (stored generated column) = sum of the five scores; never client-supplied (FR-024).</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Major Code Smell", "S1144:Unused private types or members should be removed",
        Justification = "EF Core materializes the generated column through this setter.")]
    public int Total { get; private set; }

    public EvaluationStatus Status { get; private set; } = EvaluationStatus.Confirmed;

    public DateTimeOffset SubmittedAt { get; private set; }

    /// <summary>
    /// Fills the sheet and locks it (FR-029, FR-034). <paramref name="orderedSampleIds"/> is the table's fixed tasting order
    /// and <paramref name="alreadySubmittedIds"/> the samples this judge has already submitted: the requested sample must be
    /// the first one not yet submitted (FR-022, strictly sequential). A second submit on the same sheet is rejected as locked.
    /// </summary>
    public void Submit(
        EvaluationScores scores,
        EvaluationComments comments,
        string? descriptorsJson,
        string? feedbackComment,
        IReadOnlyList<Guid> orderedSampleIds,
        IReadOnlyCollection<Guid> alreadySubmittedIds,
        DateTimeOffset submittedAt)
    {
        ArgumentNullException.ThrowIfNull(orderedSampleIds);
        ArgumentNullException.ThrowIfNull(alreadySubmittedIds);

        if (SubmittedAt != default)
        {
            throw new JudgingException(JudgingError.EvaluationLocked, "This evaluation was already submitted and is locked.");
        }

        if (!IsNextInSequence(orderedSampleIds, alreadySubmittedIds))
        {
            throw new JudgingException(
                JudgingError.OutOfSequence,
                "This sample is not the next one in the fixed tasting order.");
        }

        ApplySheet(scores, comments);
        DescriptorsJson = descriptorsJson;
        FeedbackComment = feedbackComment;
        Status = EvaluationStatus.Confirmed;
        SubmittedAt = submittedAt;
        Raise(new EvaluationCompleted(TastingTableId, Id, BeerEntryId, JudgeId));
    }

    /// <summary>
    /// The judge's own edit while an open discrepancy involves them (FR-030, FR-031): involvement is re-derived from
    /// <paramref name="currentTotalsByJudge"/> (every judge's total for this sample, before the edit), not from the alert alone,
    /// because it is judge-specific with three or more judges. Otherwise the sheet stays locked (FR-034).
    /// </summary>
    public void Adjust(EvaluationScores scores, EvaluationComments comments, IReadOnlyDictionary<Guid, int> currentTotalsByJudge)
    {
        ArgumentNullException.ThrowIfNull(currentTotalsByJudge);

        if (!DiscrepancyAlert.ComputeInvolvedJudgeIds(currentTotalsByJudge).Contains(JudgeId))
        {
            throw new JudgingException(
                JudgingError.EvaluationLocked,
                "This evaluation can only be adjusted while an open discrepancy involves this judge.");
        }

        ApplySheet(scores, comments);
    }

    /// <summary>
    /// The organizer's correction (FR-035); allowed whatever the sheet state. Descriptors and feedback are optional on a
    /// correction: <c>null</c> means "not part of this correction", never "clear it". The audit record stays with the caller.
    /// </summary>
    public void Correct(EvaluationScores scores, EvaluationComments comments, string? descriptorsJson, string? feedbackComment)
    {
        ApplySheet(scores, comments);

        if (descriptorsJson is not null)
        {
            DescriptorsJson = descriptorsJson;
        }

        if (feedbackComment is not null)
        {
            FeedbackComment = feedbackComment;
        }

        Raise(new EvaluationCorrectedEvent(TastingTableId, Id, BeerEntryId));
    }

    /// <summary>Holds the sheet as provisional while a discrepancy involves its judge (FR-031).</summary>
    public void Reopen() => Status = EvaluationStatus.PendingConsensus;

    /// <summary>Confirms the sheet again once the judge is no longer involved in a discrepancy (FR-031).</summary>
    public void Lock() => Status = EvaluationStatus.Confirmed;

    /// <summary>FR-042: arithmetic mean of a sample's submitted totals, rounded to 2 decimal places (matching typical BJCP
    /// score presentation) — the value goes over the wire in the organizer SignalR event and the audit drill-down, so it
    /// must not carry repeating-decimal noise.</summary>
    public static decimal ConsolidatedMean(IReadOnlyCollection<int> totals)
    {
        ArgumentNullException.ThrowIfNull(totals);
        return totals.Count == 0 ? 0m : Math.Round(totals.Average(t => (decimal)t), 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>True only when this sheet's sample is the first id in <paramref name="orderedSampleIds"/> that is not already
    /// submitted: false when every sample was submitted, or when the sample is not part of the fixed order at all.</summary>
    private bool IsNextInSequence(IReadOnlyList<Guid> orderedSampleIds, IReadOnlyCollection<Guid> alreadySubmittedIds)
    {
        var submitted = alreadySubmittedIds as ISet<Guid> ?? new HashSet<Guid>(alreadySubmittedIds);

        var firstPending = orderedSampleIds.FirstOrDefault(sampleId => !submitted.Contains(sampleId));
        return firstPending != Guid.Empty && firstPending == BeerEntryId;
    }

    private void ApplySheet(EvaluationScores scores, EvaluationComments comments)
    {
        ArgumentNullException.ThrowIfNull(scores);
        ArgumentNullException.ThrowIfNull(comments);

        AromaScore = Capped(scores.Aroma, AromaMax, nameof(scores.Aroma));
        AppearanceScore = Capped(scores.Appearance, AppearanceMax, nameof(scores.Appearance));
        FlavorScore = Capped(scores.Flavor, FlavorMax, nameof(scores.Flavor));
        MouthfeelScore = Capped(scores.Mouthfeel, MouthfeelMax, nameof(scores.Mouthfeel));
        OverallScore = Capped(scores.Overall, OverallMax, nameof(scores.Overall));

        AromaComment = Commented(comments.Aroma, nameof(comments.Aroma));
        AppearanceComment = Commented(comments.Appearance, nameof(comments.Appearance));
        FlavorComment = Commented(comments.Flavor, nameof(comments.Flavor));
        MouthfeelComment = Commented(comments.Mouthfeel, nameof(comments.Mouthfeel));
        OverallComment = Commented(comments.Overall, nameof(comments.Overall));
    }

    // The wire validators reject out-of-range input first; these guards keep the aggregate valid on its own.
    private static int Capped(int score, int max, string section) =>
        score >= 0 && score <= max
            ? score
            : throw new ArgumentOutOfRangeException(section, score, $"The {section} score must be between 0 and {max}.");

    private static string Commented(string comment, string section) =>
        comment.Length >= MinCommentLength
            ? comment
            : throw new ArgumentException($"The {section} comment must have at least {MinCommentLength} characters.", section);
}
