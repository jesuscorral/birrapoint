using BirraPoint.Common.Modules;

namespace BirraPoint.Organization.JudgeApplications.GetForm;

/// <summary>Returns null when no published competition has the slug — endpoint maps that to a plain 404.</summary>
internal sealed record Request(string Slug) : IQuery<Response?>;
