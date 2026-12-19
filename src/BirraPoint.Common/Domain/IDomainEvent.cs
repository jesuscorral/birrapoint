using MediatR;

namespace BirraPoint.Common.Domain;

/// <summary>
/// Something that happened to an aggregate, raised by the aggregate itself (<see cref="Entity.Raise"/>) and handled
/// in the same unit of work, before the commit (FR-130). Handlers are MediatR <see cref="INotificationHandler{TNotification}"/>s
/// of the owning module; they carry the side effects (integration events through the outbox, realtime pushes queued for
/// after the commit), so a slice only decides and persists (FR-131).
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1040:Avoid empty interfaces",
    Justification = "Marker of the domain-event contract; the members are those of MediatR's notification marker.")]
public interface IDomainEvent : INotification;
