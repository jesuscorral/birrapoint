# Implementation Plan: Close-table readiness for judges

**Spec**: [spec.md](spec.md) | **Branch**: `feature/137-close-table-readiness`

## Approach

1. **Domain**: `TastingTable.CloseBlockers(facts)` returns every reason. `Close` throws the first one, so both share one rule (FR-176).
2. **Facts**: `Evaluations/Shared/TableCloseFactsLoader` holds the queries that lived in the `CloseTable` handler. The close command calls it after its row lock.
3. **Slice**: `Evaluations/GetCloseReadiness/`. Codes are the last segment of the URNs in the module's error catalog.
4. **Realtime**: `EvaluationCompletedHandler` also pushes `TableProgressChanged` to the table group (FR-180).
5. **PWA**: `judge-table-order.component.ts` replaces `canCloseTable` (own samples only) with the server's readiness.
6. **Contracts**: `rest-api.md` and `signalr-hub.md`, amended before the code. Both changes are additive.

## Constitution Check

Spec-driven: approval pending, see the spec's status. TDD: tests written first. Anonymity: contract test on the response and the event. No new dependency, no migration.

## Test strategy

- Unit: `CloseBlockers` in every state of SC-064.
- Integration: endpoint shape, agreement with close, `404`, hub event payload.
- Jest: disabled and enabled button, reasons, refresh on each event, reconnection, `409`.
- E2E: the existing `us8-close` and `us11-discrepancy` specs assert the old behaviour. Changing an assertion needs the user's approval (FR-171), so they are listed on the PR, not edited.
