# Implementation Plan: Move background jobs to MassTransit consumers

**Branch**: `feature/151-jobs-on-masstransit` | **Date**: 2026-12-19 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/151-jobs-on-masstransit/spec.md`

## Summary

The six `BuildingBlocks.Jobs` job types become module-internal messages with one MassTransit consumer each, published
through the shared outbox of #108 (ADR-0045), so background work commits with the change that causes it and gets the
same retry, inbox and `_error` handling as integration events. The results pipeline is a consumer chain; Publication
keeps its own status (`ResultsPipeline`, `ResultEmailDelivery`) instead of the job rows, so the dispatch endpoints and
`DispatchProgress` keep their contracts. Status that must survive a failed attempt is written in a separate unit of
work (R-151-2). A correction waits for the first generation through a pending-refresh list on the pipeline row, not a
timer (R-151-4). Old job handlers become forwarders that drain into the new consumers; a guarded migration then drops
`DispatchJobs` (R-151-6). Three sequential PRs (clarify).

## Technical Context

**Language/Version**: C# 14 / .NET 10

**Primary Dependencies**: MassTransit 8.5.12 (+ EF Core outbox, PostgreSQL SQL transport) and MediatR 12.5.x, already in the stack; no new package

**Storage**: PostgreSQL 16 / Neon. New: `publication."ResultsPipelines"`, `publication."ResultEmailDeliveries"`, `organization."Invitations"."SendQueuedAt"`. Removed (PR 3): `jobs."DispatchJobs"`, schema `jobs` and its migrations history

**Testing**: xUnit; integration tests with `WebApplicationFactory` + Testcontainers PostgreSQL on the real transport (as #108); Mailpit-free fake `IEmailSender`/`IKeycloakAdminClient` already used by the dispatch and judges tests

**Target Platform**: Linux containers (ACA / ECS Fargate), local Aspire

**Project Type**: Modular monolith web service

**Performance Goals**: unchanged API budgets; pipeline step reaction ≤ 1 s after commit locally (SC-042 of #108 applies to the new messages)

**Constraints**: Neon compute budget (FR-129/FR-143: no polling loop of our own); single shared connection + transaction per scope (FR-096); no module-to-module references; slices never publish directly (FR-131)

**Scale/Scope**: 6 job types, 2 modules, ~1,060 lines of `BuildingBlocks.Jobs` + its tests removed, ~10 slices/handlers touched

## Constitution Check

| Gate | Status |
|---|---|
| Stack binding (§Technology) | **PATCH amendment** 1.7.0 → 1.7.1: the MassTransit line in §Technology says "integration events between modules"; it is widened to "integration events and in-module background work" and the DB job queue mention (if any) removed. No new dependency. Lands in PR 1 before code. |
| No paid dependencies / micro-deps | Pass: no new package; removes ~1,000 own lines. |
| Modular boundaries | Pass: background messages are module-internal (`<Area>/Jobs/`), never in `Contracts/`; architecture tests kept. |
| TDD | Pass: each PR starts with failing integration tests (tasks.md phase order). |
| Blind anonymity | Pass: payloads ids only; no message is consumed by Judging. |
| Contract-first | Pass: `data-model.md` (living) amended in PR 1 for all three PRs' entities; `rest-api.md` and `signalr-hub.md` unchanged (FR-137, FR-138); background message names listed in `integration-events.md` §Background messages (module-internal, for operators reading queues). |
| Immutability / state machine / scoring | Not affected. |
| Security | Pass: no secret in messages (temporary passwords still generated inside the consumer); error logs keep the #108 fault log (type, id, consumer; no body). |

Post-design re-check: same result; only the PATCH amendment.

## Delivery (three sequential PRs, clarification)

| PR | Scope | Closes |
|---|---|---|
| 1 | Spec, plan, tasks; constitution 1.7.1; ADR-0047 (pipeline shape, status ownership, isolated status writes, cutover); living contracts amended; `IIsolatedWriter`; **verification tests** (internal record routing, `GetRetryAttempt` counting, isolated write survives rollback); Organization: `ProvisionJudgeAccount` + `SendInvitation` consumers, domain events from Register/Consolidate/Notify/Resend, `Invitation.SendQueuedAt` + backfill migration, Organization forwarders | refs #151 |
| 2 | Publication: `ResultsPipeline`, `ResultEmailDelivery` + migration with backfill; `CompetitionFinalized`/`EvaluationCorrected` consumers start the chain directly; `GeneratePdfs`, `BundleZip`, `SendResultEmail`, `RefreshResults` consumers; `GetStatus`, `GetArchive`, `Retry` read/write the new entities (Retry through a domain event); `DispatchProgress` from consumers; Publication forwarders | refs #151 |
| 3 | Remove `BuildingBlocks.Jobs` (+ tests, solution entries), `JobsDbContext` + migrations, `DispatchJobType`, `DispatchJobQueries`, `DispatchProgressObserver`, forwarders, `Dispatch` settings, Terraform `dispatch_poll_interval` (both roots + tests); `DropLegacyJobs` guarded migration in `MessagingDbContext` + startup drain check (migration-safety); runbook drain step; living doc, CLAUDE.md, modules.md, quickstart | Closes #151 |

## Approach

**Common (PR 1)** — `src/BirraPoint.Common/Persistence/IIsolatedWriter.cs` (+ `IsolatedWriter`, registered in
`AddBirraPointPersistence`/`DbContextRegistration`): `Task RunAsync(Func<IServiceProvider, CancellationToken, Task> write, CancellationToken)`
creates an async scope, runs `write`, the write calls `SaveChangesAsync` on its module context (own connection and
transaction via `SharedTransactionInterceptor`), then flushes that scope's `IAfterCommit`. Helper
`BackgroundAttempt.From(ConsumeContext, MessagingOptions)` → `(Number, IsFinal)`. `SliceSideEffectTests` allows the
`Jobs` namespace segment (consumers are not slices).

**Organization (PR 1)** — `Judges/Jobs/`: `ProvisionJudgeAccount` record + `ProvisionJudgeAccountConsumer`;
`SendInvitation` record + `SendInvitationConsumer` (R-151-5); `LegacyJobForwarders` (two `IJobHandler`s publishing the
new messages). `Domain/Judge.RequestAccount()` → `JudgeAccountRequested`; `Domain/Invitation.QueueSend()`/`Resend()`
→ `InvitationSendQueued`; handlers in `Judges/DomainEvents/` publish through `IOutboxPublisher`. Slices
`Judges/Register`, `Import/ConsolidateJudges`, `Judges/Notify`, `Judges/ResendInvitation` lose `IJobQueue`,
`JobsDbContext`, `IJobWakeUp`. `NotifyJudgesRules.JudgeIdsWithInFlightInvitation` goes away (selection by
`SendQueuedAt IS NULL`). Migration `InvitationSendQueuedAt` (column + backfill from in-flight `SendInvitation` jobs).

**Publication (PR 2)** — `Domain/ResultsPipeline` (aggregate: `Start`, `MarkSheets*`, `MarkArchive*`,
`RequestRefresh(entryId)`, `TakePendingRefreshes()`), `Domain/ResultEmailDelivery` (`MarkRunning`, `MarkSent`,
`RecordFailedAttempt(n, error, final)`, `Retry()` → `ResultEmailRetryRequested`); configurations; migration
`ResultsPipelineAndDeliveries` (tables + backfill, R-151-6). `Dispatch/Jobs/`: records + consumers
`GeneratePdfsConsumer`, `BundleZipConsumer`, `SendResultEmailConsumer`, `RefreshResultsConsumer`;
`StartPipelineOnCompetitionFinalized`, `RequestRefreshOnEvaluationCorrected` replace the two staging consumers and
`ResultsPipelineStaging`; `DispatchProgressNotifier` (pushes `{ jobType, status, detail }` to organizers). Slices:
`GetStatus` reads `ResultEmailDeliveries`; `GetArchive` reads `ResultsPipeline.ArchiveStatus` (`Pending` when absent);
`Retry` calls `delivery.Retry()` on `Failed` rows of the requested participants; `Dispatch/DomainEvents/` handler
publishes `SendResultEmail`. Forwarders for the four old types.

**Removal (PR 3)** — as in the delivery table. `StartupMigrations` runs the drain check (count of `Pending`/`Running`
rows when `jobs."DispatchJobs"` exists) before any migration and stops startup with a message naming the runbook step.
`LegacyDatabaseGuard` untouched. Aspire/appsettings/Terraform: drop `Dispatch__*`.

## Test strategy

- **Verification** (PR 1, qa-engineer, kept as tests): internal background record published by a domain-event
  handler reaches its consumer; `GetRetryAttempt()` sequence 0..n-1 under `Messaging:Retry`; an `IIsolatedWriter`
  write commits although the consumer then throws and its own writes roll back.
- **Organization flows** (PR 1): register ⇒ one provisioning call per judge, no email; rollback of a registration ⇒
  no provisioning; Notify ×2 concurrently ⇒ one email per judge (existing `NotifyJudges` tests retargeted);
  resend ⇒ one more email; redelivery of the same message id ⇒ no second call/email; always-failing SMTP ⇒
  `Failed`, attempts = configured attempts, `_error` row; forwarder: a seeded pending `SendInvitation` job is sent
  through the new consumer; backfill migration test.
- **Publication flows** (PR 2): finalize ⇒ sheets, archive, N deliveries `Completed`, N emails (SC-047), also with
  every step's message delivered twice; `DispatchProgress` sequence `GeneratePdfs Running/Completed`,
  `BundleZip Running/Completed` via `HubTestClient`; failing email ⇒ `Failed` with attempts/last error ⇒ retry ⇒
  `Completed`; correction during generation ⇒ refresh queued on the pipeline row and applied after the archive
  (stored sheet has corrected total); correction after ⇒ sheet + archive refreshed, no email; restart mid-pipeline
  ⇒ continues; backfill migration test from seeded job rows. Existing `Dispatch*ApiTests` retargeted (contract
  unchanged).
- **Removal** (PR 3): guarded migration fails with a `Pending` row and succeeds when drained; startup drain check;
  architecture test: no reference to `BuildingBlocks.Jobs` (SC-051).
- **Unit**: aggregates (`ResultsPipeline` refresh list, `ResultEmailDelivery` transitions, `Invitation.QueueSend`),
  `BackgroundAttempt`.
- **Frontend**: no change; Jest untouched. E2E (dispatch + judges notify specs) once on PR 2 by the user at PR time.
- **Infra** (PR 3): `terraform test` both roots after removing `dispatch_poll_interval`.

## Owning agents

| Area | Agent |
|---|---|
| Verification, flow, migration-guard and backfill integration tests | qa-engineer |
| `IIsolatedWriter`, messages, consumers, aggregates, domain events, slices, migrations, removal | backend-engineer |
| Terraform variables/tests, env wiring | infra-engineer |
| Constitution 1.7.1, ADR-0047, living contracts (main session in PR 1 before code), living doc, CLAUDE.md, modules.md, runbooks | docs-keeper |

## Project Structure

### Documentation (this feature)

```text
specs/151-jobs-on-masstransit/
├── spec.md  plan.md  research.md  data-model.md  quickstart.md  tasks.md
└── checklists/requirements.md
```

Living contracts amended (not copied): `specs/001-birrapoint-mvp/data-model.md` (§Invitation, §DispatchJob → removed
after PR 3, new §ResultsPipeline, §ResultEmailDelivery), `specs/001-birrapoint-mvp/contracts/integration-events.md`
(§Background messages).

### Source Code (repository root)

```text
.specify/memory/constitution.md                                   # 1.7.1 (PR 1)
Docs/adrs/0047-background-work-on-masstransit.md                   # PR 1
src/BirraPoint.Common/Persistence/IIsolatedWriter.cs              # PR 1
src/BirraPoint.Common/Messaging/BackgroundAttempt.cs              # PR 1
src/Modules/BirraPoint.Organization/
    Domain/{Judge,Invitation,JudgeDomainEvents}.cs                # PR 1
    Judges/Jobs/  Judges/DomainEvents/  Judges/{Register,Notify,ResendInvitation}/  Import/ConsolidateJudges/
    Persistence/{InvitationConfiguration.cs, Migrations/}         # SendQueuedAt + backfill
