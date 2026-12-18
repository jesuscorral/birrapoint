# Feature Specification: Replace the custom messaging block with MassTransit

**Feature Branch**: `feature/108-masstransit-messaging`

**Created**: 2026-12-03

**Status**: Approved

**Input**: GitHub issue #108 — "Replace the custom messaging block with MassTransit (PostgreSQL transport, EF Core outbox)". Integration events (#106, ADR-0042) run on a home-grown outbox/inbox (`BuildingBlocks.Messaging`). Replace it with a maintained messaging library (MassTransit, ADR-0045) using the database as transport and a transactional outbox per module data context, so the outbox pattern stays but the project stops maintaining it; a message broker later becomes configuration. Add lightweight domain events so slice handlers stop triggering side effects (integration events, realtime notifications) by hand. Jobs (#151) and RabbitMQ (#152) are out of scope.

**Baseline**: `specs/001-birrapoint-mvp/` (US1–US14, FR-001–FR-065, SC-001–SC-013) and the later feature specs up to `specs/109-infra-layout/` (last ids US29, FR-121, SC-039). Ids in this spec continue that sequence. Most requirements are structural; the product behaviour of US18–US21 (`specs/106-integration-events-outbox/`) stays the same and its requirements FR-076–FR-091 remain the acceptance bar, except where this spec replaces them (FR-080, FR-087, FR-090, FR-091 mechanics).

## Clarifications

### Session 2026-12-03

