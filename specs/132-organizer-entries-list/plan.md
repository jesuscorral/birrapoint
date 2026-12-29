# Implementation Plan: Organizer entries list with payment status and .xlsx export

**Branch**: `feature/132-organizer-entries-list` | **Date**: 2026-12-29 | **Spec**: [spec.md](./spec.md)

## Summary

Two read-only organizer operations over the existing data: the complete list of entries with brewer, status and payment, and the same rows as an `.xlsx` file. The beers step shows the list with filters and the download.

## Technical Context

**Stack**: C# 14 / .NET 10, Angular 20. **New dependency**: ClosedXML 0.105.1 (MIT), in Organization only. **Storage**: no change, no migration.

**Contracts**, amended before the code: [`rest-api.md`](../001-birrapoint-mvp/contracts/rest-api.md) (§Entries (organizer)), [`quickstart.md`](../001-birrapoint-mvp/quickstart.md) (scenario 79). No new error, event or hub message.

## Constitution Check

| Gate | Status |
|---|---|
| Stack (V, pinned) | Pass: writing `.xlsx` with typed cells is not in .NET; justified in R-132-3. The constitution does not list it |
| Contract-first / TDD | Pass |
| Anonymity (BR-01) | Pass: organizer policy and ownership; `GET .../entries`, tables and judge payloads stay as they are |
| Security (VII) | Pass: another organizer gets `404`, a judge `403`; brewer texts are written as text |
| Accessibility (VIII) | Pass: labelled filters, announced count, axe |
| Performance (IX) | Pass: one projection with its joins, no query per row; the file is made on request |

## Decisions

| # | Decision | Reason |
|---|---|---|
| R-132-1 | New `GET /competitions/{id}/registrations` and `GET /competitions/{id}/registrations/export`. `GET /competitions/{id}/entries` does not change | It feeds the table board and the monitor, which need only registered beers (FR-345). Widening it could offer a withdrawn beer to a table |
| R-132-2 | Both read the same rows from one shared query in `Entries/Shared/`, and take the statuses from `BeerEntry.StatusAt` and `EntryPayment.StatusAt` | The list, the file and the brewer's view cannot disagree (FR-339) |
| R-132-3 | ClosedXML writes the file, directly in Organization | It is the library used until the import was removed, and it writes typed cells: a string set as a value is never a formula (FR-343). It has one user, like QuestPDF in Publication, so it gets no building block |
| R-132-4 | Fixed column widths | No measuring of texts, so no dependency on the fonts of the container |
| R-132-5 | Filters run in the browser | A competition has hundreds of beers; the whole list is already there |
| R-132-6 | The heading keeps "Cervezas inscritas (n)" with the registered ones; the total goes below | FR-341, and the tests that read the heading stay valid |

## Approach

**API** (Organization): slices `Entries/ListRegistrations` and `Entries/ExportRegistrations`, shared `Entries/Shared/CompetitionRegistrations.cs` (query) and `RegistrationsWorkbook.cs` (file); an organizer group in `Entries/Setup.cs`. Package in `Directory.Packages.props` and the module.

**PWA**: `entries-api.service.ts` gets both calls; the list with its filters is a new `steps/registrations-list.component.ts` used by `beers-step`; labels in `shared/entries/entry-status.ts`, shared with "Mis cervezas"; the download helper of the results screen moves to `shared/` and is used by both.

**Who**: the main session implements everything; `docs-keeper` the docs with ADR-0057 (ClosedXML to write); `senior-code-reviewer` the review.

## Test strategy

- **Integration, first and failing**: one competition with every status, comparing the list, the file and the brewer's view (SC-120); access (`401`, `403`, `404`) for both; a text that starts with `=`; the list of endpoints; `GET .../entries` and judge payloads keep their tests.
- **Jest**: rows, each filter and combined, count, empty result against no beers, export and its failure.
- **E2E**: new `us79-entries-list.spec.ts` with the simulated payment provider: paid, unpaid and withdrawn beers, filters, download, axe.
- **SC-119** is measured once with 500 entries and the result goes in the PR.
- Full integration suite once before the PR, plus E2E smoke, the new spec and those that read blind codes.

## Changes to existing E2E files (they need your permission)

| File | Change |
|---|---|
| `support/organizer-wizard.ts` | `blindCodesByStyle` finds the style in its new column and reads only registered beers, as before |

No existing spec changes.

## Risks

- **The file has personal data and links blind codes to brewers.** A notice next to the button says that it must not reach the judges.
- **ClosedXML brings its own dependencies** (OpenXML SDK, fonts). The image grows a few MB; CI checks for vulnerable packages.
