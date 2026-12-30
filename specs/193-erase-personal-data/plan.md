# Implementation Plan: Erase a judge's or brewer's personal data on request

**Branch**: `feature/193-erase-personal-data` | **Date**: 2026-12-30 | **Spec**: [spec.md](./spec.md)

## Summary

Two operations on the caller's own account: a preview of what an erasure does, and the erasure. One database transaction withdraws the person from competitions that have not reached the evaluation, replaces what identifies them in the others and removes the stored results that name them. Background messages then close the Keycloak account and make those results again.

## Technical Context

**Stack**: C# 14 / .NET 10, Angular 20. No new dependency. **Storage**: one new table, `organization.AccountErasures`; additive migration, no reset of the database.

**Contracts**, amended before the code: [`rest-api.md`](../001-birrapoint-mvp/contracts/rest-api.md) (§Accounts, error catalog), [`data-model.md`](../001-birrapoint-mvp/data-model.md), [`integration-events.md`](../001-birrapoint-mvp/contracts/integration-events.md) (background messages), [`quickstart.md`](../001-birrapoint-mvp/quickstart.md) (scenario 81).

## Constitution Check

| Gate | Status |
|---|---|
| Stack (pinned) | Pass: nothing new |
| Contract-first / TDD | Pass |
| Anonymity (BR-01) | Pass: judge payloads only change a judge's own name to "Juez anónimo" |
| State machine, immutability | Pass: evaluations, tables in evaluation and states are not touched |
| Audit log | Exception, recorded in ADR-0058: the actor of earlier records is replaced. No record is deleted and no action changes |
| Security (VII) | Pass: only one's own account; Keycloak service account keeps its permissions (`manage-users`, `view-users`) |
| Modules (ADR-0043, ADR-0045) | Pass: ports in `BirraPoint.Contracts` inside the shared transaction |
| Accessibility (VIII) | Pass: labelled word field, errors announced, axe |

## Decisions

| # | Decision | Reason |
|---|---|---|
| R-193-1 | `GET /me/erasure` (preview) and `POST /me/erasure` (`{ confirmation: "BORRAR" }` → `204`), for JUDGE or BREWER. New errors `erasure-blocked` (with `competitions`) and `account-erased`, both `409` | The page shows the consequences before asking (FR-347). The server checks everything again |
| R-193-2 | Rows stay, anonymized in place. The account id becomes `erased:{random}` and the email `{random}@erased.invalid`, different in each competition; the name becomes "Juez anónimo" or "Participante eliminado" | Scores, seats and payments point to those rows. It keeps the unique indexes and needs no nullable columns. A different id per competition does not link one with another |
| R-193-3 | Every response that shows an email gives an empty one for an erased person, and every email consumer skips them | The placeholder must never be shown or written to |
| R-193-4 | In a competition that has not reached the evaluation the `Judge` row is deleted, as when rejecting, and the application stays anonymous and withdrawn. Beers are withdrawn | Same result as the existing actions, so counts, places and Best of Show already work |
| R-193-5 | New port `ISeatRelease` (Judging implements): takes the judge and the beers off tables that are not in evaluation | Judging owns the seats. Today a seated judge or beer blocks the change; here the person must be able to leave |
| R-193-6 | New port `IStoredResults` (Publication implements): says which finished competitions are still producing or sending this person's results, and removes the sheets and the archive with their name and their email deliveries. It then publishes the message that makes the results again | In the same transaction, so the old name is not offered for a moment (FR-359). A failed delivery does not block |
| R-193-7 | New message `publication.rebuild-results`: makes the missing sheets and the archive under the pipeline lock; never emails | `refresh-results` works on one entry that already has a sheet |
| R-193-8 | `AccountErasures` keeps the account id until Keycloak is done and one hour more, then clears it. While it is there, the operations that create data for an account refuse it (`account-erased`) | A token stays valid for minutes after the account is deleted (FR-353). It is a check in four handlers, not in every request |
| R-193-9 | New message `organization.close-erased-account` with the erasure id only. It deletes the account, or removes the two roles of an organizer's. If Keycloak fails, it publishes itself again after 5 minutes | The bus gives up after 5 attempts and FR-353 asks to go on. Same pattern as `expire-entry-payment` |
| R-193-10 | The account is an organizer's when the token has the role or an `Organizers` row exists for it | A role given after the token was issued must not end with competitions without an owner |
| R-193-11 | Payment pages are closed before the transaction, with the code of "cancel payment" moved to a shared class | Nobody waits for Stripe while holding locks. If the erasure is refused at the last moment, the closed page expires as usual |
| R-193-12 | Order of locks: competitions by id, then judge profile, then brewer profile | Same order as applying and registering, so there are no deadlocks, and a form sent at the same time is erased or refused |
| R-193-13 | The audit block gains `ReplaceActorAsync`. When the account stays, its records keep the id | FR-360. The organizer's own actions still need an author |
| R-193-14 | The browser clears drafts, outbox and the chosen role, and signs out to a public page `/cuenta-borrada` | Edge case of the device |

