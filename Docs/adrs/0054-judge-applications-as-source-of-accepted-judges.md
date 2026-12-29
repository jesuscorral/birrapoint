# 0054 - Judge applications are the source of accepted judges

**Status:** Accepted (refines [ADR-0051](0051-account-profiles-and-competition-copies.md)); amended by [ADR-0055](0055-applications-as-only-source-of-judges.md) (see below). The competition row lock no longer orders beer imports ([ADR-0056](0056-registration-as-only-source-of-beers.md))
**Date:** 2026-12-25

## Context

Judges now apply from the public page and the organizer accepts or rejects them (FR-215 to FR-228). Until #179, organizers can also still add judges by email or roster. The table board, the conflict check and the workspace all read `Judge`. The Best of Show flag depended on table seats, so Organization asked Judging (`IJudgeEngagement`) and Judging published `judging.table-judges-changed`.

## Decision

1. **`JudgeApplication` is separate from `Judge`**, and a `Judge` row means an accepted judge. Accepting creates the row, or links the one with the same account, or else the one with the same email and no account; an address used by a judge of another account is refused with `409`. Rejecting deletes it. Queries over judges need no status filter.
2. **Best of Show depends on being an accepted judge, not on a seat** (FR-226). Organization recalculates the flag in the transaction that changes the judges or the entries. `IJudgeEngagement`, `judging.table-judges-changed` and its consumer are removed.
3. **A seated judge cannot be rejected.** Judging answers `IJudgeSeats` (at which tables a judge sits). Rejecting locks the judge's rows `FOR UPDATE` and then asks. Saving a table locks them `FOR SHARE` (`IJudgeDirectory.LockCompetitionJudgesAsync`) before writing seats. One of the two waits, so a rejected judge never stays seated.
4. **Asking synchronously makes no event cycle.** `IJudgeSeats` is a read-only, consumer-owned port, like `ICompetitionFinalizationGuard`: neither module reacts to the other.
5. **The competition row lock** orders applications, withdrawals, decisions, state changes, judge registration and imports.
6. **A judge is matched by account** (Keycloak `sub`). Email is used only for organizer-added judges that have no account yet, and only when the token says `email_verified`.

## Consequences

- A forgotten filter cannot let a rejected applicant in.
- The flag is right at once and exists before any table does. Started and finished competitions keep their flags.
- Table saves in Judging now hold a lock on Organization rows through a contract, inside the shared connection and transaction. A module split would need another mechanism.
- Rejecting also deletes an organizer-added judge with the same email and no account, even if the application was still pending and its email is unverified. A seat still blocks it.
- An organizer's decision links by email only a record without an account, without requiring verification; the organizer sees the address. An address used by a judge of another account is refused with `409`.
- An address with a pending or rejected application is skipped when the organizer adds it by email or roster (`has-application`), so there is a single place to decide. A withdrawn application does not count.
- The email path lasts only as long as organizer-added judges. #179 removes it.
- Judge data is copied to the profile, the application and the `Judge` row. An erasure flow must cover all three (#193).

## Alternatives considered

- **A status on `Judge`**: every judge query would have to filter it.
- **Keeping the flag tied to seats**: the organizer would not see it until seating, and it needs the callback and the event.
- **A seats copy in Organization, fed by events**: eventually consistent, so a judge could be rejected while being seated.

## Amendment (2026-12-29): applications are the only source

[ADR-0055](0055-applications-as-only-source-of-judges.md) removes the organizer's email and roster paths:

- Decision 1: accepting creates the judge or reuses the one of the same account. It no longer links by email. An address used by a judge of another account is still refused.
- Decision 5: the lock no longer orders judge registration or roster imports.
- Decision 6: a judge is matched by account only. Every judge has one.
- Consequences about organizer-added judges (deletion by email on rejection, linking by email, `has-application`) no longer apply.
