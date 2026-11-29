using BirraPoint.Common.Modules;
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

/// <summary>POST /me/tables/{tableId}/close (contracts/rest-api.md §Judge workspace,
/// FR-033/FR-042). Returns null when the caller is not an active member of this table — the
/// endpoint maps that to a plain 404, same convention as the Submit and FixOrder slices.</summary>
internal sealed record Request(Guid TableId) : ICommand<Response?>;
