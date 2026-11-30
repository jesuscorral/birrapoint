using BirraPoint.Common.Modules;
using BirraPoint.Organization.Competitions.Shared.Dtos;
using FluentValidation;

namespace BirraPoint.Organization.Competitions.Create;

internal sealed record Request(
    string Name,
    string Venue,
    DateOnly StartDate,
    DateOnly EndDate,
    string? Description,
    string? LogoUrl,
    int? EntryLimit,
    DateOnly? RegistrationStart,
    DateOnly? RegistrationEnd) : ICommand<CompetitionDetailDto>;

internal sealed class Validator : AbstractValidator<Request>
{
    public Validator()
    {
        RuleFor(c => c.Name).NotEmpty().MaximumLength(200);
        RuleFor(c => c.Venue).NotEmpty().MaximumLength(200);
        RuleFor(c => c.EndDate)
            .GreaterThanOrEqualTo(c => c.StartDate)
            .WithMessage("EndDate must be on or after StartDate.");
        RuleFor(c => c.EntryLimit)
            .GreaterThan(0)
            .When(c => c.EntryLimit.HasValue);
        RuleFor(c => c.RegistrationEnd)
            .GreaterThanOrEqualTo(c => c.RegistrationStart!.Value)
            .When(c => c.RegistrationStart.HasValue && c.RegistrationEnd.HasValue)
            .WithMessage("RegistrationEnd must be on or after RegistrationStart.");
    }
}
