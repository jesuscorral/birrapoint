# Data Model: Replace the custom messaging block with MassTransit

The living model is amended in place: [data-model.md §Messaging tables](../001-birrapoint-mvp/data-model.md)
and [contracts/integration-events.md](../001-birrapoint-mvp/contracts/integration-events.md). This file only
summarises the change.

| Schema | Added (PR 2, MassTransit EF outbox) | Removed (PR 3) |
|---|---|---|
| `messaging` (new, `MessagingDbContext` in Common) | `InboxState`, `OutboxState`, `OutboxMessage` | — |
| `organization`, `judging` | — | `OutboxMessages`, `InboxMessages` |
| `publication` | — | `InboxMessages` |
| `transport` (new) | queues, topics, subscriptions, messages (created by the transport's migration hosted service) | — |

Domain events (PR 4) are in-process only and add no table. `Entity` gains an unmapped domain event list.
