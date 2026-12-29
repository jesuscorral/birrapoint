# Feature Specification: Move background jobs to MassTransit consumers

**Feature Branch**: `feature/151-jobs-on-masstransit`

**Created**: 2026-12-19

**Status**: Approved

**Input**: GitHub issue #151 — "Move background jobs to MassTransit consumers and remove BuildingBlocks.Jobs". After #108 integration events run on MassTransit (ADR-0045), but background work still runs on `BuildingBlocks.Jobs` (`DispatchJobs` table, ~1,000 lines): a second home-grown queue with its own lease, `SKIP LOCKED`, retries and purge. Publication also makes a double hop (integration event → inbox → job row → worker). Moving the six job types (`GeneratePdfs`, `BundleZip`, `SendResultEmail`, `RefreshResults` in Publication; `SendInvitation`, `ProvisionJudgeAccount` in Organization) to MassTransit consumers leaves one messaging mechanism and removes the last custom queue. RabbitMQ (#152) is out of scope.

**Baseline**: `specs/001-birrapoint-mvp/` (US1–US14, FR-001–FR-065, SC-001–SC-013) and the later feature specs up to `specs/108-masstransit-messaging/` (last ids User Story 32, FR-133, SC-046). Ids in this spec continue that sequence. The product behaviour of judge provisioning and invitations (FR-014, FR-059, R-20), the results pipeline (FR-036, FR-040, FR-041) and result refresh after a correction (FR-083) stays the same and remains the acceptance bar; this spec replaces their background-execution mechanics.

## Clarifications

### Session 2026-12-19

- Q: Results pipeline shape on MassTransit? → A: Consumer chain: each consumer sends the next step's message through the outbox; Publication keeps its own status data (per-participant email delivery, per-competition pipeline stage) that answers the dispatch view, the archive `202` and the refresh wait. No saga, no routing slip (FR-136, FR-137, FR-139).
- Q: Retry policy for background consumers? → A: The #108 `Messaging:Retry` policy (5 attempts, 1 s–60 s increasing waits) equals the old job retry (5 attempts, 60 s cap); no per-consumer override (FR-135).
- Q: One PR or several? → A: Several sequential PRs, like #108: PR 1 ADR + spec/plan/tasks + Organization jobs on consumers; PR 2 Publication pipeline on consumers (old worker kept only to drain); PR 3 removal of the old block and the guarded drop migration. Each later PR branches from `main` after the previous merges; all reference #151, the last one closes it (FR-142).

## User Scenarios & Testing *(mandatory)*

Actors: organizers (finalize competitions, follow and retry the results dispatch, register and notify
judges), judges and participants (receive emails), developers and the operator. Nobody sees a
behaviour change; this feature swaps the machinery that runs background work.

### User Story 33 - Results are generated, bundled and emailed exactly once after finalizing (Priority: P1)

When an organizer finalizes a competition, every entry's score sheet is generated, the results archive
is built and each participant gets one email with their sheets, as today; the organizer follows the
progress live and sees each participant's email status, and a correction made after finalizing still
refreshes the affected sheet and the archive without emailing anyone again.

**Why this priority**: The results pipeline is the end product of a competition; losing or doubling a
step (no archive, two emails) is the worst failure this swap can cause.

**Independent Test**: Finalize a competition with several participants: the archive becomes
downloadable, each participant gets exactly one email, the dispatch view lists every participant with
status `Completed`, progress notifications arrive live. Redeliver each step's message: no second email,
no duplicate sheet. Correct an evaluation afterwards: the sheet and archive show the new total, no new
email.

**Acceptance Scenarios**:

1. **Given** an `InEvaluation` competition with all tables closed, **When** the organizer finalizes it, **Then** score sheets are generated for every entry (including entries never assigned to a table), then the archive is built, then one email per participant is sent, in that order.
2. **Given** the pipeline is running, **When** the organizer opens the dispatch view or the archive download, **Then** they see the same per-participant statuses and the same `202` in-progress answer as today, and `DispatchProgress` notifications reach the competition's organizers as each step changes state.
3. **Given** any pipeline step whose message is delivered twice, **When** the second delivery runs, **Then** no second email is sent and no duplicate sheet or archive is stored.
4. **Given** a result email that keeps failing, **When** its attempts are exhausted, **Then** the participant's status is `Failed` with its attempt count and last error, and **When** the organizer retries it, **Then** it is sent again and its status follows the new attempt.
5. **Given** a finalized competition whose first sheet generation or archive build has not finished, **When** an evaluation is corrected, **Then** the refresh waits for them and the stored sheet and archive end with the corrected total.
6. **Given** the API restarts mid-pipeline, **When** it comes back, **Then** the pipeline continues from the step that had not completed, without repeating completed emails.

