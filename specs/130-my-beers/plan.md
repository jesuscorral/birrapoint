# Implementation Plan: Mis cervezas

**Branch**: `feature/130-my-beers` | **Date**: 2026-12-25 | **Spec**: [spec.md](./spec.md)

## Summary

Four endpoints under `/me/entries`: list, detail, edit and withdraw. Editing reuses the rules and the form of the registration. Withdrawing is a new state that every other query leaves out, protected against a table that takes the beer at the same time.

## Technical Context

**Stack**: C# 14 / .NET 10, Angular 20. No new dependency. **Storage**: `BeerEntries` gains `Version`; `Status` gains the value `Withdrawn`; one migration, no existing row changes meaning.

**Contracts**: [`rest-api.md`](../001-birrapoint-mvp/contracts/rest-api.md) §Brewer registration, [`data-model.md`](../001-birrapoint-mvp/data-model.md), [`quickstart.md`](../001-birrapoint-mvp/quickstart.md) scenario 62, amended with this plan.

## Constitution Check

| Gate | Status |
|---|---|
| Blind anonymity (I) | Pass: no blind code, table or mark towards the brewer; judge answers do not change. |
| State machine (III) | Pass: changes only in `Active`. |
| Security (VII) | Pass: `BREWER` policy, own account only, `404` otherwise. |
| Contract-first / TDD | Pass. |
| Accessibility / performance | Pass: axe on list, form and confirmation; the page is lazy; one query for the beers and a few per competition, bounded by the few competitions of a brewer. |

## Decisions

| # | Decision | Reason |
|---|---|---|
| R-130-1 | `GET /me/entries` returns every beer with all its data, grouped by competition. `GET /me/entries/{id}` adds what the form needs: categories with styles and limits | One call for the page, and current categories when editing |
| R-130-2 | One error, `entry-locked`, with `reason`: `registration-closed`, `at-table` or `withdrawn`. The list carries the same reason | One text per reason on the page |
| R-130-3 | `BeerEntry.Version` is a number that grows with each edit of the brewer, checked under lock; `409 concurrent-edit` | The row version of Postgres also changes when the organizer's actions recalculate the Best of Show mark, which would refuse valid edits |
| R-130-4 | Edit and withdraw take the competition's row, then the beer's row, then read where it sits. Creating or editing a table takes the beers' rows, `FOR SHARE`, after the judges' rows | A beer is never withdrawn and seated (FR-273). The same pattern as rejecting a judge |
| R-130-5 | `IEntryDirectory` counts only `Registered` beers as entries of the competition, and gains `LockCompetitionEntriesAsync` | Judging needs no knowledge of the states |
| R-130-6 | Every query over beers is reviewed: limits, public list and detail, organizer's list, conflict of interest, Best of Show, results and recipients. A participant with no beer left gets no results email | FR-272 |
| R-130-7 | Removing a category keeps working when only withdrawn beers use it; those lose the link and keep the style | The organizer cannot see them, so a refusal would make no sense |
| R-130-8 | The field rules of a beer move to one validator shared by registration and edit | Same rules (FR-267), defined once |
| R-130-9 | The audit entry names the fields that changed, without values, and the actor | The beer can hold emails of other people (FR-274) |

## Approach

**API** (Organization): new slices `Entries/{ListMine,GetMine,Edit,Withdraw}`; `BeerEntry.Edit` and `BeerEntry.Withdraw`; error types `entry-locked` and `concurrent-edit`. **Judging**: `Tables/{Create,Update}` lock the beers.

**PWA**: `features/brewer` with the list, the read-only detail, the edit page with `shared/entries/beer-form`, the withdrawal with the confirm dialog that already exists, and a link to the registration form to add beers.

## Changes to existing E2E files

None: the tests that open the page look only at its heading. New file: `us62-my-beers.spec.ts`.

## Order with #114

Both add a migration to the same module. #114 is merged first; this branch is then rebased and creates its migration again. The local stack runs one branch at a time.

## Risks

- **A query over beers that forgets the state** would show a withdrawn beer. T004 covers each place with one test.
- **Seating many beers waits for a brewer who is saving one of them**, for the length of that transaction.
