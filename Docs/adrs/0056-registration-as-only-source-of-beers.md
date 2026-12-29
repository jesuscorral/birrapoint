# 0056 - A brewer's registration is the only source of a beer

**Status:** Accepted; ClosedXML returns, to write only, in [ADR-0057](0057-closedxml-to-write-the-entries-file.md) (supersedes [ADR-0011](0011-fold-entry-import-into-wizard-step-4-with-acce-format.md) and [ADR-0032](0032-unified-import-feature.md); amends [ADR-0017](0017-same-origin-nginx-proxy-and-runtime-config-json.md), [ADR-0037](0037-building-blocks-phase-2.md), [ADR-0038](0038-per-module-domain-errors.md), [ADR-0045](0045-masstransit-for-integration-events.md), [ADR-0051](0051-account-profiles-and-competition-copies.md), [ADR-0054](0054-judge-applications-as-source-of-accepted-judges.md) and [ADR-0055](0055-applications-as-only-source-of-judges.md))
**Date:** 2026-12-29

## Context

Brewers register their own beers from the public page. The organizer's `.xlsx` import stayed beside it as a second path with its own validation. It created participants without an account, ignored the entry limit and the price, and could overwrite what a brewer had registered. Those participants had to be linked to accounts by email, and a judge could turn out to own a beer already on their table.

## Decision

1. **Registration is the only way to create an entry.** The import, its staging tables, errors and screens are removed, with `BuildingBlocks.Spreadsheet` and ClosedXML.
2. **Every participant has an account** and is found only by it, never by email. Conflict of interest and Best of Show compare a judge with a participant by account, and only with collaborators by email.
3. **The ownership event and the conflict alert are removed** (`JudgeOwnershipChanged`, `JudgeConflictDetected`). A seated judge can no longer become the owner of a beer on their table, so the check when a table is created or updated is what protects the rule.
4. **The upgrade stops instead of deleting data.** Migration `RemoveBeerImport` raises, with a hint to reset the database, if a participant without an account exists. Pending import rows are dropped.
5. **Kept from ADR-0011:** `EntryInstructions` is the one entrant-written field judges see (FR-019).

## Consequences

- One set of validation rules; no unconfirmed data and no identity based on email. Less code, one dependency fewer.
- The organizer cannot add a beer by hand. A late beer needs a later registration end date, which reopens judge applications too.
- A database with imported participants that have no account must be reset.
- Beers imported earlier and already linked to an account stay, so beer name and category remain nullable in the database.
- The application can no longer read `.xlsx` files. The organizer's export planned in issue #132 will choose its own library.

## Alternatives considered

- **Keeping the import for late or offline entries:** keeps the second path and account-less participants.
- **Keeping the spreadsheet block for the export:** it only reads; an unused block and dependency would remain.
- **Keeping the conflict alert:** no remaining action can trigger it.
