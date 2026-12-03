# Quickstart: MassTransit messaging (#108)

Validation scenarios for US30–US32. The behaviour scenarios of US18–US21 in
[specs/106 quickstart](../106-integration-events-outbox/quickstart.md) still apply unchanged.

1. **US30 — exactly once**: start the stack (`dotnet run --project src/Aspire/BirraPoint.AppHost`), finalize an
   `InEvaluation` competition. Within 1 s a `GeneratePdfs` job exists for it. In `messaging."OutboxMessage"` the
   row is gone after delivery; `messaging."InboxState"` holds one row for the message id and consumer.
2. **US30 — cutover**: before deploying PR 3, `SELECT count(*) FROM organization."OutboxMessages" WHERE "Status" IN ('Pending','Delivering')`
   (and `judging`) returns 0; PR 3's migration fails if it does not.
3. **US31 — error queue**: `dotnet test tests/BirraPoint.Api.IntegrationTests --filter "FullyQualifiedName~IntegrationEvents"`;
   the failing-consumer test shows the message in the consumer's `_error` queue and an error log with type, id and consumer only.
4. **US32 — domain events**: submit two evaluations more than 7 points apart: the table and organizers receive
   `DiscrepancyRaised` once each, after commit (same as before); the architecture tests confirm no slice handler
   depends on `IEventPublisher`.
