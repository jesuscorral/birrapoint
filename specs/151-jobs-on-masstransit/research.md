# Research: Move background jobs to MassTransit consumers

Decisions for #151. Library facts checked against MassTransit 8.5.12 (`MassTransit.Abstractions.xml` in the
restored package); behaviours marked *verify* are pinned by tests in PR 1 before the design relies on them.

## R-151-1 Background messages: publish through the shared outbox, one consumer per type

- **Decision**: Each job type becomes a module-internal message record in `<Area>/Jobs/` with a stable name
  (`[MessageUrn]`/`[EntityName]`, `<module>.<kebab-name>`, same convention as integration events) and exactly one
  consumer. Messages are published, not sent: from a slice through a domain-event handler and `IOutboxPublisher`
  (FR-131 stays), from a consumer also through the scoped `IOutboxPublisher` (inside a consumer it is captured by the consumer outbox, so the next step
  commits with the current step's writes and inbox row). Deviation from the first draft, which named `ConsumeContext.Publish`: one publisher for both call sites. Names keep the job type names so `DispatchProgress.jobType`
  is unchanged: `organization.provision-judge-account`, `organization.send-invitation`,
  `publication.generate-pdfs`, `publication.bundle-zip`, `publication.send-result-email`,
  `publication.refresh-results`. Payloads: ids only (`CompetitionId`, `JudgeId`, `ParticipantId`, `BeerEntryId`).
- **Rationale**: Reuses the #108 bus, outbox, inbox, retry and `_error` queues with zero new infrastructure; publish
  vs send makes no difference with one subscriber, and publish needs no endpoint addresses.
- *verify*: `internal sealed record` messages serialize and route (System.Text.Json, public primary constructor).
  If not, the records move to `public` inside the module with an architecture-test exception for `<Area>/Jobs/*`
  message records (ADR-0044 allows only `<M>Module` public today).
- **Alternatives**: `Send` to queue addresses (needs endpoint name conventions, no gain); keeping records in
  `Contracts/` (they are not cross-module, would widen the public surface).

## R-151-2 Status that must survive a failed attempt: separate unit of work

- **Problem**: The consumer outbox wraps `Consume` in one transaction. Today the job row (and `Invitation`) records
  `Running`, each failed attempt (`Attempts`, `LastError`) and the final `Failed`; with the consumer outbox a write
  made before the exception is rolled back with it.
- **Decision**: A small Common service, `IIsolatedWriter` (`RunAsync(Func<IServiceProvider, CancellationToken, Task>)`),
  opens a new DI scope (its own connection and transaction through the existing shared-transaction interceptor),
  runs the write and commits. Consumers use it for (a) `Running` at start and (b) a failed attempt, then rethrow so
  the library retries. Attempt number = `context.GetRetryAttempt() + 1` (method confirmed in 8.5.12); the attempt is
  final when it equals `Messaging:Retry:Attempts`: status `Failed`, otherwise `Pending` (as the old backoff state).
  Success (`Completed`, `Sent`) is written inside the consumer transaction, atomically with the next step and the
  inbox row. Realtime pushes after the isolated commit, or through `IAfterCommit` for the consumer commit.
- *verify*: `GetRetryAttempt()` is 0 on the first attempt and increments per in-memory retry with the configured
  `UseMessageRetry`; a consumer restart (redelivery) restarts the count (acceptable: attempts are informational).
- **Alternatives**: `Fault<T>` consumer for the final state (no per-attempt data, fault publish timing with the
  outbox unclear); consumer catches and never rethrows (re-implements retry); turning the outbox off for these
  endpoints (loses inbox idempotency and atomic next-step publish).

## R-151-3 Results pipeline as a consumer chain with a Publication-owned pipeline row

- **Decision** (clarify): `CompetitionFinalized` consumer creates `ResultsPipeline` (one row per competition, both
  stages `Pending`) and publishes `GeneratePdfs` → consumer renders every sheet, sets `SheetsStatus = Completed`,
  publishes `BundleZip` → consumer builds the archive, locks the pipeline row (`FOR UPDATE`), sets
  `ArchiveStatus = Completed`, creates one `ResultEmailDelivery` (`Pending`) per participant that has none and
  publishes `SendResultEmail` for each → consumer sends and marks `Completed`.
- Idempotency beyond the inbox (a second `CompetitionFinalized` with a new message id, a replayed step): each consumer
  is a no-op when its stage is already `Completed`; `ResultEmailDelivery` is unique per `(CompetitionId,
  ParticipantId)` and `SendResultEmail` skips `Completed`. Replaces the old "already queued" job-table checks.
- Long work (PDF rendering, ZIP) runs inside the consume transaction (Read Committed); acceptable at competition sizes
  (hundreds of entries); the transport lock timeout must exceed it (*verify*, default SQL transport lock duration).

## R-151-4 Refresh waits without a timer (FR-139, closes the ADR-0042 race)

- **Decision**: `RefreshResults` consumer locks the pipeline row. If the competition is not `Finalized` or has no
  pipeline → no effect. If `ArchiveStatus != Completed` → adds `BeerEntryId` to `ResultsPipeline.PendingRefreshEntryIds`
  and completes (no retry attempt used). Otherwise it regenerates that entry's sheet (if stored) and rebuilds the
  archive (if stored). `BundleZip`, under the same row lock, publishes one `RefreshResults` per pending entry and
  clears the list when it completes the archive. Every refresh therefore runs after the first generation's writes,
  so an older generation never overwrites a correction.
- **Rationale**: No scheduler, no polling, deterministic; the lock serialises the check against the stage change.
- **Alternatives**: `context.Defer` / scheduled redelivery (needs the SQL message scheduler and delayed polling,
  costs Neon compute); saga (rejected in clarify).

## R-151-5 Organization: provisioning and invitations

- `ProvisionJudgeAccount`: `Judge.RequestAccount()` raises `JudgeAccountRequested` from Register and
  ConsolidateJudges (same judges as today); the domain-event handler publishes the message. Consumer uses the
  idempotent `EnsureUserWithTemporaryPasswordAsync`. Guard: skips unless the invitation is `Pending` AND
  `SendQueuedAt` is null. Separate endpoints consume in parallel (the old FIFO worker ran provisioning before the
  send), and a late provisioning would reset the temporary password the invitation email just delivered; the send
  consumer provisions the account itself. No status.
- `SendInvitation`: `Invitation` gains `SendQueuedAt` (nullable, not exposed). `Invitation.QueueSend()` (Notify) and
  `Invitation.Resend()` (ResendInvitation: back to `Pending`) set it and raise `InvitationSendQueued`; the handler
  publishes the message `{competitionId, judgeId, queuedAt}`, where `queuedAt` is the `SendQueuedAt` stamp (stored
  truncated to whole microseconds). Notify (competition row still locked `FOR UPDATE`) selects `Pending` invitations with
  `SendQueuedAt IS NULL`, so overlapping notifies never double-queue (FR-140) without reading `DispatchJobs`.
  Consumer: sends only when the message `queuedAt` equals the invitation's current `SendQueuedAt`, so a resend during
  an earlier message's retries makes the older message a no-op (FR-140: one send per queue); success → `Sent`, `SentAt`,
  `SendQueuedAt = null` in the consumer transaction; failed attempt → `Attempts++`, `LastError`, `Failed` through
  `IIsolatedWriter` (as today, every failed attempt shows `Failed`), and the final attempt also clears
  `SendQueuedAt` so Notify/resend can queue it again. The failure write only touches the invitation while the stamp
  still matches.

## R-151-6 Cutover: forwarders drain, a guarded drop removes the table

- PR 1 (Organization) and PR 2 (Publication): the enqueue sites stop writing `DispatchJobs`. The old `IJobHandler`
  implementations become **forwarders**: they publish the new message through `IOutboxPublisher` and commit the
  messaging context, so jobs still pending at deployment (or retried by the old worker) run on the new consumers.
  `JobWorker` stays registered only for that.
- Backfill migrations (reading `jobs."DispatchJobs"` when it exists, `to_regclass` guard):
  - Organization (PR 1): `SendQueuedAt = now()` for invitations with a `Pending`/`Running` `SendInvitation` job.
  - Publication (PR 2): one `ResultEmailDelivery` per `SendResultEmail` job (status, attempts, last error copied;
    `Running` copied as `Pending`); one `ResultsPipeline` per competition with a `GeneratePdfs` job (stage statuses
    from the latest `GeneratePdfs`/`BundleZip` job, `Pending` when absent). Dispatch history of finalized
    competitions stays visible.
- PR 3: `BuildingBlocks.Jobs`, its tests, `JobsDbContext` (+ migrations, design-time factory), `DispatchJobType`,
  `DispatchJobQueries`, `DispatchProgressObserver`, forwarders, `Dispatch` settings and the Terraform
  `dispatch_poll_interval` variables are removed. A `MessagingDbContext` migration `DropLegacyJobs` raises an exception
  while any `jobs."DispatchJobs"` row is `Pending` or `Running`, else drops the table, `jobs.__EFMigrationsHistory`
  and the schema. Startup checks the drain before migrating anything (same pattern as #108 `DropLegacyOutbox`).
  Runbook: deploy PR 2's release, check `SELECT count(*) FROM jobs."DispatchJobs" WHERE "Status" IN ('Pending','Running')`
  returns 0, then deploy PR 3's release.
- PR 2 cutover residuals: Azure revisions overlap and AWS stops then starts, so an old revision can still finish the
  legacy chain after the backfill snapshot. `RefreshResultsConsumer` treats an existing `ResultsArchives` row as archive
  complete (creates or reconciles the pipeline row under the lock). Legacy `SendResultEmail` jobs completed by the old
  revision after the backfill leave their `ResultEmailDelivery` rows `Pending` (or missing) in `GET …/dispatch`; not
  engineered away. Rule: deploy PR 2's release only when no `DispatchJobs` row is `Pending`/`Running` and no competition
  is being finalized (same SQL check). The two integration-event consumers pin their original receive-queue names
  (`ConsumerDefinition` `EndpointName`) so queued events survive the deploy; renaming one must pin its name.

## R-151-7 DispatchProgress

- Same payload and values. Pushed by the Publication consumers: `Running` after the isolated `Running` write,
  `Completed` through `IAfterCommit`, `Pending`/`Failed` after the isolated failed-attempt write. `detail` carries the
  last error as today. `SliceSideEffectTests` allows `*.Jobs` namespaces (consumers are not slices).
- The host `DispatchProgressObserver` keeps serving the forwarders until PR 3 removes both.

## R-151-8 Residual double send

- A crash between the SMTP send and the consumer commit redelivers the message and sends again; identical to today's
  window between the send and the job's `Completed` write. Documented, not engineered away (would need an SMTP
  idempotency key, which SMTP lacks).
- Provisioning that reads the invitation before Notify commits but calls Keycloak after the send consumer's password
  reset can still reset the emailed temporary password. Recovery: the organizer resends the invitation.
