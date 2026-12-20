# Tasks: Move background jobs to MassTransit consumers

**Input**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [quickstart.md](./quickstart.md); living contracts [data-model.md](../001-birrapoint-mvp/data-model.md), [integration-events.md](../001-birrapoint-mvp/contracts/integration-events.md), [rest-api.md](../001-birrapoint-mvp/contracts/rest-api.md) §Results & dispatch and §Judges (unchanged), [signalr-hub.md](../001-birrapoint-mvp/contracts/signalr-hub.md) `DispatchProgress` (unchanged). Issue #151.
**Tests**: mandatory and first (constitution Principle III). Each test task is verified failing before its implementation task.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an unfinished task)
- Task ids stay in this file, commits and PRs. Never in code, comments or test names; cite FR-/SC-/US/ADR instead.
- Paths: Host `src/BirraPoint.Host/` (= `Host/`), Common `src/BirraPoint.Common/` (= `Common/`), modules `src/Modules/BirraPoint.<M>/` (= `<M>/`), integration tests `tests/BirraPoint.Api.IntegrationTests/` (= `IT/`), unit tests `tests/BirraPoint.Api.UnitTests/` (= `UT/`).
- PR boundaries (clarification): Phase 1–3 = PR 1, Phase 4 = PR 2, Phase 5–6 = PR 3.

## Phase 1: Governance (PR 1, before any code)

- [X] T001 Amend `.specify/memory/constitution.md` to 1.7.1 (PATCH): the MassTransit line covers integration events and in-module background work; drop any DB job queue mention; sync impact report; version reference in `CLAUDE.md` (FR-134)
- [X] T002 [P] `Docs/adrs/0047-background-work-on-masstransit.md` (Proposed → Accepted with PR 1): consumer chain, Publication-owned status, isolated status writes, refresh pending list, forwarders + guarded drop; ADR-0037 note that `BuildingBlocks.Jobs` is superseded; ADR-0045 follow-up link (FR-145)
- [X] T003 [P] Living contracts: `specs/001-birrapoint-mvp/data-model.md` §Invitation (`SendQueuedAt`), new §ResultsPipeline and §ResultEmailDelivery, §DispatchJob marked "removed by #151 (PR 3)"; `contracts/integration-events.md` new §Background messages (six names, ids-only payloads, module-internal) (FR-145)

## Phase 2: Foundation and verification (PR 1)

### Tests first

- [X] T004 [P] [US35] `IT/BackgroundWork/BackgroundMessagingVerificationTests.cs` on the real transport: (a) an `internal sealed record` message published from a domain-event handler reaches its internal consumer and a rollback publishes nothing (FR-134); (b) `GetRetryAttempt()` yields 0..Attempts-1 under `Messaging:Retry` and the message then lands in `<queue>_error` while another message is processed (FR-135, SC-049); (c) a write through `IIsolatedWriter` stays committed when the consumer then throws and its own writes roll back (R-151-2)
- [X] T005 [P] [US35] `UT/Common/Messaging/BackgroundAttemptTests.cs`: attempt number and `IsFinal` from retry attempt and configured attempts
- [X] T006 [P] `UT/Architecture/SliceSideEffectTests.cs`: `*.Jobs` namespaces may take `IEventPublisher`/`IOutboxPublisher`; slices still may not (FR-131 kept)

### Implementation

