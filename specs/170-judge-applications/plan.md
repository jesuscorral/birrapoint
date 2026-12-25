# Implementation Plan: Judge applications

**Branch**: `feature/170-judge-applications` | **Date**: 2026-12-25 | **Spec**: [spec.md](./spec.md)

## Summary

A judge applies from the public page; the application is its own record. Accepting it creates the competition's `Judge` row, and rejecting an accepted judge removes it. So "has a `Judge` row" means "accepted", and the table board, the conflict check and the workspace need no new filter.

## Technical Context

**Stack**: C# 14 / .NET 10, Angular 20. No new dependency. **Storage**: two new tables in `organization`, two indexes on `Judges`; one migration.

**Contracts**: [`rest-api.md`](../001-birrapoint-mvp/contracts/rest-api.md) §Judge applications, [`integration-events.md`](../001-birrapoint-mvp/contracts/integration-events.md), [`data-model.md`](../001-birrapoint-mvp/data-model.md), [`quickstart.md`](../001-birrapoint-mvp/quickstart.md) scenario 54, amended with this plan.

## Constitution Check

| Gate | Status |
|---|---|
| Security (VII) | Pass: identity from the token; `404` for what is not the caller's; a verified email is needed to link by email. |
| Blind anonymity (I) | Pass: no judge payload changes. |
| State machine, immutability | Pass: the selection freezes at `InEvaluation`, checked under the competition's row lock. |
| Contract-first / TDD | Pass: contracts first; tests first. |
| Accessibility / performance | Pass: axe on the new pages, which are lazy; the lists use one query. |

## Decisions

| # | Decision | Reason |
|---|---|---|
| R-170-1 | `JudgeApplication` is separate from `Judge`. This refines ADR-0051, which copied the data straight into `Judge` | Otherwise every query over judges would need a status filter, and a forgotten one would let a rejected judge in |
| R-170-2 | Accepting creates the `Judge`, or links the one with the same email. Rejecting deletes it | Before `InEvaluation` it has no history: a seat blocks the rejection |
| R-170-3 | `IJudgeEngagement` and `judging.table-judges-changed` go away. A new query, `IJudgeSeats`, says at which tables a judge sits | The flag no longer depends on seats. The query is like `ICompetitionFinalizationGuard`: it asks and creates no cycle of events |
| R-170-4 | The table handlers read their judges with a shared row lock before saving; rejecting locks the same row and then looks at the seats | A judge being seated and rejected at the same time cannot end up seated and rejected |
| R-170-5 | Applying, deciding and changing the state lock the competition's row | One order for the races of the spec |
| R-170-6 | The flag is recalculated in the same transaction on accept, reject, the old registration, both imports and the email correction | It is right at once (SC-082), without messages |
| R-170-7 | The migration recalculates the flags of `Draft` and `Active` competitions only | Started and finished ones keep their results |
| R-170-8 | The caller is matched by Keycloak subject. Only old judges without an account id are still matched by email, with `email_verified`, and stored on first visit as today | The old flow needs it to know that a judge is active. #179 removes it |
| R-170-9 | An application whose verified email belongs to an old judge of the competition is born accepted | Spec, Assumptions |
| R-170-10 | Decision email as a background message with the decision's date; an older message does nothing | Same pattern as the invitations (ADR-0047) |
| R-170-11 | The judge form loads its data from one `GET`; there is no separate profile update | The form is the only place that edits it |

## Approach

**API** (Organization): `Domain/{JudgeProfile,JudgeApplication}`; new area `JudgeApplications/` with `GetForm`, `Submit`, `ListMine`, `Withdraw`, `List`, `Decide`, and its email consumer in `Jobs/`; `BosFlagRecalculator` without engagement; `JudgeDirectory` and `JudgeResolver` by subject; `GET /judges` also returns judges without an invitation. `ICurrentUser` gains `EmailVerified`. Judging: `IJudgeSeats`, the lock in the table handlers, and the removals of R-170-3.

**PWA**: `features/registration/judge-application` replaces the provisional judge page; `features/judge-applications` ("Mis solicitudes") at `/judge/applications`, linked from "Mis mesas"; the applications review on top of the wizard's judges step, with the old roster upload below it. Screens that show the invitation status accept its absence.

**ADR-0054**: applications as the source of accepted judges, and the new Best of Show rule.

## Changes to existing E2E files (need the user's approval)

| File | Change | Reason |
|---|---|---|
| `us49-signup-roles.spec.ts` | The judge page shows the form instead of "El formulario estará disponible pronto" | FR-202 amended. The beer page keeps the text until #120 |
| `a11y/routes.a11y.spec.ts` | Add `/judge/applications` | New page |

New file: `us54-judge-applications.spec.ts`.

## Risks

- **An unverified email that matches an old judge** is not linked by itself; accepting it is the organizer's decision, and the email is visible.
- **Messages of the removed event** still queued at deployment stay unread in their old queue, because its whole endpoint is gone. Harmless: the migration recalculates the flags.
- **#172** (the mark does not show until reload) mostly disappears, because the mark exists before seating. To be checked at the end, without closing it here.
