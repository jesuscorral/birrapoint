# Implementation Plan: Replace the custom messaging block with MassTransit

**Branch**: `feature/108-masstransit-messaging` | **Date**: 2026-12-03 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/108-masstransit-messaging/spec.md`

## Summary

Swap `BuildingBlocks.Messaging` (ADR-0042) for MassTransit 8.5.12 with the PostgreSQL SQL transport and
one shared EF Core outbox/inbox context (`MessagingDbContext`, schema `messaging`) that joins each module's
transaction through the shared unit of work (ADR-0045; the spike showed per-module outboxes are not possible on
8.5.12, R-108-2). The four integration events keep their records,
names and behaviour; consumers replace `IIntegrationEventHandler<T>`. Cutover drains the old outbox inside
the app before its tables are dropped (R-108-7). Domain events (MediatR notifications dispatched before
commit) become the only producers of integration events and realtime pushes caused by aggregate changes
(R-108-8). Four sequential PRs.

## Technical Context

**Language/Version**: C# 14 / .NET 10

**Primary Dependencies**: MassTransit 8.5.12, MassTransit.EntityFrameworkCore 8.5.12, MassTransit.SqlTransport.PostgreSql 8.5.12 (new, Apache 2.0); MediatR 12.5.x, EF Core + Npgsql (existing)

**Storage**: PostgreSQL 16 locally / Neon in the cloud. New: transport schema `transport`; MassTransit `InboxState`, `OutboxState`, `OutboxMessage` tables in schema `messaging` (one `MessagingDbContext`, own migrations history). Removed: `OutboxMessages`, `InboxMessages` per schema.

**Testing**: xUnit; integration tests with `WebApplicationFactory` + Testcontainers PostgreSQL; MassTransit test harness not used for flow tests (real transport on the container, as in production)

**Target Platform**: Linux containers (ACA / ECS Fargate), local Aspire

**Project Type**: Modular monolith web service (Host + four module projects + building blocks)

**Performance Goals**: cross-module reaction ≤ 1 s p95 after commit locally (SC-042, FR-089 kept); API budgets unchanged

**Constraints**: Neon free compute budget (R-108-4); one shared connection + transaction per scope (FR-096); no module-to-module references

**Scale/Scope**: 4 integration events, 3 publishing/consuming modules, ~1,840 lines removed, ~11 slices touched for domain events

## Constitution Check

| Gate | Status |
|---|---|
| Stack binding (§Technology) | **Amendment required** (MINOR 1.6.1 → 1.7.0): MassTransit 8.x (Apache 2.0, pinned) added to Backend; Dapr limited to secrets, Dapr pub/sub not adopted. Lands in PR 1 before any code. |
| No paid dependencies / micro-deps | Pass: 8.x is Apache 2.0; replaces ~1,840 own lines. |
| Modular boundaries (MediatR or shared contracts only) | Pass: message records stay in `BirraPoint.Contracts/<M>/IntegrationEvents/`; the shared messaging context lives in Common (like Jobs/Audit, ADR-0043) and no module maps another's tables; architecture tests kept (FR-132). |
| TDD | Pass: each PR starts with failing integration tests (phase order in tasks.md). |
| Blind anonymity | Pass: payloads identifiers only; anonymity contract tests retargeted to the MassTransit records (FR-085). |
| Contract-first | Pass: [integration-events.md](../001-birrapoint-mvp/contracts/integration-events.md) and [data-model.md](../001-birrapoint-mvp/data-model.md) amended in PR 1. |
| Immutability / state machine / scoring | Not affected. |
| Security (secrets) | Pass: transport credentials parsed from the existing `ConnectionStrings:db`; no new secret (verified by a PR 2 test, R-108-3). |

Post-design re-check: same result; the only deviation is the planned amendment.

## Delivery (four sequential PRs, clarification)

| PR | Scope | Closes |
|---|---|---|
| 1 | Spec, plan, tasks; constitution 1.7.0; ADR-0045 Accepted (shared outbox, spike result), ADR-0042 Superseded; living contracts amended; packages pinned; **spike** as kept integration tests (R-108-2 a–d) + idle-activity measurement (R-108-4) recorded in research.md | refs #108 |
| 2 | MassTransit registered (one bus, `MessagingDbContext` + migration, transport, retry, `_error`, retention, settings + Terraform variables); 4 publishers → `IOutboxPublisher`; 4 consumers; flow tests retargeted; old dispatcher kept only to drain old rows | refs #108 |
| 3 | `BuildingBlocks.Messaging` + its tests removed; one guarded drop migration per context (migration-safety); runbook drain step | refs #108 |
| 4 | Domain events: `Entity` events, interceptor, after-commit queue; publishers and realtime pushes move to domain event handlers; discrepancy fan-out in one handler; docs (living doc, CLAUDE.md, quickstart) | Closes #108 |

## Approach

**PR 2 — registration** (`src/BirraPoint.Host/Program.cs` → `services.AddBirraPointMessaging(configuration, consumers)` in `BirraPoint.Common/Messaging/`; each module adds its consumers through an `IModule`-side registration hook, e.g. `services.AddConsumer<T>` collected by `AddBirraPointMessaging`):
- `MessagingDbContext` (schema `messaging`, `AddInboxStateEntity/AddOutboxStateEntity/AddOutboxMessageEntity`), registered with `AddBirraPointDbContext` so it shares the scope connection and unit of work; own migrations in `Common/Persistence/Messaging/Migrations` (like Jobs/Audit).
- One bus: `AddEntityFrameworkOutbox<MessagingDbContext>(o => { o.LockStatementProvider = new PostgresLockStatementProvider(enableSchemaCaching: false); o.UseBusOutbox(); o.QueryDelay; o.DuplicateDetectionWindow; o.IsolationLevel = ReadCommitted; })` (Read Committed: same level as the slices, R-108-3); `UsingPostgres` with transport options parsed from `ConnectionStrings:db`, schema `transport`, `TransportInfrastructureHostedService` over `ISqlTransportDatabaseMigrator` (R-108-3); `MassTransitHostOptions.WaitUntilStarted` from `Messaging:WaitUntilStarted` (default false so the host and liveness come up while the DB is down, R-108-4; tests turn it on); endpoint callback: `UseMessageRetry(Exponential(4, 1 s, 60 s, 2 s))`, `UseEntityFrameworkOutbox<MessagingDbContext>`, `PollingInterval`; host `MaintenanceInterval`/`QueueCleanupInterval`; final faults logged by MassTransit's own fault log after the last retry, no custom filter (FR-126).
- `IOutboxPublisher` (scoped, over the scoped `IPublishEndpoint`) is the only publish path; the root `IBus` is never injected in modules (architecture test).
- `IAfterCommit` scoped queue: flushed by `SharedTransactionInterceptor` on the first commit after items were enqueued, cleared on rollback (R-108-2 detail).
- Consumers keep the reaction logic of the current handlers (moved into an internal service each, called by both the consumer and the old-block adapter during the drain).
- Old block: `ConfigureMessaging` keeps `Inbox`/`Subscribe` registrations (adapters) and the dispatcher; `Publishes`/`Outbox` registrations removed so nothing new is written to the old outboxes.
- Infra: Terraform variables `messaging_poll_interval`, `messaging_outbox_query_delay`, `messaging_maintenance_interval` (defaults 10 min, R-108-4) → env vars `Messaging__Transport__PollingInterval`, `Messaging__Outbox__QueryDelay`, `Messaging__Transport__MaintenanceInterval`; transport connection must be the direct (non-pooled) Neon endpoint (R-108-4); Neon branch check documented as a human step.

**PR 3 — removal**: delete `src/BuildingBlocks/BuildingBlocks.Messaging`, `tests/BuildingBlocks/BuildingBlocks.Messaging.Tests`, solution entries, `AddMessagingInterceptors`, `ConfigureMessaging`, `Messaging` settings of the old block, `MessagingDb`/`DeadLetterHostTests`; per-context migration `DropLegacyOutbox` with a guard (`DO $$ BEGIN IF EXISTS (SELECT 1 FROM <schema>."OutboxMessages" WHERE "Status" IN ('Pending','Delivering')) THEN RAISE EXCEPTION ...`); `migration-safety` review.

**PR 4 — domain events**: `IDomainEvent`, `Entity.Raise`, `DomainEventsInterceptor` (registered with the other context interceptors in `DbContextRegistration`), `IAfterCommit`; aggregate methods raise `CompetitionStateChanged`/`CompetitionFinalized` (Competition), `JudgeEmailChanged` (Judge), `TableJudgesChanged`/`TableOrderFixed`/`TableClosed`/`JudgeRemoved` (TastingTable), `EvaluationCompleted`/`EvaluationCorrected` (Evaluation), `DiscrepancyRaised`/`DiscrepancyResolved` (DiscrepancyAlert); handlers in `<M>/<Area>/DomainEvents/` publish through `IOutboxPublisher` or enqueue realtime pushes. Slices lose `IEventPublisher`/outbox dependencies. `DispatchProgress` unchanged.

## Test strategy

- **Spike** (PR 1, done): `MassTransitOutboxSpikeTests` (10 tests, kept) + `MessagingIdleActivityTests` (measurement, env-gated).
- **Flow tests** (`tests/BirraPoint.Api.IntegrationTests/IntegrationEvents/`, qa-engineer, written first and failing): per event — rollback ⇒ no message; commit ⇒ one reaction; same `MessageId` delivered 3× ⇒ one effect; restart between commit and delivery ⇒ delivered (SC-040). Failing consumer ⇒ retries, `_error` row, error log without body, other message delivered (SC-041). Latency p95 ≤ 1 s over 50 publishes (SC-042). Publish from a handler that saves only another context still commits the outbox row (R-108-2a).
- **Anonymity**: `IntegrationEventAnonymityTests` retargeted to MassTransit-serialized bodies of `JudgeEmailChanged` (consumed by Judging) (FR-085).
- **Migrations**: guard test — drop migration fails with a pending old row, succeeds when drained (PR 3).
- **Domain events** (PR 4): unit tests for `Entity.Raise`/clear and interceptor ordering; integration: rollback ⇒ no realtime push, commit ⇒ push after commit (HubTestClient); existing realtime tests unchanged and green (SC-044 via an architecture test: no slice `Handler` depends on `IEventPublisher` or an outbox wrapper).
- **Architecture**: module-reference tests kept; new test — no project references `BuildingBlocks.Messaging` (SC-043).
- **Infra**: `terraform test` for the new variables in both environment roots (infra-engineer).
- Full gates: backend build/format/unit/integration; frontend untouched (no gate change); E2E suite once on PR 2 and PR 4.

## Owning agents

| Area | Agent |
|---|---|
| Flow, spike, anonymity, migration-guard and latency tests | qa-engineer |
| Packages, registration, buses, consumers, wrappers, contexts, migrations, domain events | backend-engineer |
| Terraform variables, env wiring, CI | infra-engineer |
| Constitution, ADRs, living contracts, living doc, CLAUDE.md, runbook | docs-keeper (contracts/constitution in PR 1 by main session before code) |

## Project Structure

### Documentation (this feature)

```text
specs/108-masstransit-messaging/
├── spec.md  plan.md  research.md  data-model.md  quickstart.md  tasks.md
└── checklists/requirements.md
```

Living contracts amended (not copied): `specs/001-birrapoint-mvp/contracts/integration-events.md`, `specs/001-birrapoint-mvp/data-model.md` (§OutboxMessage/InboxMessage replaced).

### Source Code (repository root)

```text
Directory.Packages.props                                   # MassTransit 8.5.12 pins
src/BirraPoint.Common/Messaging/                           # MessagingDbContext, AddBirraPointMessaging, IOutboxPublisher, options, after-commit queue (PR 2)
src/BirraPoint.Common/Persistence/Messaging/Migrations/    # messaging schema history (PR 2)
src/BirraPoint.Common/Domain/                              # IDomainEvent, Entity events (PR 4)
src/BirraPoint.Common/Persistence/                         # DomainEventsInterceptor, DbContextRegistration (PR 3/4)
src/BirraPoint.Contracts/<M>/IntegrationEvents/*.cs        # [EntityName]/[MessageUrn] attributes
src/Modules/BirraPoint.{Organization,Judging,Publication}/
    Integration/ → consumers (IConsumer<T>)                # PR 2
    Persistence/Migrations (drop legacy outbox/inbox)      # PR 3
    <Area>/DomainEvents/                                   # PR 4
src/BirraPoint.Host/Program.cs, appsettings*.json
src/BuildingBlocks/BuildingBlocks.Messaging/               # removed (PR 3)
tests/BuildingBlocks/BuildingBlocks.Messaging.Tests/       # removed (PR 3)
tests/BirraPoint.Api.IntegrationTests/IntegrationEvents/   # retargeted + new
tests/BirraPoint.Api.UnitTests/Architecture/               # new rules
infra/{azure,aws}/environments/prod/{variables,main}.tf    # messaging variables (PR 2)
Docs/deployment/{azure,aws}.md                             # drain runbook (PR 3)
```

**Structure Decision**: MassTransit runtime types live only in `BirraPoint.Common/Messaging/`, the Host and the module consumers; `Contracts/` uses only the attributes from `MassTransit.Abstractions` (abstractions-only package, no runtime).

## Complexity Tracking

| Deviation | Why needed | Simpler alternative rejected because |
|---|---|---|
| One shared messaging context instead of per-module outboxes | 8.5.12 cannot bind a scoped publish to one of several EF outboxes; MultiBus publishes bypass the outbox (R-108-2, spike) | Per-module outbox needs custom routing code (what the issue removes) or v9 (license) |
| Old dispatcher kept during PR 2 | Drains pending old rows with no manual copy (R-108-7) | Copy migration rejected in clarify |
