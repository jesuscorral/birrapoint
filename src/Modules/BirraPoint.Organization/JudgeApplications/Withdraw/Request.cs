using BirraPoint.Common.Modules;

namespace BirraPoint.Organization.JudgeApplications.Withdraw;

/// <summary>Returns false when the application is not the caller's — endpoint maps that to a plain 404.</summary>
internal sealed record Request(Guid ApplicationId) : ICommand<bool>;