---

### User Story 34 - Judge accounts and invitations are provisioned and sent exactly once (Priority: P2)

Registering or importing judges creates their accounts in the background; **Notify** and the per-judge
resend send invitation emails, as today. A redelivered message creates no second account and sends no
second email; overlapping Notify calls never double-send.

**Why this priority**: Judges cannot log in without these; a duplicate invitation resets a temporary
password and confuses the judge.

**Independent Test**: Register judges, check one account each; Notify twice concurrently, check one
email per judge; resend to one judge, check one more email for that judge only; redeliver a
provisioning or invitation message, check no second account and no second email.

**Acceptance Scenarios**:

1. **Given** newly registered or imported judges, **When** the registration commits, **Then** one account per judge is provisioned in the background and no email is sent (R-20).
2. **Given** judges whose invitation is `Pending`, **When** the organizer notifies twice at the same time, **Then** each judge receives exactly one invitation email.
3. **Given** a judge with a `Sent` or `Failed` invitation, **When** the organizer resends it, **Then** exactly one new email is sent to that judge and the invitation's status, attempts, last error and sent time update as today.
4. **Given** a provisioning or invitation message already handled, **When** it is delivered again, **Then** no second account is created and no second email is sent.
5. **Given** an invitation that keeps failing, **When** its attempts are exhausted, **Then** the invitation shows `Failed` with attempts and last error, as today.

---

### User Story 35 - One messaging mechanism for events and background work (Priority: P3)

A developer adds background work as a message and a consumer in the owning module, sent through the
same outbox that already carries integration events, so it commits with the state change; retries,
redelivery and error queues work the same for every message. The custom job queue, its tests and its
table no longer exist.

**Why this priority**: Removes ~1,000 lines of custom queue and its second polling loop; no
user-visible change.

**Independent Test**: No reference to the old job queue remains; a background step that always fails
ends in its consumer's error queue with an error log, while other messages keep flowing; a step staged
by a transaction that rolls back is never executed.

**Acceptance Scenarios**:

1. **Given** a change that stages background work, **When** its transaction rolls back, **Then** the work never runs; **When** it commits, **Then** the work runs after commit.
2. **Given** a background consumer that keeps failing, **When** its attempts are exhausted, **Then** the message is moved to the consumer's error queue and an error log names message type, message id and consumer, with no personal data; other messages keep flowing.
3. **Given** jobs still pending in the old queue at deployment, **When** the feature is deployed, **Then** none of them is lost (FR-142).

### Edge Cases

