using BirraPoint.Common.Modules;
using MediatR;

namespace BirraPoint.Organization.PaymentNotifications.Receive;

/// <summary>A notification as it arrived, not yet trusted (FR-283).</summary>
internal sealed record Request(ReadOnlyMemory<byte> Payload, string? Signature) : ICommand<Unit>;
