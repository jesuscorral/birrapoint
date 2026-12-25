using BirraPoint.Common.Modules;

namespace BirraPoint.Organization.Entries.GetForm;

/// <summary>Returns null for an unknown slug, which includes every unpublished competition.</summary>
internal sealed record Request(string Slug) : IQuery<Response?>;
