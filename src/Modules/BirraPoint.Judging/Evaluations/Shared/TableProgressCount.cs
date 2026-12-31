using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Evaluations.Shared;

/// <summary>The one rule for the progress of a table (FR-383): only the active judges count, both in what is expected and in
/// what is done. The evaluations of a removed judge stay valid but are nobody's pending work.</summary>
internal static class TableProgressCount
{
    public static IQueryable<Evaluation> EvaluationsOfActiveJudges(this JudgingDbContext dbContext) =>
        dbContext.Evaluations.AsNoTracking().Where(e => dbContext.TableJudges.Any(
            tj => tj.TastingTableId == e.TastingTableId && tj.JudgeId == e.JudgeId && tj.RemovedAt == null));

    public static int Percent(int completed, int expected) =>
        expected == 0 ? 0 : (int)Math.Round(completed * 100.0 / expected, MidpointRounding.AwayFromZero);
}
