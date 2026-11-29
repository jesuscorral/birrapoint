namespace BirraPoint.Publication.Dispatch.GetStatus;

/// <summary>Per-recipient result-email delivery status (FR-041, contracts/rest-api.md §Results &amp; dispatch).</summary>
internal sealed record Response(Guid ParticipantId, string Email, string Status, int Attempts, string? LastError);
