namespace BirraPoint.Publication.Dispatch.GetArchive;

/// <summary>Exactly one of <see cref="ZipBytes"/>/<see cref="Status"/> is set: the archive is ready
/// (200, stream the bytes) or it's still being generated (202, report the status).</summary>
internal sealed record Response(byte[]? ZipBytes, string? Status);
