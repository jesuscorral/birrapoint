# 0047 - Background work on MassTransit consumers

**Status:** Accepted, fully implemented (follow-up of [ADR-0045](0045-masstransit-for-integration-events.md); supersedes the job queue of [ADR-0037](0037-building-blocks-phase-2.md) and [ADR-0024](0024-lease-based-dispatchjob-claim.md); constitution v1.7.1). Amended by [ADR-0055](0055-applications-as-only-source-of-judges.md) (see below)
**Date:** 2026-12-19

## Context

After ADR-0045 integration events run on one MassTransit bus (PostgreSQL SQL transport, shared EF Core outbox/inbox
in schema `messaging`). Background work still runs on `BuildingBlocks.Jobs` (`DispatchJobs` table, ~1,060 lines): a
second home-grown queue with leases, `SKIP LOCKED`, retries, a safety-net poll and its own observer for
`DispatchProgress`. Publication makes a double hop (integration event → inbox → job row → worker).

Six job types: `ProvisionJudgeAccount`, `SendInvitation` (Organization); `GeneratePdfs`, `BundleZip`,
`SendResultEmail`, `RefreshResults` (Publication). The job rows also serve as status: the dispatch view
(`GET …/dispatch`), the archive `202` status, Notify's "already queued" check and the refresh deferral read them.

Constraints: no new dependency; `rest-api.md` and `signalr-hub.md` unchanged; slices never publish directly
(FR-131); no polling loop beyond the messaging settings (Neon budget, ADR-0025); no pending job lost at cutover.

## Decision

1. **Message + consumer per job type**, module-internal records in `<Area>/Jobs/` with stable names
   (`organization.provision-judge-account`, `organization.send-invitation`, `publication.generate-pdfs`,
   `publication.bundle-zip`, `publication.send-result-email`, `publication.refresh-results`), ids only. Published
   through the shared outbox: from slices via domain-event handlers, from consumers via the scoped `IOutboxPublisher` (the consumer outbox), so
   each step commits with the state change and the inbox row. Retries, `_error` queues and the fault log are the
   ADR-0045 ones (`Messaging:Retry`).
2. **Results pipeline = consumer chain** (no saga, no routing slip): `CompetitionFinalized` → `GeneratePdfs` →
   `BundleZip` → one `SendResultEmail` per participant. Publication owns the status: `ResultsPipeline` (one row per
   competition: sheets and archive status, pending refresh entries) and `ResultEmailDelivery` (one row per
   participant: status, attempts, last error). Each consumer is a no-op when its stage is already `Completed`.
3. **Status that must survive a failed attempt** (`Running`, attempts, last error, final `Failed`) is written through
   `IIsolatedWriter`, a separate DI scope with its own connection and transaction, because the consumer outbox rolls
   back everything written in a failed attempt. Success is written inside the consumer transaction. Attempt number
   = `GetRetryAttempt() + 1`; final when it reaches `Messaging:Retry:Attempts`.
4. **Refresh without a timer**: `RefreshResults` locks the pipeline row; while the archive is not built it appends the
   entry to the pending list and completes; `BundleZip`, under the same lock, publishes the pending refreshes when it
   completes the archive. A correction is therefore never overwritten by an older generation (closes the ADR-0042
   open race).
5. **Invitations**: `Invitation.SendQueuedAt` marks a queued send; Notify picks `Pending` invitations without one
   (under the existing competition lock), so overlapping notifies never double-send without reading job rows. The
   message carries the stamp (`{competitionId, judgeId, queuedAt}`); the consumer sends only when it equals the current
   `SendQueuedAt`, so a resend turns older in-flight messages into no-ops.
6. **Cutover**: enqueue sites stop writing `DispatchJobs`; the old job handlers become forwarders that publish the new
   messages, so jobs pending at deployment drain into the consumers. Backfill migrations copy dispatch history and
   in-flight invitation markers. Migration `DropLegacyJobs` (Messaging context, runs `DROP SCHEMA jobs CASCADE`, `Down` no-op) fails while
   any `DispatchJobs` row is `Pending` or `Running`; `LegacyJobsDrainGuard` checks the same at startup before any
   context migrates. Delivered in three PRs (#151).

7. **Receive-queue names are part of the contract**: the Publication integration-event consumers
   (`StartPipelineOnCompetitionFinalized`, `RequestRefreshOnEvaluationCorrected`) pin their original queue names
   (`StageGeneratePdfsOnCompetitionFinalized`, `StageRefreshOnEvaluationCorrected`) with a `ConsumerDefinition`
   `EndpointName`. Messages left in those queues at deploy are still consumed, and an overlapping old/new revision
   competes on one queue instead of both handling each event. Renaming an integration-event consumer must pin its
   endpoint name.
8. **Deploy rules**: releases deploy in order (results pipeline first, then the one that drops the queue), because the backfill migrations read `jobs."DispatchJobs"`, which `DropLegacyJobs` removes (Messaging migrates before Organization and Publication). For the results-pipeline release: deploy only when no `jobs."DispatchJobs"` row is `Pending`/`Running` and no
   competition is being finalized. `RefreshResultsConsumer` treats an existing `ResultsArchives` row as archive
   complete (it creates or reconciles the pipeline row under the lock), so a legacy chain finished by an overlapping old
   revision still refreshes correctly.
## Consequences

- One messaging mechanism; `BuildingBlocks.Jobs`, its tests, `JobsDbContext`, the `Dispatch:*` settings and the
  Terraform `dispatch_poll_interval` variables are removed. No second polling loop. Rollback past `DropLegacyJobs` does not restore the old rows (`Down` is a no-op; they were drained by design): the
  previous image recreates an empty `jobs` schema and polls it every 30 s (no Terraform override any more), and a
  later roll-forward leaves that schema behind, to drop by hand (runbook). A startup guard refuses a database that
  still has the queue but skipped the backfill migrations, enforcing the release order.
- Background work gains inbox idempotency and atomic next-step publishing; the "already queued" checks on job rows
  disappear.
- Status is explicit domain data in Publication instead of a side effect of queue rows; two new tables and one column.
- `IIsolatedWriter` is a second connection per failing attempt; it must only write status, never business data.
- PDF rendering and ZIP building run inside the consume transaction; fine at competition sizes, revisit if sheets
  grow to thousands (transport lock duration).
- A crash between an SMTP send and the consumer commit can still send twice (same window as before).
- Provisioning that reads the invitation before Notify commits but calls Keycloak after the send's password reset can
  reset the emailed temporary password; recovery is an organizer resend.
- Cutover residual: a legacy `SendResultEmail` job completed by an old revision after the backfill leaves its
  `ResultEmailDelivery` row `Pending` (or missing) in `GET …/dispatch`, although the email was sent. The deploy rule
  avoids it; see `Docs/deployment/{azure,aws}.md`.
- Retrying failed result emails locks the selected deliveries, so concurrent retries stage one send.
- Background messages are visible as queues in the `transport` schema; no operator UI (as for integration events).

## Amendment (2026-12-29): judge messages removed

[ADR-0055](0055-applications-as-only-source-of-judges.md) removes `ProvisionJudgeAccount`, `SendInvitation`, their consumers and decision 5 (invitations), with the related consequences. The pattern (message, consumer, outbox, `IIsolatedWriter`) stands. Their queues stay in an existing database without a consumer.
