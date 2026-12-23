using BirraPoint.Common.Modules;

namespace BirraPoint.Organization.PublicCompetitions.GetBySlug;

/// <summary>Returns null for an unknown slug, which includes every unpublished competition (FR-188).</summary>
internal sealed record Request(string Slug) : IQuery<Response?>;
