# Tasks: Replace the custom messaging block with MassTransit

**Input**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [quickstart.md](./quickstart.md); living contracts [integration-events.md](../001-birrapoint-mvp/contracts/integration-events.md), [signalr-hub.md](../001-birrapoint-mvp/contracts/signalr-hub.md), [data-model.md](../001-birrapoint-mvp/data-model.md). Issue #108.
**Tests**: mandatory and first (constitution Principle III). Each test task is verified failing before its implementation task.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an unfinished task)
- Task ids stay in this file, commits and PRs. Never in code, comments or test names; cite FR-/SC-/US/ADR instead.
- Paths: Host `src/BirraPoint.Host/` (= `Host/`), Common `src/BirraPoint.Common/` (= `Common/`), Contracts `src/BirraPoint.Contracts/` (= `Contracts/`), modules `src/Modules/BirraPoint.<M>/` (= `<M>/`), integration tests `tests/BirraPoint.Api.IntegrationTests/` (= `IT/`), unit tests `tests/BirraPoint.Api.UnitTests/` (= `UT/`).
- PR boundaries (clarification): Phase 1–2 = PR 1, Phase 3–4 = PR 2, Phase 5 = PR 3, Phase 6–7 = PR 4.

## Phase 1: Governance (PR 1, before any code)

- [X] T001 Amend `.specify/memory/constitution.md` to 1.7.0 (MINOR): Backend stack adds MassTransit 8.x (Apache 2.0, pinned) with the PostgreSQL SQL transport and EF Core outbox; Dapr limited to secrets, Dapr pub/sub not adopted; sync impact report; update the version reference in `CLAUDE.md` (FR-122)
- [X] T002 [P] `Docs/adrs/0045-masstransit-for-integration-events.md` → Accepted, Decision updated with the MultiBus finding (R-108-2) and the drain-then-drop cutover (R-108-7); `Docs/adrs/0042-integration-events-outbox.md` → Superseded by 0045 (FR-133)
- [X] T003 [P] Living contracts amended: `specs/001-birrapoint-mvp/contracts/integration-events.md` (envelope, names, delivery) and `specs/001-birrapoint-mvp/data-model.md` §Messaging tables (FR-133) — drafted with the plan; verify on review

## Phase 2: Spike (PR 1) — confirms the mechanism before publishers move (FR-123, FR-129)

- [X] T004 Pin `MassTransit`, `MassTransit.EntityFrameworkCore`, `MassTransit.SqlTransport.PostgreSql`, `MassTransit.Abstractions` 8.5.12 in `Directory.Packages.props`; reference them from `IT/BirraPoint.Api.IntegrationTests.csproj` only (production references follow in PR 2)
- [X] T005 [US30] Spike tests `IT/IntegrationEvents/MassTransitOutboxSpikeTests.cs` on a Testcontainers database with two test contexts sharing one connection and the unit-of-work interceptors, the shared-outbox topology (MultiBus rejected by this spike, R-108-2): (a) a publish through the shared EF bus outbox (context A) from a scope that saves only context B commits the outbox row (FR-096); (b) rollback ⇒ no outbox row and no delivery; (c) a consumer with `UseEntityFrameworkOutbox<A>` runs its Read Committed transaction on the scope's shared connection and the shared-transaction interceptor observes its commit; (d) the same `MessageId` sent 3× ⇒ one effect (R-108-2)
- [X] T006 [US31] Spike test in the same file: consumer that always throws ⇒ 5 attempts with exponential backoff, message in `<queue>_error`, other message delivered (R-108-5)
- [X] T007 Idle-activity measurement `IT/IntegrationEvents/MessagingIdleActivityTests.cs` (traited `Category=Measurement`, excluded from CI): 15 idle minutes with `pg_stat_statements`, one bus with four receive queues, transport + outbox delivery at candidate settings; reports queries/min, held `LISTEN` connections and the longest idle gap; record results and the chosen cloud defaults (or the "#152 moves forward" decision) in `research.md` R-108-4 (FR-129, SC-045)

