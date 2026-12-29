# Contract: Integration events between modules

Modules notify each other through integration events (FR-076–FR-089, FR-122–FR-127; ADR-0045, superseding
ADR-0042). Transport: MassTransit 8.x with the PostgreSQL SQL transport (schema `transport`, same database). Messages
are published through one default bus. The shared `MessagingDbContext` (schema `messaging`, `BirraPoint.Common`)
stages them in its bus outbox, joined to the module's transaction through the shared unit of work (FR-096), so the
publish is atomic with the change; MassTransit delivers it after commit, at least once. Each consuming endpoint records
the `MessageId` in the same context's inbox (`InboxState`) in the same transaction as its reaction, so a redelivery has
no effect. Switching to a broker (RabbitMQ, #152) changes configuration only.

## Envelope (every message)

MassTransit JSON envelope; the fields this contract relies on:

| Field | Type | Notes |
|---|---|---|
| `messageId` | Guid (MassTransit `NewId`, time-ordered; not RFC 9562 v7) | assigned on publish; inbox de-duplication key per consumer endpoint. External callbacks derive it deterministically from the provider event id (#125). |
| `messageType` | `urn:message:birrapoint:<module>.<kebab-name>:v<N>` | fixed by `[MessageUrn]` on the record, never derived from CLR names; a breaking payload change adds a new version handled side by side |
| entity name | `<module>.<kebab-name>` | topic name, fixed by `[EntityName]`; stable |
| `sentTime` | timestamptz | when the publish was staged in the outbox (publishing transaction), not when it was delivered |
| `message` | JSON | shape below; identifiers only, no snapshots (receivers recompute from current state) |

Rules:
- Payloads never carry personal data (emails, names) or entrant fields (name, participant,
  brewery, origin). Messages consumed by Judging are covered by contract tests (FR-085).
- Delivery order is not guaranteed, and every consumer converges to the same state whatever the
  order (FR-079).
- A consumer that finds its target gone or in a state that no longer allows the reaction does
  nothing and completes.

## Events

| Type (v1) | Publisher (outbox) | Payload | Subscribers (inbox): reaction |
|---|---|---|---|
| `organization.competition-finalized` | Organization: `PUT /competitions/{id}/state` to `Finalized` | `{ competitionId }` | Publication: creates the competition's `ResultsPipeline` and publishes `publication.generate-pdfs` (FR-036, FR-136) |
| `organization.judge-email-changed` | Organization: `PUT /competitions/{id}/judges/{judgeId}` | `{ competitionId, judgeId }` | Judging: if the judge sits at a table holding an entry they now own, sends `JudgeConflictDetected` to the competition's organizers (FR-082). BOS flags are recomputed by Organization in the publishing transaction, not here. |
| `organization.judge-ownership-changed` | Organization: a judge is linked to an account (first visit, judge application, decision), or a brewer registration changes the account or address of a participant (one message per judge who now matches it) | `{ competitionId, judgeId }` | Organization: recomputes the BOS flags of the competition's entries under the competition lock (FR-226, FR-248). Judging: if the judge sits at a table holding an entry they now own, sends `JudgeConflictDetected` to the competition's organizers (FR-082, FR-084). Nothing is unseated. |
| `judging.evaluation-corrected` | Judging: `PUT /competitions/{id}/evaluations/{evaluationId}` on a `Finalized` competition | `{ competitionId, beerEntryId, evaluationId }` | Publication: publishes `publication.refresh-results` (regenerate the entry PDF, rebuild the ZIP, no emails; FR-083, FR-139) |

## Delivery

- Each consumer retries with exponential backoff (1 s, doubling, max 60 s) up to 5 attempts by default (`Exponential(4, ...)`). After the
  last failure the message moves to the consumer queue's `_error` queue (kept for inspection, no UI) and an error is
  logged with message type, message id and consumer, never the body (FR-126). Settings: `Messaging` section.
- A message with no consumer in the running build (rollback to an older image) moves to the queue's `_skipped`
  queue and is kept; it is never silently dropped.
- Retention (FR-127): delivered bus-outbox rows are removed by the delivery service; inbox rows are kept for the
  duplicate-detection window (default 30 d), longer than any redelivery.
- Expected delay from commit to reaction: ≤ 1 s locally (FR-089). The bus outbox is notified in-process after
  commit; the outbox query delay and transport polling interval are configurable (`Messaging__Outbox__QueryDelay`,
  `Messaging__Transport__PollingInterval`; Terraform `messaging_outbox_query_delay`, `messaging_poll_interval`)
  so the cloud database can suspend (ADR-0025). The maintenance interval is `Messaging__Transport__MaintenanceInterval`
  (Terraform `messaging_maintenance_interval`).
- Cloud defaults: transport polling, outbox `QueryDelay` and maintenance are 10 min. Latency does not depend on them:
  the outbox is notified in-process after commit and consumers by the transport's `LISTEN`/`NOTIFY`, which needs the
  direct (non-pooled) database connection; on a pooled endpoint delivery falls back to polling.

## Background messages

Module-internal commands (FR-134, ADR-0047): same envelope, naming, outbox, inbox, retry and `_error` rules as the
events above, but each has exactly one consumer in the publishing module, the record is internal to that module (never
in `Contracts/`) and no other module may consume it. Listed here so operators can read the `transport` queues.
Payloads are identifiers only; no personal data, no secrets (temporary passwords are generated inside the consumer).

| Type (v1) | Module | Published by | Payload | Consumer effect |
|---|---|---|---|---|
| `organization.provision-judge-account` | Organization | judge registration and roster consolidation (domain event) | `{ judgeId }` | creates or reuses the Keycloak account only while the invitation is `Pending` and `SendQueuedAt` is null; no email (R-20) |
| `organization.send-invitation` | Organization | Notify and per-judge resend (domain event) | `{ competitionId, judgeId, queuedAt }` | `queuedAt` = the invitation's `SendQueuedAt` stamp at queue time; sends the invitation email only if it equals the current `SendQueuedAt` (an older message after a resend is a no-op), then `Sent` |
| `organization.send-application-decision` | Organization | a decision on a judge application (domain event) | `{ applicationId, decidedAt }` | emails the applicant only while `decidedAt` is still that of the current decision (FR-222) |
| `organization.send-entry-confirmation` | Organization | a beer registration (domain event) | `{ participantId, submissionId }` | emails the brewer the list of beers of that submission, without blind codes (FR-244) |
| `organization.expire-entry-payment` | Organization | the reservation of a paid registration (domain event), delivered at its `reservedUntil` | `{ paymentId }` | expires the payment and its beers if it is still pending (FR-316); when it arrives early it publishes itself again for the time left |
| `organization.send-refund-notice` | Organization | a payment left as `RefundDue` (domain event), one per recipient | `{ paymentId, recipient: "Organizer" \| "Brewer" }` | emails that recipient (FR-319) |
| `publication.generate-pdfs` | Publication | `organization.competition-finalized` consumer | `{ competitionId }` | one score sheet per entry, `SheetsStatus = Completed`, publishes `bundle-zip` |
| `publication.bundle-zip` | Publication | `generate-pdfs` consumer | `{ competitionId }` | builds the ZIP, `ArchiveStatus = Completed`, creates a `ResultEmailDelivery` and publishes `send-result-email` per participant, publishes the pending refreshes |
| `publication.send-result-email` | Publication | `bundle-zip` consumer; `POST .../dispatch/retries` (domain event) | `{ competitionId, participantId }` | emails the participant's sheets unless the delivery is `Completed` |
| `publication.refresh-results` | Publication | `judging.evaluation-corrected` consumer; `bundle-zip` consumer (pending refreshes) | `{ competitionId, beerEntryId }` | while the archive is not built: adds the entry to the pending list; otherwise regenerates the sheet and rebuilds the ZIP when they exist; never emails |

Status that must survive a failed attempt (`Running`, attempts, last error, final `Failed`) is written in a separate
transaction; `DispatchProgress` (signalr-hub.md) is pushed by the Publication consumers after each step's state change
commits, with the `jobType` values `GeneratePdfs`, `BundleZip`, `SendResultEmail`.