## Approach

**Organization**: `Domain/AccountErasure.cs`, `Domain/ErasedIdentity.cs` (names, ids, detection) and `Erase` methods on `Judge`, `JudgeApplication`, `Participant` and `BeerEntry`; slices `Accounts/PreviewErasure` and `Accounts/EraseData`; `Accounts/Shared/` (what blocks and what is withdrawn, guard of erased accounts); `Accounts/Jobs/CloseErasedAccount*`; `EntryPayments/Shared/PaymentCanceller.cs` taken from `Cancel`; the guard in `Submit`, `Register`, `GrantRole` and `OrganizerResolver`; the four email consumers; projections with an email; texts and versions of privacy and allergies.
**Judging**: `Integration/SeatRelease.cs`. **Publication**: `Integration/StoredResults.cs`, `Dispatch/Jobs/RebuildResults*`, event on `ResultsPipeline`.
**Building blocks**: `Keycloak.Admin` (`DeleteUserAsync`, `RemoveRealmRolesAsync`), `Audit` (`ReplaceActorAsync`).
**PWA**: section "Borrar mis datos" in `settings`, as its own component; page `/cuenta-borrada`; API service; texts.

**Who**: the main session implements everything (backend and screen depend on each other); `docs-keeper` the docs with ADR-0058 (erasure and the exception of the audit log); `senior-code-reviewer` the review.

## Test strategy

- **Integration, first and failing**:
  - A person who is a judge, brewer and collaborator over several competitions is erased, and then every column of every table is searched for their values (SC-122). The search first proves that it finds them before the erasure.
  - Scores and means before and after (SC-123); withdrawal, seats, places, Best of Show and payment before the evaluation; refusal in evaluation and while sending, with a snapshot of the database that does not change (SC-126).
  - Sheets and archive made again without the name and without email; account closed, and tried again when Keycloak fails; old token refused; organizer's account kept; access.
- **Unit**: Keycloak client, audit block, endpoint list, architecture tests.
- **Jest**: preview, blocked, word, warnings, failure, cleanup of the device.
- **E2E**: new `us81-erase-data.spec.ts` against the real Keycloak: a brewer in an open competition erases their data and can no longer sign in; a judge in evaluation is refused; axe and keyboard.
- **SC-125** is measured once with 100 beers. `migration-safety` on the migration. One full integration run and `e2e:smoke` before the PR.

## Changes to existing E2E files

None.

## Risks

- **It cannot be undone.** The order of the steps is chosen so that a failure leaves everything or nothing in our database, and only then is the account closed.
- **A new place with personal data would escape.** The search over every table fails if a test person's value is left, but only for data that the test fills in. The living doc gets the list of places.
- **What must be kept by law** (payments) needs a legal review before production.
