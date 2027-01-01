# 0045 - MassTransit for integration events, PostgreSQL transport and EF Core outbox

**Status:** Accepted (supersedes [ADR-0042](0042-integration-events-outbox.md); constitution v1.7.0). `judging.table-judges-changed`, listed below, was removed by [ADR-0054](0054-judge-applications-as-source-of-accepted-judges.md). `organization.judge-email-changed` was removed by [ADR-0055](0055-applications-as-only-source-of-judges.md). Stripe de-duplication amended below. `JudgeOwnershipChanged` and the judge conflict alert are removed ([ADR-0056](0056-registration-as-only-source-of-beers.md)). The transport is now chosen per deployment, PostgreSQL or RabbitMQ ([ADR-0059](0059-rabbitmq-transport-chosen-per-deployment.md)); the transport polling below applies to PostgreSQL only
**Date:** 2026-12-03

## Context

ADR-0042 introduced `BuildingBlocks.Messaging`, a home-grown transactional outbox and inbox. It works, but it is a
messaging framework we maintain ourselves (~1,840 lines: a 511-line dispatcher with leases, `SKIP LOCKED`, backoff,
`Dead` state, retention purge, wake-up interceptor, local transport). `BuildingBlocks.Jobs` (~990 lines,
`DispatchJobs`) repeats the same machinery (lease, `SKIP LOCKED`, retries, purge) for background jobs.

Asynchronous mechanisms today:

**Integration events (4)** - records in `src/BirraPoint.Contracts/<M>/IntegrationEvents/`, registered per module with
`ConfigureMessaging(...)` in `<M>Module.cs`:

