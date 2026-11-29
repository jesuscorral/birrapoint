using BirraPoint.Common.Modules;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Persistence;
using BirraPoint.Judging.Tables.Shared.Dtos;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Tables.List;

/// <summary>Returns null when not found or not owned by the caller — endpoint maps that to a plain 404.</summary>
internal sealed record Request(Guid CompetitionId) : IQuery<IReadOnlyList<TableDto>?>;
