namespace BirraPoint.Common.Messaging;

/// <summary>Work that must run only once the unit of work of the scope has committed (R-108-2, R-108-8). Queued
/// actions are dropped when the transaction rolls back.</summary>
public interface IAfterCommit
{
    void Enqueue(Func<Task> action);
}