- Q: License line? → A: Pin MassTransit 8.x (Apache 2.0), same policy as MediatR 12.x; revisit when 8.x stops receiving security fixes, Wolverine is the fallback (FR-122).
- Q: How does database-as-transport fit the Neon compute budget (ADR-0025)? → A: Tune by configuration: polling and outbox delivery intervals exposed as settings and Terraform variables, cloud defaults set from a spike measurement; if the free budget cannot be met, the plan records it and RabbitMQ (#152) moves forward (FR-129).
- Q: Pending rows in the old outbox at deploy time? → A: Drain then drop: the old dispatcher drains first; the drop migration fails loudly if pending rows remain; runbook step documented (FR-128).
- Q: One PR or several? → A: Several sequential PRs (governance + spike; MassTransit + the four events; removal of the old block + drop migrations; domain events). Spec, plan and tasks land with the first; each later PR branches from `main` after the previous merges; all reference #108, the last one closes it.
- Q: (spike, PR 1) One bus per module does not keep the publish inside the outbox on MassTransit 8.5.12 (the typed bus publishes straight to the transport and survives a rollback). Which design? → A: One bus with one shared outbox and inbox in a `messaging` schema; every module context joins the same transaction through the shared unit of work, so the publish still commits atomically with the module's change (FR-123, FR-124).
- Q: When does the Neon branch check of the idle `LISTEN` connection run (R-108-4)? → A: In PR 3, after the legacy outboxes are drained and the legacy dispatcher is removed, before that release reaches a Neon-backed environment; during the drain the legacy 30 s poll keeps the compute awake and masks the effect. If `LISTEN` keeps the compute awake, #152 moves forward.

## User Scenarios & Testing *(mandatory)*

Actors: organizers (see the effects of cross-module changes), developers and the operator. Judges
and organizers see no behaviour change; this feature swaps the machinery behind US18–US21.

### User Story 30 - Cross-module effects keep happening exactly once on the new messaging (Priority: P1)

Finalizing a competition, changing a table's judges, correcting a judge's email and correcting an
evaluation after finalizing keep triggering their reactions in the other modules exactly once, even
across crashes and redeliveries, now delivered by the maintained library.

**Why this priority**: The four flows are production behaviour; the swap is worthless if any of them
loses or doubles an effect.

**Independent Test**: For each of the four events: commit the change and observe the reaction;
roll back the change and observe no message; deliver the same message twice and observe one effect.

**Acceptance Scenarios**:

1. **Given** an `InEvaluation` competition, **When** the organizer finalizes it, **Then** the results pipeline starts once, after commit.
2. **Given** a change whose transaction rolls back, **When** the transaction ends, **Then** no message about it is ever delivered.
3. **Given** a message already processed by a consuming module, **When** it is delivered again, **Then** the consumer's data does not change a second time.
4. **Given** a committed change whose message was not yet delivered, **When** the application restarts, **Then** the message is delivered after the restart.
5. **Given** the old custom outbox, **When** the feature is deployed, **Then** no pending cross-module effect from before the cutover is lost (FR-128).

---

### User Story 31 - Failing reactions retry and end in an inspectable error queue (Priority: P2)

A reaction that keeps failing is retried with increasing waits a bounded number of times, then parked
in an error queue that the operator can inspect, while other messages keep flowing.

**Why this priority**: Replaces the custom `Dead` state of US19; an at-least-once system needs a
visible end state.

**Independent Test**: Make one consumer fail on purpose, publish its message, check the retries, the
error-queue entry and the error log, and check that another message is delivered meanwhile.

**Acceptance Scenarios**:

1. **Given** a consumer that fails, **When** its message is delivered, **Then** it is retried with increasing waits up to the attempt limit.
2. **Given** the attempt limit is reached, **When** the last attempt fails, **Then** the message is moved to the consumer's error queue and an error log names the message type, message id and consumer, with no personal data.
3. **Given** one message in an error queue, **When** other messages are published, **Then** they are delivered normally.

---

### User Story 32 - Side effects are declared once by the domain (Priority: P3)

A developer changing an aggregate raises a domain event from the aggregate method; the integration
events and realtime notifications that follow are produced in one handler per event instead of being
repeated in every slice that causes the change.

**Why this priority**: Removes the copied `DiscrepancyRaised`/`DiscrepancyResolved` fan-out and makes
new flows (registration epic) cheaper; no user-visible change.

**Independent Test**: The slices that today publish integration events or realtime notifications no
longer do so directly; the existing realtime and integration tests still pass.

**Acceptance Scenarios**:

1. **Given** an aggregate method that raises a domain event, **When** the change is saved, **Then** the event's handlers run before commit and any integration event they publish commits with the change.
2. **Given** a domain event handler that registers a realtime notification, **When** the transaction rolls back, **Then** no notification is sent; **When** it commits, **Then** it is sent after commit.
3. **Given** a discrepancy raised or resolved by submit, adjust or live judge removal, **When** it commits, **Then** the same notifications reach the same groups as today, produced by one handler.

### Edge Cases

- Two instances of the API consume the same queue: each message is handled by one instance at a time.
- A message type unknown to the running build (rollback to an older image): it is not silently dropped; it stays available for a build that knows it (skipped/error queue, documented in the plan).
- A redelivered message after the consumer inbox record was cleaned up: inbox retention stays longer than any redelivery window (FR-127).
- A consumer refers to something deleted or in a state that no longer allows the reaction: it completes without effect, it is not retried forever.
- Rollback to an older build after this feature's migrations: startup still accepts a database that is ahead of the build (FR-091 stays).
- Messages consumed by Judging carry any entrant field: forbidden (FR-085).
- Cloud database suspended for inactivity: the messaging polling must not keep it awake beyond the budget decided in FR-129.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-122**: Integration events MUST be published and consumed through MassTransit with the PostgreSQL database as transport (same database, transport objects in their own schema, created automatically in local, test and cloud environments). The library MUST be pinned to the 8.x line (Apache 2.0), like MediatR 12.x. The constitution MUST be amended to add it to the stack and record that Dapr pub/sub is not adopted (Dapr stays for secrets).
- **FR-123**: Every publishing module MUST stage its messages in one shared transactional outbox (its own `messaging` schema, not owned by any module) that joins the module's transaction through the shared unit of work, so the message commits atomically with the state change and never exists after a rollback (replaces FR-077 mechanics). Modules publish only through a messaging abstraction; none writes another module's tables.
- **FR-124**: Processed message ids MUST be recorded per consumer in the shared inbox, in the same transaction as the consuming module's reaction, so a redelivery has no effect (replaces FR-079 mechanics). Consumers stay idempotent and order-insensitive.
- **FR-125**: The four integration events (`CompetitionFinalized`, `JudgeEmailChanged`, `TableJudgesChanged`, `EvaluationCorrected`) MUST keep their records in the publishing module's public contracts, identifiers only (FR-085), and their stable message names (`organization.competition-finalized`, …). Their behaviour (FR-081–FR-084) MUST not change; realtime notifications from consumers still go out only after the consumer's commit.
- **FR-126**: A failing consumer MUST be retried with increasing waits up to a bounded attempt limit, then moved to an error queue kept for inspection, with an error log naming message type, message id and consumer and no personal data (replaces FR-080 `Dead` state). Other messages MUST keep flowing.
- **FR-127**: Delivered outbox rows and inbox rows MUST be cleaned up after configurable retention periods, with inbox retention longer than any redelivery window (replaces FR-090 mechanics).
- **FR-128**: `BuildingBlocks.Messaging`, its tests and its tables (`OutboxMessage`, `InboxMessage`) MUST be removed, through one migration per affected module context, reviewed with the migration-safety checklist, after a drain: the drop MUST fail loudly while any old outbox row is still pending or in flight, so no pending effect is lost; the drain step is documented in the deployment runbook.
- **FR-129**: The transport polling and outbox delivery intervals MUST be configurable (application settings locally, Terraform variables in the cloud) and their cloud defaults MUST fit the free database compute budget (ADR-0025), set from a spike measurement on the cloud database; if no setting fits, the plan records it and the broker swap (#152) moves forward.
- **FR-130**: Aggregates MUST be able to raise domain events from their methods; they MUST be dispatched in-process before the transaction commits, so their handlers' writes and staged messages commit with the change.
- **FR-131**: Domain event handlers MUST be the only producers of integration events and realtime notifications caused by aggregate changes; realtime notifications MUST be sent only after commit. Slice handlers MUST NOT publish integration events or realtime notifications directly, and the `DiscrepancyRaised`/`DiscrepancyResolved` fan-out MUST live in one place. Notifications not caused by an aggregate change (`DispatchProgress`) are out of scope.
- **FR-132**: Architecture tests MUST still forbid module-to-module references; modules see only the shared contracts.
- **FR-133**: The living contracts (message names and envelope), data model, quickstart, living architecture document and project instructions MUST describe the new mechanism; ADR-0045 MUST become Accepted and ADR-0042 Superseded.

### Key Entities

- **Integration message**: an integration event record carried by the library's envelope (message id, type name, sent time, body).
- **Bus outbox entry**: a message staged in the shared messaging outbox within the publishing module's transaction, delivered after commit by the library.
- **Inbox entry**: per consumer and message id, the record that the message was processed.
- **Error queue entry**: a message whose consumer exhausted its attempts, kept for inspection.
- **Domain event**: an in-process fact raised by an aggregate method, handled before commit; never crosses a module boundary.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-040**: For each of the four integration events, integration tests show: 0 messages after a rolled-back change, exactly 1 effect after 3 deliveries of the same message, and delivery after a restart.
- **SC-041**: A consumer that always fails ends in its error queue within the configured retry window, and 100% of other messages published meanwhile are delivered.
- **SC-042**: 95% of cross-module reactions are visible within 1 s of the originating commit under normal local load (FR-089 kept).
- **SC-043**: 0 references to the removed messaging block remain; the project no longer maintains its own outbox dispatcher.
- **SC-044**: 0 slice handlers publish integration events or realtime notifications directly; the discrepancy fan-out exists once.
- **SC-045**: Idle cloud database activity caused by messaging fits the budget decided in FR-129, as measured by the spike.
- **SC-046**: All existing unit, integration and E2E suites pass, and the blind-anonymity contract tests cover the messages consumed by Judging.

## Assumptions

- `BuildingBlocks.Jobs` and the six job types stay unchanged (#151); consumers that stage jobs keep doing so in their own transaction.
- RabbitMQ and CloudAMQP are #152; this feature only keeps the broker swap a configuration change.
- No operator UI for error queues; inspection is through the database/logs.
- Domain events use the in-process request library already in the stack (MediatR 12.x notifications); no new dependency for them.
- Cross-module reads stay synchronous calls through contracts (as in #106).
- The open ADR-0042 race (a `GeneratePdfs` run in progress when a correction lands) stays open.
