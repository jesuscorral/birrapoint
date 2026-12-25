# Implementation Plan: Judge allergies and intolerances

**Branch**: `feature/114-judge-allergies` | **Date**: 2026-12-25 | **Spec**: [spec.md](./spec.md)

## Summary

One value, the allergy declaration, travels with the judge data that already goes from the form to the profile, the application and the competition's judge. One new endpoint corrects it. The organizer reads it in two lists that they already load.

## Technical Context

**Stack**: C# 14 / .NET 10, Angular 20. No new dependency. **Storage**: the same columns on `JudgeProfiles`, `JudgeApplications` and `Judges`; one migration, all nullable, no existing row changes.

**Contracts**: [`rest-api.md`](../001-birrapoint-mvp/contracts/rest-api.md) §Judge applications and §Judges, [`data-model.md`](../001-birrapoint-mvp/data-model.md), [`quickstart.md`](../001-birrapoint-mvp/quickstart.md) scenario 60, amended with this plan.

## Constitution Check

| Gate | Status |
|---|---|
| Blind anonymity (I) | Pass: no entrant data involved. |
| Security (VII) | Pass: only the judge and the owner of the competition receive it; contract tests assert its absence elsewhere. Never logged, audited or sent. |
| Contract-first / TDD | Pass. |
| Accessibility / performance | Pass: axe on the three screens; no extra request on the board. |

## Decisions

| # | Decision | Reason |
|---|---|---|
| R-114-1 | A value object `AllergyDeclaration` (allergens, other text, consent moment and version), `null` when nothing is declared, part of `JudgeData` | It cannot exist without consent, and it is copied where the rest of the data already is |
| R-114-2 | The allergens are a closed enum of 14, stored as a text array; the PWA holds the Spanish names | Readable rows, and a later match with beers needs no migration |
| R-114-3 | `PUT /me/judge-applications/{id}/allergies` replaces the whole declaration under the competition lock, on the application, the accepted judge and the profile. An empty one clears it | One operation for correcting and clearing (FR-255) |
| R-114-4 | On acceptance the application's declaration is copied as it is, also when empty, unlike the other fields | A cleared allergy must not come back from an old value |
| R-114-5 | The organizer gets it in `GET .../judge-applications` and `GET .../judges`, which feed the review and the table board. It does not enter `IJudgeDirectory` or any other contract between modules | Judging, which answers judges, never holds it (FR-259) |
| R-114-6 | The consent text and its version follow the pattern of the beer registration, with their own version | Two different purposes, two texts |
| R-114-7 | The correction leaves no audit entry | An audit entry would keep health data, or reveal that it exists (FR-260) |

## Approach

**API** (Organization): `Domain/{Allergen,AllergyDeclaration}`; `JudgeData`, `JudgeProfile`, `JudgeApplication` and `Judge` carry it; `JudgeApplications/{GetForm,Submit,List,ListMine}` extended; new slice `JudgeApplications/SetAllergies`; `Judges/List` extended.

**PWA**: a reusable field `shared/judges/allergies-field` (checkboxes, other text, consent) in the application form and in "Mis solicitudes"; the declared list in the applications review; a mark with text on the judges of the table board, and the detail in the judge panel that already opens from it.

## Changes to existing E2E files

None: the question is optional. New file: `us60-judge-allergies.spec.ts`.

## Order with #130

Both add a migration to the same module. This one is merged first. The branch that comes second is rebased and creates its migration again. The local stack runs one branch at a time.

## Risks

- **The consent text is provisional** and must not reach production without the final one.
- **Backups and past competitions keep the data** until #193.
