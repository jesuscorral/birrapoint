# Implementation Plan: Follow the judging by table, by beer and by judge

**Branch**: `feature/138-organizer-progress` | **Date**: 2026-12-31 | **Spec**: [spec.md](./spec.md)

## Summary

The Judging module gets two new reads and one more list in an existing one. The PWA gets two pages, and the progress screen shows each beer. One rule counts the progress everywhere.

## Technical Context

**Stack**: .NET 10, Angular 20. **New dependencies**: none. **Storage, migrations, error types**: no change. **Contracts**: three rows of [rest-api.md](../001-birrapoint-mvp/contracts/rest-api.md) §Monitoring, all additive, and the meaning of `tableProgress` in [signalr-hub.md](../001-birrapoint-mvp/contracts/signalr-hub.md). `quickstart.md` gets scenarios 89 to 91.

## Constitution Check

| Gate | Status |
|---|---|
| TDD | Pass: integration and Jest first |
| Anonymity (BR-01) | Pass: no judge DTO or message changes; the new reads carry neither beer name nor entrant, and a test asserts it |
| Security (VII) | Pass: the group with the `ORGANIZER` policy; `404` outside own competitions |
| Immutability | Pass: reads only |
| Performance (IX) | Pass: a fixed number of queries whatever the size; measured with the size of SC-137 |
| Accessibility (VIII) | Pass: tables with headers, states in words, axe on the three pages |
| Contract-first (X) | Pass: contracts amended before code |

## Decisions

| # | Decision | Reason |
|---|---|---|
| R-138-1 | One query, `EvaluationsOfActiveJudges`, used by the four places that count: `GetProgress`, the new table read, `TableProjector` and `EvaluationCompletedHandler` | Today there are three copies of the count, and all of them include removed judges (FR-383) |
| R-138-2 | The table read returns the submitted evaluations as a flat list of judge and beer. The page builds the two groups | One read serves both views, and they cannot disagree |
| R-138-3 | No new SignalR event. On `EvaluationCompleted`, `TableOrderFixed`, `DiscrepancyRaised`, `DiscrepancyResolved`, `TableClosed` and `JudgeRemoved` the page asks for its data again, at most once every 250 ms. An adjusted evaluation always raises or resolves a discrepancy, so it is covered | The events say that something changed and REST has the truth, as the contract says |
| R-138-4 | A shared `LiveCompetition` in `core/realtime` joins the group, listens, tells about changes and reconnections, and leaves. The three pages use it | Otherwise the same 40 lines three times |
| R-138-5 | `CompetitionHubService.start()` returns the pending start when there is one | Today a page opened while the previous one was still connecting stays without live changes |
| R-138-6 | The progress screen takes its beers from `GET .../progress` and stops asking for `GET .../entries` | That answer has the beer names, which FR-389 leaves out |
| R-138-7 | Removed judges are shown on the table page and on their own page. The progress screen keeps listing only the active ones | It is where judges are removed, and `us12-removal` fixes that the row goes away |
| R-138-8 | The catalog of descriptors moves from `features/evaluation-sheet` to `shared/evaluations`, next to a read-only component of a sheet used by the detail of a beer and the page of the judge | A feature must not import another; the labels stay in one place |

## Approach

1. **Backend**: the shared count; `samples` in `GetProgress`; slices `Monitoring/GetTableProgress` and `Monitoring/GetJudgeEvaluations`.
2. **Realtime in the PWA**: `start()` and `LiveCompetition`.
3. **Pages** in `features/dashboard`: `competition-monitor` (beers with progress, link to each table), `table-progress` at `/organizer/competitions/:id/monitor/tables/:tableId`, and `judge-evaluations` at `.../tables/:tableId/judges/:judgeId`.
4. **Sheet**: `shared/evaluations`, with descriptors and feedback in Spanish.

**Who**: the main session implements everything; `docs-keeper` updates the living doc; `senior-code-reviewer` reviews. No ADR.

## Test strategy

- **Integration, first and failing**: the count without removed judges in the four places; the two new reads with pending, submitted, waiting for consensus and removed; `404` for another organizer, `403` for a judge, `401` without a token; no beer name or entrant in the answers.
- **Jest, first and failing**: `start()` twice, `LiveCompetition`, the three pages and the sheet.
- **E2E**: one new `us89-organizer-progress.spec.ts` in one walk through the three pages, with a live change and axe. `us9`, `us11` and `us12` run as they are.
- **Speed**: the three reads join `api-budgets.js`. k6 is not installed here, so SC-137 is measured once with a throwaway test against a real Postgres.

## Changes to existing E2E files

None. The progress screen keeps the texts and classes that `us9` and `us12` look for.

## Risks

- **Many judges submitting at once** make every open page ask for its data again. The limit of 250 ms keeps it to four reads per second for each page.
- **The percentages go down** in competitions where a judge had been removed. It is the correction asked for.
