# Research: Replace the custom messaging block with MassTransit

Feature: [spec.md](./spec.md) · Decision record: [ADR-0045](../../Docs/adrs/0045-masstransit-for-integration-events.md)

## R-108-1 Version line

- **Decision**: `MassTransit`, `MassTransit.EntityFrameworkCore`, `MassTransit.SqlTransport.PostgreSql` pinned to **8.5.12** (latest 8.x on 2026-12-03; NuGet also lists 9.3.0, commercial). Central package versions with an exact pin, like MediatR 12.5.x.
- **Rationale**: Clarification (Apache 2.0, same policy as MediatR). 8.5.x targets net8.0/net9.0/net10.0.
- **Alternatives**: v9 licensed (rejected in clarify); Wolverine (fallback named in ADR-0045 if 8.x stops getting security fixes).

## R-108-2 Where the bus outbox lives (spike result)

- **Finding (assembly check)**: the typed `IScopedBusOutbox<TDbContext>` and `UseDefaultEntityFrameworkBusOutbox<TDbContext>()` of the current docs are **not in 8.5.12**.
- **Finding (spike, tests kept in `IT/IntegrationEvents/MassTransitOutboxSpikeTests.cs`)**: MultiBus does not work either. `UseBusOutbox()` replaces only the default bus's `IScopedBusContextProvider<IBus>`; a publish through `IScopedBusContextProvider<IBusA>` writes no outbox row, goes straight to the transport and survives a rollback (`TypedBusPublishBypassesTheEfBusOutboxAndEscapesARollback`). `BusOutboxDeliveryService<TContext>` needs the default `IBusControl`, so a host of typed buses only does not start (`TypedBusOutboxDeliveryServiceCannotStartWithoutTheDefaultBus`). Typed bus interfaces must also be public (`TypeLoadException` otherwise).
- **Decision (clarified 2026-12-03)**: **one default bus, one `MessagingDbContext`** (schema `messaging`, in `BirraPoint.Common/Messaging/`) holding `OutboxMessage`, `OutboxState`, `InboxState`, registered with `AddEntityFrameworkOutbox<MessagingDbContext>(o => { o.UsePostgres(); o.UseBusOutbox(); })`. It is a participant of the scope's shared connection and transaction like every module context, so a publish in a module handler commits with whichever context saves (FR-096, spike case a), and a rollback discards it (case b). Consumers use `UseEntityFrameworkOutbox<MessagingDbContext>`; their module context writes join that transaction (case c), and the `InboxState` row de-duplicates (case d). Modules publish through `IOutboxPublisher` in `BirraPoint.Common/Messaging/` (distinct name from the old block's `IIntegrationEventPublisher`, which coexists until PR 3) (thin wrapper over the scoped `IPublishEndpoint`), never through `IBus` at the root (root `IBus` bypasses the outbox).
- **After-commit hook (case c detail)**: MassTransit commits an earlier transaction in the consumer scope (the inbox row) before the consumer body runs, so the after-commit queue flushes on the first commit *after* items were enqueued, keyed on the scope, never on the `NpgsqlTransaction` instance (Npgsql reuses it per connection).
- **Alternatives**: MultiBus (fails, above); a custom `IScopedBusContextProvider` routing per module (reintroduces custom messaging code); licensed v9 or Wolverine (rejected/fallback in clarify).

## R-108-3 Transport schema and roles