| Event | Publisher (staged in the caller's `SaveChanges`) | Subscriber | Effect |
|---|---|---|---|
| `organization.competition-finalized` v1 `CompetitionFinalized(CompetitionId)` | Organization `Competitions/ChangeState/Handler` | Publication `StageGeneratePdfsOnCompetitionFinalized` | Stages job `GeneratePdfs` (then `BundleZip`, `SendResultEmail`) |
| `organization.judge-email-changed` v1 `JudgeEmailChanged(CompetitionId, JudgeId)` | Organization `Judges/UpdateEmail/Handler` | Judging `AlertOrganizersOnJudgeConflict` | SignalR `JudgeConflictDetected` after commit (FR-082) |
| `judging.table-judges-changed` v1 `TableJudgesChanged(CompetitionId, TableId, AddedJudgeIds, RemovedJudgeIds)` | Judging `Tables/Shared/TableAssignmentApplier` (Tables/Create, Tables/Update) | Organization `UpdateBosFlagsOnTableJudgesChanged` | Recomputes `NotValidForBos` flags (FR-018) |
| `judging.evaluation-corrected` v1 `EvaluationCorrected(CompetitionId, BeerEntryId, EvaluationId)` | Judging `Evaluations/Correct/Handler` | Publication `StageRefreshOnEvaluationCorrected` | Stages job `RefreshResults` (FR-083) |

**Domain events (before #108): none.** Aggregates raised nothing; slice handlers called side effects imperatively. Now see Decision below.

**Realtime notifications** (`IEventPublisher`, `CompetitionEvents`, emitted after commit) act as de facto domain
events: `CompetitionStateChanged` (Organization ChangeState), `TableOrderFixed` (FixOrder), `EvaluationCompleted`
(Submit), `TableClosed` (CloseTable), `DiscrepancyRaised`/`DiscrepancyResolved` (Submit, Adjust, LiveJudgeRemoval -
same table + organizers fan-out copied in three places), `JudgeRemoved` (LiveJudgeRemoval), `JudgeConflictDetected`
(integration handler above), `DispatchProgress` (Host `DispatchProgressObserver`).

**Jobs (6)**: `GeneratePdfs`, `BundleZip`, `SendResultEmail`, `RefreshResults`, `SendInvitation`,
`ProvisionJudgeAccount`. Publication handlers make a double hop: event -> inbox -> job row -> worker.

Upcoming work raises the stakes: #108 planned a Dapr pub/sub transport on top of the custom outbox (sidecar,
RabbitMQ, CloudAMQP, Terraform), and the registration epic #115 adds new cross-module flows (confirmed and withdrawn
entries, #125/#130) plus a Stripe webhook that needs exactly the inbox de-duplication we built by hand.

Options weighed:

| Option | Pros | Cons |
|---|---|---|
| A. Keep and unify the custom blocks | No dependency, no license, no data migration | ~2,500 lines of infrastructure to own; a Dapr transport to write for #108 |
| **B. MassTransit, PostgreSQL SQL transport, EF Core outbox** | 1:1 with what we built (bus outbox in the caller's `SaveChanges`, consumer inbox on `MessageId`); outbox/inbox tables in the database we already run; Postgres as broker = no new infrastructure; RabbitMQ later is configuration; retries, redelivery, `_error` queues, scheduling, sagas/routing slips, OpenTelemetry built in | v9 is commercial; v8 (Apache 2.0) maintenance ends at the end of 2026; reverses ADR-0042; table and data migration |
| C. MassTransit v9 licensed | As B with support and patches | License cost; constitution forbids paid dependencies today |
| D. Wolverine (MIT) | Open source; durable Postgres outbox/inbox, local queues, scheduling; could also replace MediatR | Convention and code-generation magic; steeper learning curve |
| E. CAP (MIT) | Simple outbox/inbox with EF + Postgres | String topics in attributes, own tables, little for jobs or workflows |
| F. Dapr pub/sub over the custom outbox (#108 as written) | Practises a real broker | Adds sidecar, broker and Terraform while keeping the custom outbox: more, not less |

## Decision

- Adopt **MassTransit** for integration events and remove `BuildingBlocks.Messaging`.
- **Transport: `MassTransit.SqlTransport.PostgreSql`** (PostgreSQL as broker, same database, no new infrastructure).
  RabbitMQ remains a configuration-only change for a later issue; Dapr stays for secrets only, Dapr pub/sub is dropped.
  The transport creates its own schema and roles (DDL rights needed on Neon) and polls the database; its receive
  polling, maintenance loop and the bus-outbox delivery `QueryDelay` must fit the Neon compute budget (ADR-0025, see
  Consequences).
- **One bus, one shared outbox/inbox context**: `MessagingDbContext` (schema `messaging`, in
  `src/BirraPoint.Common/Messaging/`, own migrations like Jobs/Audit) holds MassTransit `OutboxMessage`, `OutboxState`
  and `InboxState`, registered with `AddEntityFrameworkOutbox<MessagingDbContext>` (`UsePostgres`, `UseBusOutbox`). It
  joins each module context's connection and transaction through the shared unit of work (FR-096), so a publish is
  atomic with the module change and a rollback discards it. Consumers use `UseEntityFrameworkOutbox<MessagingDbContext>`:
  the `InboxState` row de-duplicates by `MessageId` and commits with the handler's effect.
- **Publishing**: modules publish only through `IOutboxPublisher` (`BirraPoint.Common/Messaging/`), a thin wrapper over
  the scoped `IPublishEndpoint`, never the root `IBus` (it bypasses the outbox).
- **Why not an outbox per module (MultiBus)**: MassTransit 8.5.12 has no typed `IScopedBusOutbox<TDbContext>`. The spike
  (`MassTransitOutboxSpikeTests`) showed that `UseBusOutbox()` replaces only the default bus's scoped provider: a publish
  through a typed bus writes no outbox row, goes straight to the transport and survives a rollback
  (`TypedBusPublishBypassesTheEfBusOutboxAndEscapesARollback`), and `BusOutboxDeliveryService<TContext>` needs the
  default bus, so a host of typed buses only does not start (`TypedBusOutboxDeliveryServiceCannotStartWithoutTheDefaultBus`).
- **Retry**: per receive endpoint `Exponential(4, 1 s, 60 s, 2 s)` = 5 attempts (the library's count is retries);
  faults go to `_error`.
- **Neon (ADR-0025)**: cloud defaults for transport polling, outbox `QueryDelay` and maintenance are 10 min (about 6
  statements/min idle in the spike). Latency does not depend on them: the outbox is woken in-process after commit and
  consumers by the transport's `LISTEN`/`NOTIFY`. Open check on a Neon branch (runbook in `Docs/deployment/`; the legacy dispatcher is
  gone, its 30 s poll keeps the compute awake on its own, R-108-4): whether an idle `LISTEN`
  connection keeps the compute awake, and that the transport uses the direct (non-pooled) endpoint. If not met, #152
  (RabbitMQ) moves forward.
- Event records stay in `src/BirraPoint.Contracts/<M>/IntegrationEvents/` as message contracts; identifiers only
  (FR-085), stable message names kept (`organization.competition-finalized`, ...). `IIntegrationEventHandler<T>`
  becomes `IConsumer<T>`; `IIntegrationEventPublisher.Publish` becomes `IOutboxPublisher.Publish` (shared outbox). Handlers stay
  idempotent and order-insensitive (at-least-once).
- **Lightweight domain events**: `Entity` collects domain events raised by aggregate methods; an EF `SaveChanges`
  interceptor dispatches them in-process before commit (MediatR 12.x notifications). Their handlers publish integration
  events to the outbox and register realtime pushes to run after commit, so slice handlers stop calling
  `IEventPublisher` and the `DiscrepancyRaised`/`DiscrepancyResolved` fan-out lives in one place.
- External callbacks (Stripe webhook, #125) derive a deterministic `MessageId` from the provider event id, so the
  consumer inbox drops replays.
- **License**: MassTransit pinned to 8.5.12 (Apache 2.0), the same policy as MediatR 12.x; v9 was rejected in
  clarify. Revisit when 8.x stops receiving security fixes.
- **Cutover (drain then drop)**: the PR that switches publishers keeps the old dispatcher and handlers so rows already
  in `OutboxMessages` drain inside the app; the next PR removes `BuildingBlocks.Messaging` and adds in each module context a
  migration that fails (`RAISE EXCEPTION`) while any row is `Pending` or `Delivering`, then drops the old tables.
  Startup checks every old outbox before any context migrates and migrates nothing while one is undrained, so one
  module's drop never commits ahead of another module's refusal.
  Pending rows are not copied.
- **Delivery**: four PRs under #108 (spike and transport, publishers and consumers switch, removal and drop
  migration, living docs).
- `BuildingBlocks.Jobs` stays for now; moving the six job types to consumers (with a status table or saga for
  `DispatchProgress`) is a follow-up decision.

## Consequences

- Easier: about 1,800 lines of messaging infrastructure removed; retries, dead-letter, scheduling and tracing come
  from a maintained library; switching to RabbitMQ (or a service split) is configuration; new events from #115 are a
  record plus a consumer; realtime fan-out is centralised behind domain events.
- Harder: a framework with its own conventions and tables; a cutover that drains
  pending `OutboxMessage` rows first; dead-letter inspection moves to MassTransit `_error` queues (still no UI).
- Risk: MassTransit 8.x receives no maintenance after 2026; a pinned version without security fixes, or a paid v9.
  Wolverine (option D) is the fallback if the license becomes unacceptable.
- Risk: PostgreSQL as broker conflicts with the Neon compute budget (ADR-0025: the dispatch safety-net poll defaults
  to 1 h in the cloud so Neon can suspend; 24/7 at 0.25 CU is about 182 CU-h/month against 100 free). The spike
  measured idle database activity of the SQL transport plus outbox delivery on a Postgres 16 container (Neon confirmation pending, R-108-4) and sets polling and `QueryDelay`
  through configuration (Terraform variables, like `dispatch_poll_interval`) to fit it, or the plan records accepting
  a paid Neon plan. If neither is acceptable, an external broker (RabbitMQ) moves forward from the follow-up issue.
- Consumer transactions run at Read Committed (`EntityFrameworkOutboxOptions.IsolationLevel`, library default
  Repeatable Read), the same level as the slices and the ADR-0042 handlers; the inbox insert still de-duplicates.
- Trade-off: outbox and inbox tables are no longer in each module's schema; they live in the shared `messaging` schema
  (own context and migrations), so a module cannot be moved to its own database without splitting them.
- Governance: constitution amendment (stack: MassTransit added, Dapr pub/sub not adopted); ADR-0042 marked
  superseded; `Docs/arquitectura_viva.md`, `contracts/` (message names, envelope) and
  `CLAUDE.md` updated with the implementation. Delivered by #108 (rescoped).
- Still open from ADR-0042: a `GeneratePdfs` run in progress when a correction lands can write an old-score PDF.

## Amendment (2026-12-29): Stripe webhook de-duplication

The webhook (`PaymentNotifications/Receive`) does not derive a `MessageId` or use the consumer inbox. It is an HTTP endpoint that records the provider event id in `organization."StripeWebhookEvents"` (unique `EventId`) in the transaction that applies the change.