src/Modules/BirraPoint.Publication/
    Domain/{ResultsPipeline,ResultEmailDelivery,DispatchDomainEvents}.cs           # PR 2
    Dispatch/Jobs/  Dispatch/DomainEvents/  Dispatch/{GetStatus,GetArchive,Retry}/
    Persistence/{ResultsPipelineConfiguration,ResultEmailDeliveryConfiguration}.cs, Migrations/
src/BirraPoint.Host/{Program.cs, Realtime/DispatchProgressObserver.cs, Common/Persistence/StartupMigrations.cs, appsettings*.json}  # PR 3
src/BirraPoint.Common/{Domain/DispatchJobType.cs, Persistence/DispatchJobQueries.cs, Persistence/Jobs/}           # removed PR 3
src/BirraPoint.Common/Persistence/Messaging/Migrations/*_DropLegacyJobs.cs        # PR 3
src/BuildingBlocks/BuildingBlocks.Jobs/  tests/BuildingBlocks/BuildingBlocks.Jobs.Tests/                         # removed PR 3
tests/BirraPoint.Api.IntegrationTests/{BackgroundWork/, Modules/Organization/Judges/, Modules/Publication/Dispatch/, Persistence/}
tests/BirraPoint.Api.UnitTests/{Architecture/, Modules/Organization/, Modules/Publication/}
infra/{azure,aws}/environments/prod/{variables,main}.tf + tests/                  # PR 3
Docs/deployment/{azure,aws}.md                                                    # PR 3 runbook
```

**Structure Decision**: background messages and consumers live in the existing `<Area>/Jobs/` folders (CLAUDE.md
layout), so no new folder convention; `IIsolatedWriter` sits next to the shared unit of work in Common.

## Complexity Tracking

| Deviation | Why needed | Simpler alternative rejected because |
|---|---|---|
| Isolated status writes outside the consumer transaction | Attempts/`Running`/`Failed` must survive the rollback of a failed attempt (R-151-2) | `Fault<T>` loses per-attempt data; disabling the outbox loses idempotency |
| Old job worker kept during PR 1–2 as forwarder host | Drains jobs pending at deployment into the new consumers (R-151-6) | Manual copy or one-shot drop loses pending work (FR-142) |
| Backfill migrations read `jobs."DispatchJobs"` from module contexts | Keeps dispatch history and in-flight invitation markers across the cutover | Losing the history empties the dispatch view of already-finalized competitions |
