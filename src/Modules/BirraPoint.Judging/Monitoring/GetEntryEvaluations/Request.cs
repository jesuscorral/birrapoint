using BirraPoint.Common.Modules;
using BirraPoint.Contracts.Judging.Dtos;
using BirraPoint.Contracts.Organization;
using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Persistence;
using BuildingBlocks.Identity;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.Monitoring.GetEntryEvaluations;

/// <summary>GET /competitions/{id}/entries/{entryId}/evaluations (contracts/rest-api.md §Monitoring
/// &amp; audit, FR-038/FR-042): read-only audit drill-down. Returns null when the competition
/// doesn't exist/isn't owned by the caller, the entry doesn't belong to the competition, or the
/// entry isn't yet assigned to a table (nothing to audit) — the endpoint maps all three to a plain
/// 404, never leaking existence.</summary>
internal sealed record Request(Guid CompetitionId, Guid EntryId) : IQuery<Response?>;
