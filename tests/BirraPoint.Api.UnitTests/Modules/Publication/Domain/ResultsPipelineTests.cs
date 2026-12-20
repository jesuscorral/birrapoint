using BirraPoint.Publication.Domain;

namespace BirraPoint.Api.UnitTests.Modules.Publication.Domain;

/// <summary>Where the results pipeline of one competition stands and the entries corrected before the archive existed
/// (FR-136, FR-137, FR-139).</summary>
public sealed class ResultsPipelineTests
{
    private static ResultsPipeline NewPipeline() => ResultsPipeline.Start(Guid.NewGuid());

    private static ResultsPipeline WithSheetsCompleted()
    {
        var pipeline = NewPipeline();
        pipeline.StartSheets();
        pipeline.CompleteSheets();
        return pipeline;
    }

    [Fact]
    public void AFreshPipelineIsPendingWithNoPendingRefreshes()
    {
        var competitionId = Guid.NewGuid();

        var pipeline = ResultsPipeline.Start(competitionId);

        Assert.Equal(competitionId, pipeline.CompetitionId);
        Assert.Equal(DispatchStatus.Pending, pipeline.SheetsStatus);
        Assert.Equal(DispatchStatus.Pending, pipeline.ArchiveStatus);
        Assert.Empty(pipeline.PendingRefreshEntryIds);
    }

    [Fact]
    public void SheetsRunThenComplete()
    {
        var pipeline = NewPipeline();

        pipeline.StartSheets();
        Assert.Equal(DispatchStatus.Running, pipeline.SheetsStatus);

        pipeline.CompleteSheets();
        Assert.Equal(DispatchStatus.Completed, pipeline.SheetsStatus);
    }

    [Fact]
    public void ARedeliveredSheetsMessageMayStartAgainWhileRunning()
    {
        var pipeline = NewPipeline();
        pipeline.StartSheets();

        pipeline.StartSheets();

        Assert.Equal(DispatchStatus.Running, pipeline.SheetsStatus);
    }

    [Theory]
    [InlineData(false, "Pending")]
    [InlineData(true, "Failed")]
    public void AFailedSheetsAttemptGoesBackToPendingUnlessFinal(bool isFinal, string expected)
    {
        var pipeline = NewPipeline();
        pipeline.StartSheets();

        pipeline.RecordSheetsFailure(isFinal);

        Assert.Equal(Enum.Parse<DispatchStatus>(expected), pipeline.SheetsStatus);
    }

    [Fact]
    public void SheetsCannotRestartOnceCompletedOrFailed()
    {
        var completed = WithSheetsCompleted();
        Assert.Throws<InvalidOperationException>(completed.StartSheets);

        var failed = NewPipeline();
        failed.StartSheets();
        failed.RecordSheetsFailure(isFinal: true);
        Assert.Throws<InvalidOperationException>(failed.StartSheets);
    }

    [Fact]
    public void TheArchiveCannotStartBeforeTheSheetsAreComplete()
    {
        var pipeline = NewPipeline();

        Assert.Throws<InvalidOperationException>(pipeline.StartArchive);
        Assert.Throws<InvalidOperationException>(() => pipeline.CompleteArchive());
    }

    [Fact]
    public void TheArchiveRunsThenCompletes()
    {
        var pipeline = WithSheetsCompleted();

        pipeline.StartArchive();
        Assert.Equal(DispatchStatus.Running, pipeline.ArchiveStatus);

        pipeline.CompleteArchive();
        Assert.Equal(DispatchStatus.Completed, pipeline.ArchiveStatus);
    }

    [Theory]
    [InlineData(false, "Pending")]
    [InlineData(true, "Failed")]
    public void AFailedArchiveAttemptGoesBackToPendingUnlessFinal(bool isFinal, string expected)
    {
        var pipeline = WithSheetsCompleted();
        pipeline.StartArchive();

        pipeline.RecordArchiveFailure(isFinal);

        Assert.Equal(Enum.Parse<DispatchStatus>(expected), pipeline.ArchiveStatus);
    }

    [Fact]
    public void ARefreshBeforeTheArchiveIsCompleteIsKeptOnceAndReported()
    {
        var pipeline = WithSheetsCompleted();
        var entryId = Guid.NewGuid();

        var recorded = pipeline.RequestRefresh(entryId);
        var recordedAgain = pipeline.RequestRefresh(entryId);

        Assert.True(recorded);
        Assert.True(recordedAgain);
        Assert.Equal([entryId], pipeline.PendingRefreshEntryIds);
    }

    [Fact]
    public void ARefreshAfterTheArchiveIsCompleteIsNotKept()
    {
        var pipeline = WithSheetsCompleted();
        pipeline.StartArchive();
        pipeline.CompleteArchive();

        var recorded = pipeline.RequestRefresh(Guid.NewGuid());

        Assert.False(recorded);
        Assert.Empty(pipeline.PendingRefreshEntryIds);
    }

    [Fact]
    public void CompletingTheArchiveReturnsAndClearsThePendingRefreshes()
    {
        var pipeline = WithSheetsCompleted();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        pipeline.RequestRefresh(first);
        pipeline.RequestRefresh(second);
        pipeline.StartArchive();

        var taken = pipeline.CompleteArchive();

        Assert.Equal([first, second], taken);
        Assert.Empty(pipeline.PendingRefreshEntryIds);
    }
}
