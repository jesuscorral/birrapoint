using BirraPoint.Judging.Domain;
using BirraPoint.Judging.Persistence;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirraPoint.Judging.TastingOrder.GetMyTables;

/// <summary>
/// BR-01/FR-019 anonymity boundary (data-model.md §Anonymity boundary) — this file MUST NOT ever
/// gain a property for entrant data (BeerName, Participant.*, EntryCollaborator.*). Every
/// judge-facing query in this slice projects exclusively into these two shapes; a contract test
/// (OrderApiTests.GetTableSamples_payload_never_contains_entrant_fields) asserts the serialized
/// wire payload, not just this DTO's declared members.
/// </summary>
internal sealed record Response(
    Guid TableId,
    string Name,
    string CompetitionState,
    string TableState,
    bool OrderFixed,
    string? OrderFixedBy);
