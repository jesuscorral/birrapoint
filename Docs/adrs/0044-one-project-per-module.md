# 0044 - One project per module, flat vertical slices

**Status:** Accepted (supersedes ADR-0031 and the layout parts of ADR-0033/0034)
**Date:** 2026-11-30

## Context
After ADR-0033, ADR-0034, ADR-0041, ADR-0042 and ADR-0043 the modules had their own contexts, schemas, contracts and
integration events, but they still lived in one project (`BirraPoint.Api`). The boundary was a convention checked by
`ModuleBoundaryTests`; any `using` could bypass it and the compiler could not help. Slices were nested three levels
(`Features/<Feature>/Features/<Slice>/`) with slice-prefixed type names, `Base<X>Endpoints.cs` and `CommonComponents/`, so
finding a use case still meant opening several folders. Handlers held business rules as procedural code over tracked
entities. Issue #141.

## Decision
- **Project graph**: `BirraPoint.Host` -> `src/Modules/BirraPoint.<M>` (Catalog, Organization, Judging, Publication)
  -> `BirraPoint.Contracts` -> `BirraPoint.Common` -> `BuildingBlocks.*`. A module references only Common, Contracts and
  building blocks, never another module, so the compiler rejects a cross-module use.
- **`BirraPoint.Common`** is the shared kernel: `Entity`, `DispatchJobType`, the persistence base, `SharedTransaction`,
  `JobsDbContext` and `AuditDbContext` with their migrations (modules in different projects both stage jobs in one unit of
  work, so these cannot live in the host), realtime contracts, policy names, `IModule`, `ICommand<T>`, `IQuery<T>`.
- **`BirraPoint.Contracts/<M>/`** holds cross-module interfaces, DTOs and `IntegrationEvents/`. Implementations stay
  `internal` in the owning module's `Integration/`.
- **`BirraPoint.Host`** (renamed from `BirraPoint.Api`) owns the entry point, auth and policy registration, error and
  rate-limit handling, `CompetitionHub`, `EventPublisher`, the audit writer registration and the explicit
  `IModule[]` list. Aspire resource name, ports and image name are unchanged.
- **Visibility**: module types are `internal`; the only public type is `<M>Module : IModule`
  (`AddServices`, `MapEndpoints`). Tests get `InternalsVisibleTo`.
- **Flat slices**: `<Area>/<Slice>/{Endpoint,Request,Handler,Response}.cs`, `<Area>/Setup.cs` (route groups, policies),
  `<Area>/Shared/`, `<Area>/Jobs/`. Type names are `Endpoint`, `Request`, `Handler`, `Response`; namespaces equal folders.
  Commands and queries implement `ICommand<T>` or `IQuery<T>`.
- **DDD-light**: writes go through aggregates with private setters (`Competition`, `Evaluation`, `TastingTable`,
  `DiscrepancyAlert`) that throw the module exception; entities without invariants stay simple. Reads use
  `AsNoTracking()` and project to the response.
- **Migrations keep their ids and history tables**; each module context ships its own design-time factory
  (`dotnet ef ... --project src/Modules/BirraPoint.<M> --startup-project src/BirraPoint.Host`).
- **Guards**: architecture tests in `tests/BirraPoint.Api.UnitTests/Architecture` check the project graph, the slice
  layout, one of `ICommand`/`IQuery` per request, `AsNoTracking` and no writes in query handlers, and aggregate
  setters. Test project names are unchanged.

## Alternatives considered
| Option | Why not |
|---|---|
| Keep one project, tighten `ModuleBoundaryTests` | Convention only; a stray `using` still compiles |
| Jobs and Audit contexts in the host | Modules would reference the host (cycle) |
| Extra `BirraPoint.Persistence` project | One more project, no boundary gained |
| Everything `public` | Boundary by convention again |
| Assembly scanning for `IModule` (Scrutor) | Hides the explicit list; new dependency |
| Rich domain model everywhere | `Participant`, `Organizer`, `Invitation` have no invariant to protect |
| Regenerate migration baselines | Breaks every existing local database |

## Consequences
- Module boundaries are compiler-enforced; a module can be extracted into a service by moving its project.
- More projects and `.csproj` files (Dockerfile restore list, CI paths, `dotnet ef` flags follow the new layout).
- Cross-module data needs an explicit `Contracts/` interface or event, even for simple reads.
- Rules live in aggregates with unit tests on the aggregate methods; handlers orchestrate (load, call, save).
- OpenAPI schema ids are built from the namespace because every slice has a `Request` and a `Response`.
- Module reference: `Docs/modules.md`.
