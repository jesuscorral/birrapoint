# 0059 - RabbitMQ as MassTransit transport, chosen per deployment

**Status:** Accepted (amends [ADR-0045](0045-masstransit-for-integration-events.md); constitution v1.10.0)
**Date:** 2027-01-01

## Context

Integration events and background work travel through the application database (ADR-0045, ADR-0047). A real broker
takes that load off Neon, whose transport is polled (ADR-0025), prepares a split into services and gives practice with
one. Specification: `specs/152-rabbitmq-transport/`.

## Decision

- `Messaging:Transport:Type` = `Postgres` (default) or `RabbitMq`, with the address in `ConnectionStrings:rabbitmq`.
  Same bus, consumers, queue names, outbox, inbox and retries. Durable classic queues. No broker plugin.
- Local: Aspire runs RabbitMQ. Cloud: managed CloudAMQP, one instance per deployment, and RabbitMQ by default
  (`messaging_transport`); runbook in [azure.md](../deployment/azure.md#message-broker).
- **Delayed messages** (the delay plugin is not on CloudAMQP shared plans): two queues without consumer per delayed
  message type, `<entity>_delay_short` (up to 5 minutes) and `<entity>_delay_long`, with per-message expiry and
  dead-letter to the message's exchange. Sends are `mandatory`, so a missing queue keeps the message in the outbox.
  Modules declare these types with `AddDelayedMessage<T>()`.
- **Recovery**: `BrokerRecovery` declares the delay queues at each connection, after a failed send and once a day, then
  wakes the outbox, whose own query runs every 10 minutes in the cloud.
- **Durability**: MassTransit treats internal message types as temporary and would declare their exchanges non-durable
  and auto-delete, so the transport forces them durable.
- **TLS**: MassTransit accepts a certificate of an unknown authority by default, so every certificate error is
  enforced. Production accepts only `amqps`.
- **Change of transport**: the outbox stores the full destination address and, when staged for PostgreSQL, plain JSON
  instead of the MassTransit envelope. `OutboxAddresses` re-addresses undelivered rows at start, in both directions, and
  the RabbitMQ bus also reads plain JSON. That step drops delays; consumers check their time and wait again.
- **Drain guard**: `TransportDrainGuard` refuses the start on RabbitMQ while the PostgreSQL transport holds messages for
  consumers of the build. It and `OutboxAddresses` run with the startup migrations.
- **Outage**: without the broker the application starts and saves; `/health` answers `200` with `Degraded`.

### CloudAMQP free plan (Little Lemur, [plans](https://www.cloudamqp.com/plans.html))

| Limit | Free plan | Use |
|---|---|---|
| Queues | 100 | 43 at most: 12 consumer, 6 delay, up to 12 `_error` and 12 `_skipped`, 1 of the bus |
| Connections | 20 | about 2 (4 while two revisions overlap) |
| Messages a month | 1,000,000 (send and receive count one each); blocked until the 1st when exhausted | a few thousand for a competition of 200 brewers (estimate) |
| Queued messages | 10,000 | |
| Idle queue | 28 days maximum | error queues included |
| Idle instance | deleted after 2 months without traffic | |
| Plugins | none | |

## Alternatives

| Option | Why not |
|---|---|
| Stay on PostgreSQL | Keeps polling Neon; no broker |
| Delay plugin | Not on the free plan |
| Own RabbitMQ in the cloud | Operation and disk to manage |

## Consequences

- One setting goes back to PostgreSQL. Messages already in the broker must be drained first; nothing enforces it.
- **Stop the running version before changing the transport, in both directions.** The drain guard and `OutboxAddresses`
  run once, at start. On Azure the old revision keeps working until the new one is ready, so a message it moves to the old
  transport after the check has no reader, and a row it stages in the outbox blocks the outbox of the new one until a
  restart. AWS stops the old task first. The runbooks make it a step (FR-409).
- Two transports to maintain and test.
- A delayed message can be late when one with a longer wait is ahead in its queue (a queue expires only its first).
- On the free plan, failed messages in `_error` are lost if the queue is deleted for idleness.
- CloudAMQP behaviour (certificate, queue expiry, region) is untested until a human applies the infrastructure.
- The outbox stays in the database, which is still queried for pending rows.
- MassTransit 8 maintenance was announced only until the end of 2026 (ADR-0045).