- **Decision**: a hosted service over the library's `ISqlTransportDatabaseMigrator` (`PostgresDatabaseMigrator`) creates the transport schema `transport` and its objects at startup locally, in tests and in the cloud. Unlike `AddPostgresMigrationHostedService` it never stops the host: the first attempt runs at startup before the bus starts (so the receive endpoints find their functions), and only a transient failure hands over to a background loop that retries with capped exponential backoff (1 s doubling to 60 s), and logs a non-transient `PostgresException` (e.g. `42501` when the role cannot be created) once with its `SqlState` and message, then stops trying (PR #158 review). Transport options are built from `ConnectionStrings:db` (host, database, user, password parsed with `NpgsqlConnectionStringBuilder`), `Schema = "transport"`, `Role = "transport"`, and `AdminUsername`/`AdminPassword` = the same credentials: no new secret. The spike always set `Username`/`Password`; PR 2 adds an integration test that starts the transport from the app connection string alone, and the Neon branch check (R-108-4) confirms the role creation is allowed for the app user.
- **Isolation**: the transport uses Repeatable Read on its own connections, not the scope's. The EF consumer outbox also defaults to Repeatable Read and opens its transaction on the scope's shared connection, so every module write inside a consumer would run at that level. Decision (PR #156 review, 2026-12-03): `EntityFrameworkOutboxOptions.IsolationLevel = ReadCommitted`, the same level as the slices and the ADR-0042 handlers; the inbox insert still de-duplicates. The spike asserts it and PR 2 keeps it.
- **Rationale**: same database, no new infrastructure (ADR-0045).

## R-108-4 Neon compute budget (ADR-0025)

- **Facts**: free budget 100 CU-h/month; 0.25 CU 24/7 ≈ 182 CU-h. The compute suspends only after 5 min with no query; any periodic query more frequent than that keeps it awake.
- **Decision**: expose `Messaging:Transport:PollingInterval`, `Messaging:Outbox:QueryDelay` and the maintenance interval as settings (Terraform variables `messaging_poll_interval`, `messaging_outbox_query_delay` replacing `dispatch_poll_interval` for messaging; jobs keep theirs). Local defaults: 1 s polling. Cloud defaults: from the spike.
- **Spike measures** (locally, `pg_stat_statements` over 15 idle minutes): queries/minute from the transport receive loop, its maintenance loop, LISTEN/NOTIFY connections held open, and the bus outbox delivery service (the measurement ran one bus with four receive queues, after MultiBus was rejected); then the shortest setting that keeps every idle query ≥ 5 min apart. A held `LISTEN` connection or a minimum interval below 5 min means the free budget cannot be met: the plan records that in `research.md`, the cloud defaults stay at the minimum the library allows, and #152 (RabbitMQ) moves forward (clarification). Latency after commit stays ≤ 1 s because the bus outbox delivery is notified in-process after commit; the consumer side then depends on the transport polling or notification, measured by SC-042 locally.
- **Result (spike, Postgres 16 container, `pg_stat_statements`, one bus, 4 receive queues)**:

  | Scenario | Statements/min idle | Longest idle gap | Commit → consume latency (median / max of 10) |
  |---|---|---|---|
  | library defaults | 1617 | 1 s | 47 / 453 ms |
  | polling 30 s, outbox delay 30 s | 218 | 5 s | 41 / 83 ms |
  | polling, outbox `QueryDelay`, `MaintenanceInterval`, `QueueCleanupInterval` all 10 min (12 min window) | 6 (one burst at ~10 min) | 581 s | 45 / 457 ms |

  Latency does not depend on polling: the bus outbox is woken in-process after commit and the consumers by the transport's `LISTEN`/`NOTIFY` (exactly one session holds a `LISTEN` connection). Default polling costs ~400 statements/min per queue.
- **Cloud defaults**: polling 10 min, outbox `QueryDelay` 10 min, maintenance 10 min, queue cleanup 10 min; local defaults stay at the library's. Estimate (arithmetic, not measured on Neon): one wake-up per 10 min kept 5 min ⇒ ~1/3 of the time ⇒ ~61 CU-h/month at 0.25 CU, under 100.
- **Open, checked on a Neon branch by a human in PR 3, after the legacy outboxes are drained and the legacy dispatcher is removed, before that release is deployed to a Neon-backed environment (`Docs/deployment/*.md`)**. While the legacy dispatcher drains (PR 2 to PR 3) its 30 s safety-net poll keeps the compute awake on its own and masks the `LISTEN` effect, so the check cannot isolate it earlier: (1) whether one idle `LISTEN` connection keeps the Neon compute active; (2) the pooled (PgBouncer) endpoint cannot carry `LISTEN`, so the transport uses the direct connection string, otherwise latency falls back to polling; (3) the `jobs` poll (`dispatch_poll_interval`) still wakes the compute on its own schedule. If (1) keeps the compute awake, the free budget cannot be met and #152 moves forward (clarification).
- **Option names (8.5.12)**: `ISqlQueueEndpointConfigurator.PollingInterval` (via `AddSqlConfigureEndpointsCallback`); `ISqlHostConfigurator.MaintenanceInterval`, `QueueCleanupInterval`, `MaintenanceEnabled`; `SqlTransportOptions.DisableMaintenance`, `ConnectionLimit`; `IEntityFrameworkOutboxConfigurator.QueryDelay` (also paces inbox cleanup), `QueryMessageLimit`, `DuplicateDetectionWindow`; `MassTransitHostOptions.WaitUntilStarted`, driven by `Messaging:WaitUntilStarted` (default false: with the DB unreachable the bus cannot start and the host must still come up so liveness stays green while readiness reports the outage; the bus connects once the DB answers; tests set true so a publish right after start finds its subscriptions).

## R-108-5 Retry, error queues, retention

- **Decision**: per receive endpoint `UseMessageRetry(r => r.Exponential(4, 1 s, 60 s, 2 s))` (4 retries = 5 attempts, cap 60 s: same numbers as ADR-0042; the spike showed `Exponential(5, …)` means 5 retries); concurrent duplicate deliveries race on the `InboxState` insert (`23505`) and are resolved by this retry and no delayed redelivery. Faults go to `<queue>_error` (transport default; stored in `transport.queue` with `type = 2`, counted in `transport.queues.errored`), kept until an operator moves or deletes them (no UI, logs only). Error log: MassTransit's own fault log after the last retry (queue, message id, message and consumer type, never the body), no custom filter (FR-126).
- **Retention**: `DuplicateDetectionWindow = 30 d` for the inbox (outlasts any redelivery; same as ADR-0042's inbox retention) and the library's own cleanup of delivered outbox rows (`InboxState`/`OutboxState` cleanup service, `QueryMessageLimit` small batches). Settings `Messaging:Inbox:DuplicateDetectionWindow`.
- **Unknown message types** (rollback to an older build): the transport moves messages with no consumer to `<queue>_skipped`, kept for inspection; FR-091's "database ahead of the build" startup rule stays.

## R-108-6 Message names and envelope

- **Decision**: `[EntityName("organization.competition-finalized")]` (and the three others) on the contract records keeps the stable names; `[MessageUrn("birrapoint:organization.competition-finalized:v1")]` fixes the message type so a CLR rename does not break routing. Envelope = MassTransit JSON envelope (`messageId`, `messageType`, `sentTime`, `message`); `MessageId` is assigned on publish by MassTransit (`NewId`, time-ordered, not RFC 9562 v7); `sentTime` is set when the publish is staged in the outbox. Payload records stay identifiers only (FR-085).

## R-108-7 Cutover (drain then drop)

- **Decision**: PR 2 switches publishers to MassTransit but keeps `BuildingBlocks.Messaging`'s dispatcher and old handlers (as thin adapters over the same reaction code as the consumers) so rows already in the old outboxes drain inside the app. PR 3 removes the block and adds, per context, a migration whose first statement fails (`RAISE EXCEPTION`) if any `OutboxMessages` row is `Pending` or `Delivering`, then drops `OutboxMessages`/`InboxMessages`. Runbook (`Docs/deployment/*.md`): deploy PR 2, wait until the old outboxes hold no pending rows (query given), then deploy PR 3.
- **Alternatives**: copying pending rows into MassTransit tables (rejected in clarify).

## R-108-8 Domain events

- **Decision**: `Entity` gets a private list plus `Raise(IDomainEvent)`, `DomainEvents` and `ClearDomainEvents()`; `IDomainEvent : MediatR.INotification` in `BirraPoint.Common.Domain`. A `DomainEventsInterceptor` in `SavingChangesAsync` publishes collected events through MediatR before the save (loop until no new events, max depth 10), so handler writes and outbox publishes join the same save and transaction. Realtime pushes go through a scoped `IAfterCommit` queue flushed by `SharedTransactionInterceptor` on commit and discarded on rollback; `IEventPublisher` becomes internal to that flush path.
- **Rationale**: MediatR 12.x already in the stack (no new dependency); before-commit dispatch is the only order that keeps the publish atomic.
- **Alternatives**: after-commit dispatch (loses atomicity); MassTransit mediator for domain events (second in-process bus next to MediatR).
