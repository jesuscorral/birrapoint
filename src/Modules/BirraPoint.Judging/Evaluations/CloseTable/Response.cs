using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Errors;
using BirraPoint.Judging.Persistence;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Evaluations.CloseTable;

/// <summary>Wire shape for FR-042's per-sample consolidated score — matches the organizer-group
/// TableClosed payload in contracts/signalr-hub.md (`{ blindCode, mean }`).</summary>
internal sealed record ConsolidatedScoreDto(string BlindCode, decimal Mean);

internal sealed record Response(IReadOnlyList<ConsolidatedScoreDto> ConsolidatedScores);
