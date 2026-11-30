using BirraPoint.Common.Domain;

namespace BirraPoint.Judging.Domain;

/// <summary>
/// CreatedAt/UpdatedAt of the aggregate's child rows; stamped by the context on save (data-model.md), never by callers.
/// </summary>
internal abstract class TimestampedRow : ITimestamped
{
    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
