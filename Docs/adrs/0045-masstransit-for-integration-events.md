# 0045 - MassTransit for integration events, PostgreSQL transport and EF Core outbox

**Status:** Proposed (supersedes [ADR-0042](0042-integration-events-outbox.md) once accepted; needs a constitution amendment)
**Date:** 2026-12-01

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

**Domain events: none.** Aggregates raise nothing; slice handlers call side effects imperatively.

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
| **B. MassTransit, PostgreSQL SQL transport, EF Core outbox** | 1:1 with what we built (bus outbox in the caller's `SaveChanges`, consumer inbox on `MessageId`); outbox per `DbContext` fits ADR-0043; Postgres as broker = no new infrastructure; RabbitMQ later is configuration; retries, redelivery, `_error` queues, scheduling, sagas/routing slips, OpenTelemetry built in | v9 is commercial; v8 (Apache 2.0) maintenance ends at the end of 2026; reverses ADR-0042; table and data migration per context |
| C. MassTransit v9 licensed | As B with support and patches | License cost; constitution forbids paid dependencies today |
| D. Wolverine (MIT) | Open source; durable Postgres outbox/inbox, local queues, scheduling; could also replace MediatR | Convention and code-generation magic; per-module multi-`DbContext` outbox needs a spike; steeper learning curve |
| E. CAP (MIT) | Simple outbox/inbox with EF + Postgres | String topics in attributes, own tables, little for jobs or workflows |
| F. Dapr pub/sub over the custom outbox (#108 as written) | Practises a real broker | Adds sidecar, broker and Terraform while keeping the custom outbox: more, not less |

## Decision

- Adopt **MassTransit** for integration events and remove `BuildingBlocks.Messaging`.
- **Transport: `MassTransit.SqlTransport.PostgreSql`** (PostgreSQL as broker, same database, no new infrastructure).
  RabbitMQ remains a configuration-only change for a later issue; Dapr stays for secrets only, Dapr pub/sub is dropped.
  The transport creates its own schema and roles (DDL rights needed on Neon) and polls the database; its receive
  polling, maintenance loop and the bus-outbox delivery `QueryDelay` must fit the Neon compute budget (ADR-0025, see
  Consequences).
- **Outbox per module**: `AddEntityFrameworkOutbox<TContext>` for `OrganizationDbContext`, `JudgingDbContext`,
  `PublicationDbContext`. **Bus outbox only for publishing modules** (Organization, Judging): messages commit with the
  state change and MassTransit's delivery service sends them. Publication only consumes today, so it gets the outbox
  tables for its consumer inbox but no bus outbox. **Inbox per consumer endpoint**: `UseEntityFrameworkOutbox<TContext>`
  on the consuming module's context, so the handler's effect and the de-duplication row commit together. MassTransit
  outbox/inbox tables live in each module schema; the transport tables in its own schema.
- **Publishing through a context-typed outbox**: with more than one bus outbox on one bus, a plain scoped
  `IPublishEndpoint` cannot tell which `DbContext` stages the message, so publishers must go through an outbox bound
  to their module's context (`IScopedBusOutbox<TContext>` or equivalent if the pinned version has it, otherwise one
  bus per module with MultiBus). The implementing spike verifies the mechanism on the pinned version before any
  publisher moves; a message staged in another module's context would break the atomic publish.
- Event records stay in `src/BirraPoint.Contracts/<M>/IntegrationEvents/` as message contracts; identifiers only
  (FR-085), stable message names kept (`organization.competition-finalized`, ...). `IIntegrationEventHandler<T>`
  becomes `IConsumer<T>`; `IIntegrationEventPublisher.Publish` becomes a publish on that context-typed outbox. Handlers stay
  idempotent and order-insensitive (at-least-once).
- **Lightweight domain events**: `Entity` collects domain events raised by aggregate methods; an EF `SaveChanges`
  interceptor dispatches them in-process before commit (MediatR 12.x notifications). Their handlers publish integration
  events to the outbox and register realtime pushes to run after commit, so slice handlers stop calling
  `IEventPublisher` and the `DiscrepancyRaised`/`DiscrepancyResolved` fan-out lives in one place.
- External callbacks (Stripe webhook, #125) derive a deterministic `MessageId` from the provider event id, so the
  consumer inbox drops replays.
- **License**: pin MassTransit 8.x (Apache 2.0), the same policy as MediatR 12.x, unless the clarify phase of the
  implementing issue decides to license v9. Revisit when 8.x stops receiving security fixes.
- `BuildingBlocks.Jobs` stays for now; moving the six job types to consumers (with a status table or saga for
  `DispatchProgress`) is a follow-up decision.

## Consequences

- Easier: about 1,800 lines of messaging infrastructure removed; retries, dead-letter, scheduling and tracing come
  from a maintained library; switching to RabbitMQ (or a service split) is configuration; new events from #115 are a
  record plus a consumer; realtime fan-out is centralised behind domain events.
- Harder: a framework with its own conventions and tables; one migration per module context and a cutover that drains
  pending `OutboxMessage` rows first; dead-letter inspection moves to MassTransit `_error` queues (still no UI).
- Risk: MassTransit 8.x receives no maintenance after 2026; a pinned version without security fixes, or a paid v9.
  Wolverine (option D) is the fallback if the license becomes unacceptable.
- Risk: PostgreSQL as broker conflicts with the Neon compute budget (ADR-0025: the dispatch safety-net poll defaults
  to 1 h in the cloud so Neon can suspend; 24/7 at 0.25 CU is about 182 CU-h/month against 100 free). The spike
  measures idle database activity of the SQL transport plus outbox delivery on Neon and sets polling and `QueryDelay`
  through configuration (Terraform variables, like `dispatch_poll_interval`) to fit it, or the plan records accepting
  a paid Neon plan. If neither is acceptable, an external broker (RabbitMQ) moves forward from the follow-up issue.
- Risk: the context-typed bus outbox (Decision) may need MultiBus on 8.x, which adds one bus registration per
  publishing module.
- Governance: constitution amendment (stack: MassTransit added, Dapr pub/sub not adopted); ADR-0042 marked
  superseded when this ADR is accepted; `Docs/arquitectura_viva.md`, `contracts/` (message names, envelope) and
  `CLAUDE.md` updated with the implementation. Delivered by #108 (rescoped).
- Still open from ADR-0042: a `GeneratePdfs` run in progress when a correction lands can write an old-score PDF.
