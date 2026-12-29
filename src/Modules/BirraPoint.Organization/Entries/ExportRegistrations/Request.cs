using BirraPoint.Common.Modules;

namespace BirraPoint.Organization.Entries.ExportRegistrations;

/// <summary>Every entry of a competition as a workbook (FR-342). Null when not found or not owned.</summary>
internal sealed record Request(Guid CompetitionId) : IQuery<byte[]?>;
