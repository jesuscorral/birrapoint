using BirraPoint.Common.Modules;
using BirraPoint.Organization.JudgeApplications.Shared;
using FluentValidation;

namespace BirraPoint.Organization.JudgeApplications.SetAllergies;

/// <summary>Returns false when the application is not the caller's â€” endpoint maps that to a plain 404.</summary>
internal sealed record Request(Guid ApplicationId, AllergiesBody? Allergies) : ICommand<bool>;

internal sealed class Validator : AbstractValidator<Request>
{
    public Validator() =>
        RuleFor(c => c.Allergies!).SetValidator(new AllergiesBody.Validator()).When(c => c.Allergies is not null);
}