- [X] T007 `Common/Persistence/IIsolatedWriter.cs` + `IsolatedWriter` (new async scope, own connection/transaction through the shared-transaction interceptor, flushes that scope's `IAfterCommit`), registered with the persistence services
- [X] T008 [P] `Common/Messaging/BackgroundAttempt.cs` (`From(ConsumeContext, MessagingOptions)`)
- [X] T009 (not needed: T004(a) confirmed internal records route) If T004(a) shows internal records cannot route: make background records `public` in `<Area>/Jobs/` and add the matching exception to `UT/Architecture/ModuleLayoutTests.cs` (R-151-1)

**Checkpoint**: T004 green; otherwise stop and revisit R-151-1/R-151-2 with the user.

## Phase 3: Organization on consumers (PR 1) — US34

### Tests first

- [X] T010 [P] [US34] `IT/Modules/Organization/Judges/JudgeBackgroundWorkTests.cs`: register ⇒ one provisioning call per judge, no email; registration rolled back ⇒ no call; same provisioning message delivered 3× ⇒ one call; resend ⇒ exactly one more email and `SendQueuedAt` cleared; same invitation message delivered 3× ⇒ one email; always-failing SMTP ⇒ invitation `Failed`, attempts = configured attempts, `SendQueuedAt` cleared, message in `_error` (FR-140, FR-141, SC-048)
- [X] T011 [P] [US34] Retarget `IT/Modules/Organization/Judges/Features/NotifyJudges/*` and `RegisterJudges/*`, `IT/Modules/Organization/Import/Features/ConsolidateJudgeImport/*`, `JudgesApiTestBase`, `ImportApiTestBase` from `DispatchJobs` assertions to consumer effects; two concurrent Notify calls ⇒ one email per judge (SC-048)
- [X] T012 [P] [US34] `UT/Modules/Organization/Domain/InvitationTests.cs`: `QueueSend` only from `Pending` with no queued send, `Resend` from any status, both raise `InvitationSendQueued`; `Judge.RequestAccount` raises `JudgeAccountRequested`
- [X] T013 [P] [US35] `IT/Persistence/InvitationSendQueuedBackfillTests.cs`: seeded `Pending`/`Running` `SendInvitation` jobs ⇒ `SendQueuedAt` set on those invitations only; a seeded pending `SendInvitation` job drained by the old worker is sent through the new consumer (forwarder, FR-142)

### Implementation

- [X] T014 [US34] `Organization/Domain/`: `Invitation.SendQueuedAt`, `QueueSend()`, `Resend()`, `MarkSent()`, `RecordFailedAttempt(error, final)`; `Judge.RequestAccount()`; domain events `JudgeAccountRequested`, `InvitationSendQueued`; `Persistence/InvitationConfiguration.cs`
- [X] T015 [US34] Migration `InvitationSendQueuedAt` (column + `to_regclass`-guarded backfill from `jobs."DispatchJobs"`), migration-safety review
- [X] T016 [US34] `Organization/Judges/Jobs/`: `ProvisionJudgeAccount` + consumer (guard: invitation `Pending` and `SendQueuedAt` null), `SendInvitation` + consumer (skip unless the message's `QueuedAt` equals the invitation's `SendQueuedAt`; success in consumer transaction; failed attempt through `IIsolatedWriter`); `Judges/DomainEvents/` handlers publish them; `OrganizationModule` registers consumers
- [X] T017 [US34] Slices `Judges/Register`, `Import/ConsolidateJudges`, `Judges/Notify` (select `Pending` with `SendQueuedAt IS NULL` under the competition lock), `Judges/ResendInvitation` use the aggregate methods; drop `IJobQueue`/`JobsDbContext`/`IJobWakeUp` and `NotifyJudgesRules.JudgeIdsWithInFlightInvitation` (+ its unit tests)
- [X] T018 [US35] Old `ProvisionJudgeAccountHandler`/`SendInvitationHandler` become forwarders (publish the new message, commit the messaging context)

**Checkpoint PR 1**: backend build, format, unit and integration suites green; PR opened (refs #151).

## Phase 4: Publication pipeline on consumers (PR 2) — US33

### Tests first

- [X] T019 [P] [US33] `IT/Modules/Publication/Dispatch/ResultsPipelineFlowTests.cs`: finalize ⇒ one sheet per entry (incl. unassigned entries), archive, N deliveries `Completed`, N emails; every step's message delivered twice ⇒ same counts (SC-047); restart between steps ⇒ continues without repeating completed emails
- [X] T020 [P] [US33] Same folder `DispatchProgressFlowTests.cs` (`HubTestClient`): `GeneratePdfs Running/Completed`, `BundleZip Running/Completed`, `SendResultEmail` per participant, payload shape unchanged (FR-138)
- [X] T021 [P] [US33] Same folder `ResultEmailFailureTests.cs`: failing SMTP ⇒ `Pending` between attempts, then `Failed` with attempts and last error, `_error` row; `POST …/dispatch/retries` ⇒ `Completed`; retry of a `Completed`/`Pending` participant ignored (FR-137)
- [X] T022 [P] [US33] Same folder `RefreshAfterCorrectionTests.cs`: correction while the archive is not built ⇒ entry in the pending list, applied after the archive, stored sheet and ZIP show the corrected total; correction after ⇒ sheet + ZIP refreshed, no email; non-finalized competition ⇒ no effect (FR-139)
- [X] T023 [P] [US33] Retarget `DispatchApiTestBase`, `DispatchPipelineApiTests`, `DispatchWakeUpTests` (deleted, it only tested the old wake-up; `DispatchConcurrencyTests` stays on the old worker until PR 3), `GetResultsArchiveApiTests`, `RetryDispatchApiTests`, `IntegrationEvents/CompetitionFinalizedFlowTests`, `EvaluationCorrectedFlowTests`, `CompetitionFinalizationAtomicityTests` to the new entities; contracts unchanged (SC-050)
- [X] T024 [P] [US33] `UT/Modules/Publication/Domain/ResultsPipelineTests.cs`, `ResultEmailDeliveryTests.cs` (transitions, pending refresh list, `Retry` only from `Failed`)
- [X] T025 [P] [US35] `IT/Persistence/DispatchHistoryBackfillTests.cs`: seeded job rows ⇒ deliveries and pipeline rows as R-151-6; seeded pending `BundleZip` job drained by the old worker runs on the new consumer

### Implementation

- [X] T026 [US33] `Publication/Domain/ResultsPipeline.cs`, `ResultEmailDelivery.cs`, domain event `ResultEmailRetryRequested`; configurations; migration `ResultsPipelineAndDeliveries` (tables, unique `(CompetitionId, ParticipantId)`, guarded backfill), migration-safety review
- [X] T027 [US33] `Publication/Dispatch/Jobs/`: records + `GeneratePdfsConsumer`, `BundleZipConsumer` (row lock, deliveries, pending refreshes), `SendResultEmailConsumer`, `RefreshResultsConsumer`; `StartPipelineOnCompetitionFinalized`, `RequestRefreshOnEvaluationCorrected` replace the staging consumers and `ResultsPipelineStaging`; `DispatchProgressNotifier`; `PublicationModule` registrations
- [X] T028 [US33] Slices `Dispatch/GetStatus`, `Dispatch/GetArchive`, `Dispatch/Retry` on the new entities; `Dispatch/DomainEvents/` handler publishes `SendResultEmail` on `ResultEmailRetryRequested`
- [X] T029 [US35] Old Publication job handlers become forwarders

**Checkpoint PR 2**: backend suites green; user runs the dispatch and judges E2E specs at PR time; PR opened (refs #151).

## Phase 5: Removal (PR 3) — US35

### Tests first

- [X] T030 [P] [US35] `IT/Persistence/LegacyJobsDropMigrationTests.cs`: `DropLegacyJobs` fails with a `Pending` or `Running` row, succeeds when drained and removes the `jobs` schema; startup drain check stops before migrating anything (FR-142)
- [X] T031 [P] [US35] `UT/Architecture/ModuleBoundaryScannerTests.cs`/`DbContextModelTests.cs`: no project references `BuildingBlocks.Jobs`; no `JobsDbContext` (SC-051)

### Implementation

- [X] T032 [US35] Delete `src/BuildingBlocks/BuildingBlocks.Jobs/`, `tests/BuildingBlocks/BuildingBlocks.Jobs.Tests/`, solution entries, `Common/Persistence/Jobs/`, `Common/Domain/DispatchJobType.cs`, `Common/Persistence/DispatchJobQueries.cs` (+ `UT` tests), `IT/.../Publication/Dispatch/DispatchConcurrencyTests.cs` (tests the old worker), `Host/Realtime/DispatchProgressObserver.cs`, forwarders, `Dispatch` settings in `appsettings*.json` and Aspire; `StartupMigrations` drops Jobs and adds the drain check
- [X] T033 [US35] `MessagingDbContext` migration `DropLegacyJobs` (guard + drop), migration-safety review
- [X] T034 [P] [US35] Infra: remove `dispatch_poll_interval` and `Dispatch__SafetyNetPollInterval` from `infra/azure/environments/prod/` and `infra/aws/environments/prod/` (+ `tests/`), `terraform test` both roots (FR-143)

## Phase 6: Docs (PR 3, docs-keeper)

- [X] T035 `Docs/arquitectura_viva.md` (background work section, modules, debt: remove the job-worker items), `Docs/modules.md`, `CLAUDE.md` (layout `<Area>/Jobs/` = background messages + consumers; Backend conventions §Background), `quickstart.md` of this feature verified, `Docs/deployment/{azure,aws}.md` drain step before PR 3's release, ADR-0047 final, `data-model.md` §DispatchJob removed (FR-145)

## Dependencies

- Phase 1 → Phase 2 → Phase 3 (PR 1). Phase 4 needs PR 1 merged (`IIsolatedWriter`, `BackgroundAttempt`, rule change). Phase 5–6 need PR 2 deployed and drained (runbook).
- Inside each phase: tests first (verified failing), then implementation; [P] tasks touch different files.
- qa-engineer: T004, T010, T011, T013, T019–T023, T025, T030. backend-engineer: T005–T009, T012, T014–T018, T024, T026–T029, T031–T033. infra-engineer: T034. docs-keeper: T001–T003 (main session drafts T001–T003 before code), T035.