**Checkpoint PR 1**: spike tests green, research R-108-4 filled; if (a) or (c) fail, stop and revisit R-108-2 with the user.

## Phase 3: Foundational registration (PR 2)

### Tests first

- [X] T008 [P] [US30] `UT/Architecture/MessagingArchitectureTests.cs`: no `MassTransit` type in `Contracts/` except attributes; modules never depend on `IBus`/`IBusControl` (root publish bypasses the outbox; only `IOutboxPublisher`); no module maps the `messaging` schema; modules still reference no other module (FR-123, FR-132)
- [X] T009 [P] [US30] `IT/IntegrationEvents/MessagingSchemaTests.cs` rewritten: `transport` schema exists after startup; `InboxState`/`OutboxState`/`OutboxMessage` exist in `messaging` (FR-122)
- [X] T010 [P] [US31] `UT/Common/Messaging/MessagingOptionsTests.cs`: defaults (5 attempts total, 1 s → 60 s, duplicate window 30 d, polling/query delay/maintenance at library defaults locally); validation rejects attempts < 1, intervals < 100 ms, duplicate window ≤ max retry span (FR-126, FR-127)

### Implementation

- [X] T011 `Common/Messaging/`: `MessagingOptions` (+ validator), `AddBirraPointMessaging(configuration)` (transport options from `ConnectionStrings:db`, schema `transport`, `TransportInfrastructureHostedService`, R-108-3; final faults use MassTransit's own fault log, no custom filter), and the scoped after-commit queue `IAfterCommit` flushed by `SharedTransactionInterceptor` on commit and cleared on rollback
- [X] T012 [P] Contracts: `[EntityName]` + `[MessageUrn]` on the four records in `Contracts/<M>/IntegrationEvents/` (R-108-6); `Contracts` references `MassTransit.Abstractions`
- [X] T013 `Common/Messaging/MessagingDbContext.cs` (schema `messaging`, MassTransit inbox/outbox entities) registered with `AddBirraPointDbContext`, migration `AddMassTransitOutbox` in `Common/Persistence/Messaging/Migrations` (migration-safety); `IOutboxPublisher` over the scoped `IPublishEndpoint` (FR-123)
- [X] T014 [P] Consumer registration hook so each module (`<M>Module.AddServices`) registers its consumers with the one bus; endpoint callback with retry `Exponential(4, 1 s, 60 s, 2 s)`, `UseEntityFrameworkOutbox<MessagingDbContext>`, polling (FR-124, FR-126)
- [X] T015 [P] Integration test: the transport starts and creates its schema/role from `ConnectionStrings:db` alone, no extra credentials (R-108-3)
- [X] T016 `Host/Program.cs` + `appsettings*.json`: replace `AddMessaging` registration with `AddBirraPointMessaging`; `Messaging` section for the new options; old block's dispatcher kept with no `Publishes`/`Outbox` registrations (drain only, R-108-7)
- [X] T017 [P] Infra: Terraform variables `messaging_poll_interval`, `messaging_outbox_query_delay`, `messaging_maintenance_interval` (default 10 min, R-108-4) wired to `Messaging__Transport__PollingInterval`/`Messaging__Outbox__QueryDelay`/`Messaging__Transport__MaintenanceInterval`; transport uses the direct (non-pooled) Neon endpoint; Neon branch check (LISTEN vs suspend) written as a human step in `Docs/deployment/{azure,aws}.md` in `infra/azure/environments/prod/` and `infra/aws/environments/prod/`, with `terraform test` assertions (FR-129)

## Phase 4: User Story 30 — the four events on MassTransit (PR 2, P1) 🎯 MVP

**Independent test**: `dotnet test IT --filter "FullyQualifiedName~IntegrationEvents"` green.

### Tests first

- [X] T018 [P] [US30] `IT/IntegrationEvents/CompetitionFinalizedFlowTests.cs`, `JudgeEmailChangedFlowTests.cs`, `TableJudgesChangedFlowTests.cs`, `EvaluationCorrectedFlowTests.cs` retargeted to the MassTransit tables: rollback ⇒ no message; commit ⇒ one reaction; 3 deliveries of the same `MessageId` ⇒ one effect; restart of the host between commit and delivery ⇒ delivered (FR-124, FR-125, SC-040)
- [X] T019 [P] [US30] `IT/IntegrationEvents/IntegrationEventAnonymityTests.cs`: serialized MassTransit bodies of messages consumed by Judging carry no entrant fields (FR-085, SC-046)
- [X] T020 [P] [US30] `IT/IntegrationEvents/IntegrationEventLatencyTests.cs`: p95 commit → reaction ≤ 1 s over 50 publishes (SC-042)
- [X] T021 [P] [US31] `IT/IntegrationEvents/ErrorQueueHostTests.cs` (replaces `DeadLetterHostTests.cs`): failing consumer ⇒ `_error` queue + error log without body; other messages delivered (SC-041); a message type with no consumer lands in `_skipped` and is kept (spec edge case)
- [X] T022 [P] [US30] `IT/IntegrationEvents/LegacyDrainTests.cs`: a row seeded in the old `organization.OutboxMessages` is still delivered by the old dispatcher to the reaction (R-108-7)

### Implementation

- [X] T023 [US30] Publishers move to `IOutboxPublisher`: `Organization/Competitions/ChangeState/Handler.cs`, `Organization/Judges/UpdateEmail/Handler.cs`, `Judging/Tables/Shared/TableAssignmentApplier.cs` (+ `Tables/Create`, `Tables/Update` handlers), `Judging/Evaluations/Correct/Handler.cs`
- [X] T024 [P] [US30] Consumers: `Organization/Integration/UpdateBosFlagsOnTableJudgesChanged.cs`, `Judging/Integration/AlertOrganizersOnJudgeConflict.cs` (realtime via `IAfterCommit`), `Publication/Dispatch/Jobs/StageGeneratePdfsOnCompetitionFinalized.cs`, `StageRefreshOnEvaluationCorrected.cs` become `IConsumer<T>`; the reaction logic moves to an internal service each so the old-block adapters (drain only) call the same code (FR-124, FR-125)
- [X] T025 [US30] Update `IT/Modules/Judging/Tables/CommonComponents/TableAssignmentApplierTests.cs` and `IT/Persistence/SharedTransactionTests.cs` to the new outbox; full backend suites + E2E green — backend suites green (unit 548, integration 477); E2E not green for a pre-existing reason (specs select English labels, UI is Spanish; known debt in `Docs/arquitectura_viva.md`), no frontend change in this PR

**Checkpoint PR 2**: all four flows on MassTransit, old outbox only drains.

## Phase 5: User Story 30 — remove the custom block (PR 3)

### Tests first

- [X] T026 [US30] `IT/Persistence/LegacyOutboxDropMigrationTests.cs`: the drop migration fails with a `Pending` row in `organization."OutboxMessages"` (or `judging`) and succeeds when drained (FR-128)
- [X] T027 [P] [US30] `UT/Architecture/MessagingArchitectureTests.cs`: no assembly references `BuildingBlocks.Messaging` (SC-043)

### Implementation

- [X] T028 [US30] Per-module-context migrations `DropLegacyOutbox` in Organization, Judging, Publication (guard `RAISE EXCEPTION` first, then drop `OutboxMessages`/`InboxMessages`); migration-safety review
- [X] T029 [US30] Delete `src/BuildingBlocks/BuildingBlocks.Messaging/`, `tests/BuildingBlocks/BuildingBlocks.Messaging.Tests/`, solution entries, `AddMessagingInterceptors` in `Common/Persistence/DbContextRegistration.cs`, the `ConfigureMessaging` calls and old adapters, the old `Messaging` settings, `IT/IntegrationEvents/MessagingDb.cs`; `.github/labeler.yml`/CI globs that name the block
- [X] T030 [P] Runbook drain step (query + order of deploys) in `Docs/deployment/azure.md` and `Docs/deployment/aws.md`; after the drain and once the legacy dispatcher is removed, run the Neon branch check from the same docs before deploying to a Neon-backed environment (R-108-4)

**Checkpoint PR 3**: SC-043 holds; all suites green.

## Phase 6: User Story 32 — domain events (PR 4, P3)

### Tests first

- [X] T031 [P] [US32] `UT/Common/Domain/EntityDomainEventsTests.cs`: `Raise` collects, `ClearDomainEvents` empties, events not mapped by EF
- [X] T032 [P] [US32] `IT/Persistence/DomainEventsInterceptorTests.cs`: events dispatched before commit; handler writes and outbox publishes commit with the change; rollback ⇒ no outbox row, no realtime push; events raised by handlers are dispatched (depth limit 10) (FR-130)
- [X] T033 [P] [US32] `UT/Architecture/SliceSideEffectTests.cs`: no slice `Handler` depends on `IEventPublisher` or `IOutboxPublisher` (FR-131, SC-044)

### Implementation

- [X] T034 [US32] `Common/Domain/IDomainEvent.cs`, `Entity` event list; `Common/Persistence/DomainEventsInterceptor.cs` registered in `DbContextRegistration`
- [X] T035 [P] [US32] Organization: `Competition` raises state-changed/finalized, `Judge` raises email-changed; handlers in `Competitions/DomainEvents/`, `Judges/DomainEvents/` publish integration events through `IOutboxPublisher` and enqueue `CompetitionStateChanged`; `ChangeState`, `UpdateEmail`, `Register` slices lose direct side effects
- [X] T036 [P] [US32] Judging: `TastingTable` (judges changed, order fixed, closed, judge removed), `Evaluation` (completed, corrected), `DiscrepancyAlert` (raised, resolved); handlers in `<Area>/DomainEvents/`; one discrepancy fan-out handler; `Submit`, `Adjust`, `CloseTable`, `FixOrder`, `Correct`, `Tables/Create`, `Tables/Update`, `LiveJudgeRemoval` lose direct side effects
- [ ] T037 [US32] Existing realtime tests (`IT/**/HubTestClient` users) and E2E green unchanged — realtime and integration tests green and unchanged; E2E pending (run at PR time)

## Phase 7: Polish and docs (PR 4)

- [X] T038 [P] docs-keeper: `Docs/arquitectura_viva.md` (messaging section, debt), `CLAUDE.md` (stack, layout, building blocks list), `specs/001-birrapoint-mvp/quickstart.md` (checked: no scenario describes how side effects are produced, no change), `Docs/modules.md`
- [ ] T039 Gates: `dotnet build`, `dotnet format --verify-no-changes`, unit + integration tests, `node .claude/hooks/guard.test.js`, `.github/scripts/check-no-task-ids.sh`; quickstart scenarios 1–4 — all gates green; quickstart scenarios pending with E2E (run at PR time)

## Dependencies

- Phase 1 → Phase 2 (spike) → Phase 3 → Phase 4 → Phase 5 → Phase 6 → Phase 7. Each phase boundary marked "Checkpoint" is a PR merge; the next PR branches from `main`.
- US31 tasks ride with the phase that introduces the mechanism (T006, T010, T021).
- Parallel: T014/T015/T017 after T011–T013; all [P] test tasks of a phase together.

## Implementation Strategy

MVP = PR 1 + PR 2 (four events on MassTransit; old block draining). PR 3 removes dead code once drained; PR 4 is the refactor to domain events with no behaviour change.
