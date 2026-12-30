using MassTransit;

namespace BirraPoint.Publication.Dispatch.Jobs;

/// <summary>Background message: render every entry's score sheet of the finalized competition (FR-036, FR-136). Ids only.</summary>
[EntityName("publication.generate-pdfs")]
[MessageUrn("birrapoint:publication.generate-pdfs:v1")]
internal sealed record GeneratePdfs(Guid CompetitionId);

/// <summary>Background message: bundle the sheets into the results archive and fan the result emails out (FR-040, FR-041).</summary>
[EntityName("publication.bundle-zip")]
[MessageUrn("birrapoint:publication.bundle-zip:v1")]
internal sealed record BundleZip(Guid CompetitionId);

/// <summary>Background message: email one participant their score sheets (FR-041).</summary>
[EntityName("publication.send-result-email")]
[MessageUrn("birrapoint:publication.send-result-email:v1")]
internal sealed record SendResultEmail(Guid CompetitionId, Guid ParticipantId);

/// <summary>Background message: regenerate the sheet of a corrected entry and rebuild the archive, without emailing (FR-083, FR-139).</summary>
[EntityName("publication.refresh-results")]
[MessageUrn("birrapoint:publication.refresh-results:v1")]
internal sealed record RefreshResults(Guid CompetitionId, Guid BeerEntryId);

/// <summary>Background message: make again, without emailing, the documents removed because they named an erased judge (FR-359).</summary>
[EntityName("publication.rebuild-results")]
[MessageUrn("birrapoint:publication.rebuild-results:v1")]
internal sealed record RebuildResults(Guid CompetitionId);
