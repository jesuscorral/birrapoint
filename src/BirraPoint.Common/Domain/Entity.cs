using System.ComponentModel.DataAnnotations.Schema;

namespace BirraPoint.Common.Domain;

/// <summary>
/// Creation/modification instants (UTC) carried by every persisted entity (data-model.md).
/// Stamped centrally by <c>BirraPointDbContext.SaveChanges*</c> — never set by handlers.
/// </summary>
public interface ITimestamped
{
    DateTimeOffset CreatedAt { get; set; }

    DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Base for entities with a Guid v7 (sequential) surrogate key.</summary>
public abstract class Entity : ITimestamped
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    private readonly List<IDomainEvent> _domainEvents = [];

    /// <summary>Events raised since the last <see cref="ClearDomainEvents"/>. Runtime state, never persisted: the
    /// domain-events interceptor takes them at save time (FR-130).</summary>
    [NotMapped]
    public IReadOnlyList<IDomainEvent> DomainEvents => _domainEvents;

    /// <summary>Records <paramref name="domainEvent"/>; it is dispatched, in order, when the aggregate is saved.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1030:Use events where appropriate",
        Justification = "Not a .NET event: records a domain event on the aggregate for the save-time dispatch.")]
    protected void Raise(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        _domainEvents.Add(domainEvent);
    }

    public void ClearDomainEvents() => _domainEvents.Clear();
}
