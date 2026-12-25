# Implementation Plan: Brewer registers beers

**Branch**: `feature/120-brewer-entries` | **Date**: 2026-12-25 | **Spec**: [spec.md](./spec.md)

## Summary

One `GET` gives the form everything it needs and one `POST` registers all its beers in a single transaction, under the competition's row lock. The result is ordinary `Participant` and `BeerEntry` rows. Conflict of interest starts to compare accounts.

## Technical Context

**Stack**: C# 14 / .NET 10, Angular 20. No new dependency. **Storage**: new `BrewerProfiles`; new columns on `Participants` and `BeerEntries`; one migration.

**Contracts**: [`rest-api.md`](../001-birrapoint-mvp/contracts/rest-api.md) §Brewer registration, [`integration-events.md`](../001-birrapoint-mvp/contracts/integration-events.md), [`data-model.md`](../001-birrapoint-mvp/data-model.md), [`quickstart.md`](../001-birrapoint-mvp/quickstart.md) scenario 57, amended with this plan.

## Constitution Check

| Gate | Status |
|---|---|
| Blind anonymity (I) | Pass: no blind code towards the brewer, no brewer data towards judges; contract tests for both. |
| Security (VII) | Pass: `BREWER` policy; the account comes from the token; everything is validated on the server. |
| Contract-first / TDD | Pass. |
| Accessibility / performance | Pass: axe on the form, which is lazy; one lock and few queries per registration. |

## Decisions

| # | Decision | Reason |
|---|---|---|
| R-120-1 | The form's `GET` returns categories with ids, styles, limits, places left, the brewer's own margin and their details. There is no separate profile endpoint | The public detail has no ids or counts (FR-190), and one call is enough |
| R-120-2 | The limits live in one class, `EntryRules`, used by the registration and by the import parser, and travel in that `GET` | Defined once (FR-238) |
| R-120-3 | The registration locks the competition's row, then checks state, window, limits and categories. The import consolidation takes the same lock | No overselling and no repeated blind codes |
| R-120-4 | The form generates a submission id, stored on its beers. The same id returns the same beers | A double press or a retry registers once (FR-243), without another table |
| R-120-5 | One error, `entry-limit-reached`, with how many can still be added and whether the competition's or the brewer's limit was hit | One message on the form, two texts |
| R-120-6 | An imported participant with the same email is linked only if the account's email is verified; otherwise `409 email-not-verified` | Nobody takes over the registration of another person. In production every email is verified |
| R-120-7 | `BeerEntry.Status` exists with the single value `Registered`, also for the existing rows | #124 adds the others |
| R-120-8 | Conflict of interest compares accounts when both sides have one, and emails otherwise; collaborators by email | FR-248 |
| R-120-9 | Replacing the categories keeps the ones that already exist, by name, and answers `409 category-in-use` if a category or style with beers would be lost | Today it ends in a generic error once there are beers, and with open registration that becomes common |
| R-120-10 | Confirmation email as a background message with ids only | Same pattern as the rest (ADR-0047) |
| R-120-11 | The beer fields are a component of their own, `shared/entries/beer-form` | #130 reuses it |

## Approach

**API** (Organization): `Domain/{BrewerProfile,EntryRules}`; new area `Entries/` with `GetForm` and `Register`, and its email consumer in `Jobs/`; `BlindCodeGenerator` moves out of the import; `ConflictOfInterestChecker` by account; `SetCategories` as in R-120-9.

**PWA**: `features/registration/beer-registration` replaces the provisional beer page; reusable beer form; provisional privacy text with its version; the wizard's categories step shows the new conflict.

## Changes to existing E2E files (need the user's approval)

| File | Change | Reason |
|---|---|---|
| `us49-signup-roles.spec.ts` | The beer page shows the form instead of "El formulario estará disponible pronto" | FR-202 amended |

The axe sweep already visits this page and only its content changes. New file: `us57-brewer-entries.spec.ts`.

## After #170 is merged

Rebase; create the migration again on top of the new one; call the recalculation of the Best of Show mark when registering; add its test; delete the provisional page if nobody uses it.

The local stack of this branch runs only after that rebase, so the shared local database gets the migrations in order.

## Risks

- **Renaming a category with beers** counts as removing it, because the request identifies categories by name, so it is refused.
- **The privacy text is provisional.** It must not reach production without the final one.
- **The organizer lowers the limit below the registered beers**: nothing is removed, and no more are accepted.
