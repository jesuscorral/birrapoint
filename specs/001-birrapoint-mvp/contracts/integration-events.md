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
| `organization.competition-finalized` | Organization: `PUT /competitions/{id}/state` to `Finalized` | `{ competitionId }` | Publication: stages `GeneratePdfs` (FR-036), wakes the job worker after commit |
| `organization.judge-email-changed` | Organization: `PUT /competitions/{id}/judges/{judgeId}` | `{ competitionId, judgeId }` | Judging: if the judge sits at a table holding an entry they now own, sends `JudgeConflictDetected` to the competition's organizers (FR-082). BOS flags are recomputed by Organization in the publishing transaction, not here. |
| `judging.table-judges-changed` | Judging: `POST /competitions/{id}/tables`, `PUT /competitions/{id}/tables/{tableId}` | `{ competitionId, tableId, addedJudgeIds: [Guid], removedJudgeIds: [Guid] }` | Organization: recomputes `NotValidForBos` for entries owned by the added and removed judges against current engagement (FR-018) |
| `judging.evaluation-corrected` | Judging: `PUT /competitions/{id}/evaluations/{evaluationId}` on a `Finalized` competition | `{ competitionId, beerEntryId, evaluationId }` | Publication: stages `RefreshResults` (regenerate the entry PDF, rebuild the ZIP, no emails; FR-083) |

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