- A step's message refers to a competition, judge or participant that no longer exists, or a competition no longer `Finalized`: it completes without effect and is not retried forever.
- The process crashes between sending an email and recording it: the redelivery may send it again, the same residual window as today; any redelivery after the status was recorded sends nothing (the recorded status is the guard). The plan documents the window.
- An organizer retries a participant whose email is `Pending` or `Running`: ignored, as today (only `Failed` is retried).
- A correction lands while the first generation is running: the refresh runs after it and its output is never overwritten by the older generation (FR-139; the ADR-0042 open race is decided in the plan).
- Two API instances: each message is handled by one instance at a time (as for integration events).
- Rollback to an older build after this feature's migrations: startup still accepts a database ahead of the build (FR-091 stays).
- Cloud database suspended for inactivity: the background work adds no polling beyond the budget decided in FR-129.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-134** *(amended by FR-326, FR-328)*: Each of the six job types MUST become a message plus a consumer in its owning module (Publication: `GeneratePdfs`, `BundleZip`, `SendResultEmail`, `RefreshResults`; Organization: `SendInvitation`, `ProvisionJudgeAccount`), sent through the shared transactional outbox (FR-123) so it commits atomically with the state change that causes it and is never executed after a rollback. Messages carry identifiers only (no personal data, no secrets).
- **FR-135**: Failing background consumers MUST use the same bounded retry with increasing waits and error queue as integration events (FR-126) instead of the job retry, `NextAttemptAt` and `Dead`/`Failed` handling of the old queue. A consumer that defers (waits for another step) MUST NOT consume its retry attempts.
- **FR-136**: The results pipeline MUST keep its order and output: generate every entry's score sheet → build the archive → one email per participant (FR-036, FR-040, FR-041). Publication MUST consume `organization.competition-finalized` and `judging.evaluation-corrected` and start the pipeline or the refresh directly, without staging job rows.
- **FR-137**: Result-email delivery status (per participant: status `Pending`/`Running`/`Completed`/`Failed`, attempts, last error) and the archive build status MUST be kept by Publication in its own data, so `GET /competitions/{id}/dispatch`, `GET /competitions/{id}/results/archive` (`202 { status }`) and `POST /competitions/{id}/dispatch/retries` keep their contracts (`rest-api.md` unchanged; any change amends it first). Retry MUST act only on `Failed` emails and send a fresh message.
- **FR-138**: `DispatchProgress` notifications MUST keep their payload (`{ jobType, status, detail? }`, existing `jobType` and `status` values) and reach the competition's organizers after each pipeline step's state change commits (`signalr-hub.md` unchanged).
- **FR-139**: `RefreshResults` MUST keep FR-083 behaviour: it waits, without using retry attempts, while the competition's first sheet generation or archive build is not finished, and its corrected output is never overwritten by an older generation; it never emails participants.
- **FR-140** *(amended by FR-326, FR-328)*: Background consumers MUST be idempotent: a redelivered message sends no second email (result or invitation) and provisions no second account. Organization MUST keep the "no duplicate invitation on overlapping Notify" guarantee without reading the old job table.
- **FR-141** *(retired by FR-326)*: Judge invitation status, attempts, last error and sent time MUST keep being recorded on the invitation, so `GET /competitions/{id}/judges` is unchanged.
- **FR-142**: `BuildingBlocks.Jobs`, its tests, the `JobsDbContext` and the `DispatchJobs` table MUST be removed through a migration reviewed with the migration-safety checklist, after a drain: the drop MUST fail loudly while any job is still `Pending` or `Running`, so no pending work is lost; the drain step is documented in the deployment runbooks.
- **FR-143**: Background work MUST add no polling loop of its own: the `Dispatch:*` settings and their Terraform variables go away, and the messaging intervals decided in FR-129 apply.
- **FR-144**: Integration tests (real database) MUST cover each job path end to end, a rollback that stages nothing, a redelivery with no second effect, and failure → retry → error queue.
- **FR-145**: An ADR MUST record the pipeline shape and how dispatch status is kept; the living contracts (`data-model.md`, `integration-events.md` if message names are listed there), quickstart, living architecture document, module reference and project instructions (layout, background conventions) MUST describe the new mechanism.

### Key Entities

- **Background message**: a command for one module's background step (e.g. generate sheets for competition X, send result email to participant Y), identifiers only, carried by the library's envelope; never crosses a module boundary.
- **Result email delivery**: per competition and participant, the delivery status, attempts and last error shown in the dispatch view (Publication-owned; replaces the role of the `SendResultEmail` job row).
- **Results pipeline state**: per competition, where the pipeline stands (sheets generated, archive built) — enough to answer the archive `202` status and to make the refresh wait (Publication-owned).
- **Invitation**: existing Organization entity; keeps status, attempts, last error and sent time, plus whatever marks an invitation already queued for sending (FR-140).

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-047**: Finalizing a competition with N participants produces exactly N result emails, one archive and one sheet per entry, also when every pipeline message is delivered twice.
- **SC-048**: Two concurrent Notify calls and any redelivery of invitation or provisioning messages produce exactly one email and one account per judge.
- **SC-049**: A background consumer that always fails ends in its error queue within the configured retry window, and 100% of other messages published meanwhile are processed.
- **SC-050**: The dispatch view, archive download, retry and `DispatchProgress` notifications behave as before for the organizer (existing API, realtime and E2E tests pass unchanged or with contract-neutral changes only).
- **SC-051**: 0 references to the old job queue remain and the project maintains no custom queue or polling loop; no job pending at deployment is lost.

## Assumptions

- Message names and retry settings follow the #108 conventions (`<module>.<name>`, `Messaging:Retry`); background messages are module-internal and are not added to the cross-module integration-event list.
- The transport stays PostgreSQL; RabbitMQ is #152 and remains a configuration change.
- No operator UI for error queues (inspection through database/logs, as for integration events); `RetryDispatch` remains the organizer's only re-send.
- What the jobs produce (PDFs, ZIP, emails, accounts) does not change; neither do email texts.
- Delivery is at least once: an email may in theory be sent twice only if the process dies between the SMTP send and the status commit, the same window as today; the plan documents it.
