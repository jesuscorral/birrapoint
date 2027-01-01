# Implementation Plan: RabbitMQ as the message broker

**Branch**: `feature/152-rabbitmq-transport` | **Date**: 2027-01-01 | **Spec**: [spec.md](./spec.md)

## Summary

The one MassTransit bus can run on PostgreSQL, as today, or on RabbitMQ, by a setting. Outbox, inbox, retries, consumers and names do not change. Two PRs: code, tests and local stack first; then CloudAMQP in both clouds.

## Technical Context

**Stack**: .NET 10, MassTransit 8.5.13, RabbitMQ 4, Terraform. **New dependencies** (constitution amendment 1.10.0): `MassTransit.RabbitMQ` 8.5.13 (Apache 2.0) in `BirraPoint.Common`; `Aspire.Hosting.RabbitMQ` 13.6.5 in the AppHost; `Testcontainers.RabbitMq` 4.17.0 in tests; Terraform provider `cloudamqp/cloudamqp` 1.x. **Storage and migrations**: none. **HTTP and SignalR contracts**: no change. **Contract**: [integration-events.md](../001-birrapoint-mvp/contracts/integration-events.md) §RabbitMQ.

## Constitution Check

| Gate | Status |
|---|---|
| Stack | Needs amendment 1.10.0 (message broker), the first task |
| TDD | Pass: integration tests against a real RabbitMQ first |
| Anonymity (BR-01) | Pass: no message changes; they carry identifiers only |
| Security (VII) | Pass: TLS with the certificate checked (R-152-5), address only in the secret store |
| Idempotent and immutable | Pass: outbox and inbox stay in the database |
| Performance (IX) | Pass: measured with SC-140 |

## Decisions

| # | Decision | Reason |
|---|---|---|
| R-152-1 | `Messaging:Transport:Type` = `Postgres` (default) or `RabbitMq`, and `ConnectionStrings:rabbitmq` | The issue wrote `Messaging:Transport`, but that is already the section of `PollingInterval` and a key cannot be both a value and a section for the options binder. Aspire injects the connection string with that name |
| R-152-2 | Delayed messages wait in queues of their own, without a consumer: `<message>_delay_short` (up to 5 minutes) and `<message>_delay_long`. The message carries its expiry, and the queue passes what expires to the exchange of the message. A module declares which messages can be delayed | MassTransit delays on RabbitMQ with a plugin, and shared CloudAMQP plans have none. Tried on RabbitMQ 4.4.2: 2 s arrived after 2.01 s, 6 s after 5.97 s, and one already due after 1.94 s. Two queues, because a queue only expires its first message: a 5 minute wait must not stand behind a 1 hour one |
| R-152-3 | Sends to a delay queue are `mandatory`, and the queues are declared at each connection and once a day | The plan deletes queues without use for 28 days, and these have no consumer. Tried: with the queue missing the send fails, so the outbox keeps the message. Declaring it again counts as use in RabbitMQ |
| R-152-4 | When the broker is back, the outbox is woken | In the cloud it only looks by itself every 10 minutes (ADR-0025), and a send that failed just before would wait for that (SC-141) |
| R-152-5 | With `amqps`, every certificate error is enforced. In production only `amqps` is accepted | The library accepts by default a certificate of an unknown authority (`RemoteCertificateChainErrors`) |
| R-152-6 | `TransportDrainGuard`, next to the two guards that exist, stops the start before any migration while messages wait in `transport` for a consumer of this build, delayed ones included | FR-398. Queues without a consumer do not count: ADR-0047 left some behind |
| R-152-7 | Durable classic queues, library defaults | One node, so replicated queues add nothing, and shared plans do not offer them |
| R-152-8 | On RabbitMQ the hosted service that creates the `transport` schema is not registered. The outbox query delay stays | There is nothing to create or poll; the outbox still lives in Neon |
| R-152-9 | The local broker is persistent and has a volume, like Postgres. `Messaging:Transport:Type=Postgres` in the AppHost starts the stack without it | A delayed message survives a restart of the stack |
| R-152-10 | CloudAMQP in `infra/shared/modules/cloudamqp`, used by both roots, `birrapoint-<env>-amqp` and `birrapoint-<env>-aws-amqp` | Same pattern as Neon: one account for both clouds, so the names must differ |
| R-152-11 | Default region on AWS for both: `eu-central-1` for the AWS root and `eu-west-1` for the Azure one, whose location is North Europe (Dublin) | The provider says that AWS regions have shared servers and does not say it of Azure. The list needs an account, so a human confirms it at the first apply |
| R-152-12 | The instance exists also with `messaging_transport = "Postgres"` | Going back must not delete messages that still wait in the broker |
| R-152-13 | After the migrations, the start gives the address of the new transport to what the outbox had not sent, in both directions. The bus on RabbitMQ also reads plain JSON | Found while implementing. The outbox stores the full address (`db://` or `rabbitmq://`) and the PostgreSQL transport stages plain JSON, so those rows would stay there for ever |
| R-152-14 | The exchange of every message is forced to be durable | Found while implementing. The library takes `internal` types, which are all the messages of the modules, for temporary ones, and a restart of the broker would delete their exchanges |
| R-152-15 | Without the broker `/health` answers `Degraded` with `200` | With `503` the cloud would stop sending traffic to an application that still serves and saves (FR-397) |

### Topology against the free plan (SC-144)

12 consumers: 12 queues, 12 `_error` and 12 `_skipped` at most (created only when used), 6 delay queues and the one of the bus: **43 of 100**. Connections: one for the bus and one for a moment each day: **2 of 20**, 4 while two revisions overlap. Messages: about 2 operations each, 4 if delayed; an estimate of 5 messages for each brewer gives 2,000 to 4,000 operations for a competition of 200 brewers, of 1,000,000 a month.

## Approach

**PR 1: code and local stack**

1. Constitution 1.10.0, ADR-0059, contract.
2. `Messaging`: options and validation; `AddBirraPointMessaging` splits what is common from each transport; `RabbitMq/` with connection, delay queues, mandatory filter, daily declaration and wake-up of the outbox; `AddDelayedMessage<T>()` used by Organization and Publication.
3. `TransportDrainGuard` in the host.
4. AppHost with RabbitMQ and its console.

**PR 2: cloud**, from `main` once the first is merged; closes the issue

5. Module `cloudamqp`, both roots, secret `ConnectionStrings--rabbitmq` in Key Vault and Secrets Manager, read through Dapr; `messaging_transport`, `cloudamqp_plan`, `cloudamqp_region`.
6. Teardown and Pester in both clouds, with the rule of Neon: only the id in the state, with its name checked.
7. Workflows with `CLOUDAMQP_APIKEY`, `ci-setup.md` and both runbooks.

**Who**: the main session implements PR 1. In PR 2, `infra-engineer` may take Terraform and teardown. `docs-keeper` updates the living doc and `senior-code-reviewer` reviews both. No agent applies anything.

## Test strategy

- **Unit, first and failing**: options (unknown type, missing address, `amqp` in production), TLS policy, drain guard message.
- **Integration with a real RabbitMQ, first and failing**: publish on commit and nothing on rollback; redelivery dropped by the inbox; retries, `_error` and other messages flowing; the after-commit notices only on success, which the comment of the issue asks for; delay respected, and message kept with its queue missing; broker stopped and back; the whole chain from `Finalized` to the emails; commit to reaction under 1 second; a name for every queue.
- **Integration on PostgreSQL**: the drain guard with a waiting, a delayed, a failed and an orphan message. The suites that exist do not change.
- **E2E**: no new spec. The suite runs on the AppHost, so from PR 1 it runs on RabbitMQ: `@smoke` and `us10-dispatch`, plus the payment specs.
- **PR 2**: `terraform validate` and `terraform test` with mocked providers, Pester and the workflow checks.

## Risks

- **MassTransit 8 has no announced maintenance since the end of 2026** (ADR-0045). Repeated in ADR-0059.
- **CloudAMQP is not tried for real** until a human applies it: region with a shared server, certificate, expiry of queues. The runbook has the steps, and the way back is one setting.
- **A delayed message can arrive late** if one with a longer wait is ahead in its queue: under 5 minutes in the short queue, and up to an hour in the long one, only when its delays differ.
- **The local stack downloads one more image** the first time.
