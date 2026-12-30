# 0058 - Erasing a person's data on request

**Status:** Accepted (amends [ADR-0035](0035-building-blocks-audit.md), [ADR-0037](0037-building-blocks-phase-2.md) and [ADR-0055](0055-applications-as-only-source-of-judges.md))
**Date:** 2026-12-30

## Context

A judge or a brewer can ask for their personal data to be erased (GDPR art. 17). The data is copied across competitions and modules. Scores, seats and payments point to the rows that hold it, and they also belong to other people: brewers need their scores, organizers their accounting. The audit log is otherwise never rewritten.

## Decision

1. **The person does it themselves**, from "Ajustes", with a typed word (`POST /me/erasure`). There is no administrator path.
2. **Anonymise what is shared, delete what is only theirs.** `Judge`, `JudgeApplication` and `Participant` rows stay, with a random `erased:` account id, a random `@erased.invalid` address (different in each row, so nothing links them) and a fixed name. Profiles, allergies, beer texts, collaborator emails and the payment page address are deleted. Payments keep amounts, dates, status and Stripe references.
3. **One transaction**, under competition locks and then the judge and brewer profile locks, the same order as applying and registering. Judge, beer and payment rows are locked too. Judging and Publication take part through ports (`ISeatRelease`, `IStoredResults`). Before the evaluation the person leaves the competition: the `Judge` row is deleted and beers are withdrawn.
4. **Refused**, with no change, while the person is an accepted judge or has a registered beer in a competition that is in evaluation, or finished with results still being produced or sent. Something that failed for good does not block.
5. **Result sheets and the archive that name an erased judge are removed in that transaction** and made again by `publication.rebuild-results`, without emailing anybody.
6. **The audit log is changed in one way only**: the actor of the person's earlier entries becomes `erased:{erasure id}`. No entry is deleted or reworded. An organizer's account keeps its id, because its actions need an author.
7. **The Keycloak account is closed afterwards** by `organization.close-erased-account`, which publishes itself again until Keycloak answers. An organizer's account only loses `JUDGE` and `BREWER`. The account id is kept in `AccountErasures` until one hour after closing, so that applying, registering beers and taking a role refuse tokens still valid, and is then forgotten.

## Consequences

- Scores, means and closings do not change, and no schema needed nullable identity columns.
- A new table or column with personal data must be added to `PersonEraser` (Publication data through `IStoredResults`). The whole-database test only finds the values it enters.
- The audit log is no longer strictly append-only, and after an erasure it cannot say which person did what.
- There is no undo. A failed transaction leaves everything; a success leaves only the account to close.
- While sheets are being made again, the archive answers `202`, and a result email retried in that window fails and is retried.
- The roles of the service account do not change, but the API now uses them to delete accounts and remove roles.
- Messaging error queues are tables of our own database and keep the text of the exception. SMTP servers repeat the rejected address in their answer, so `BuildingBlocks.EmailSender` throws `EmailRejectedException` with the status codes only. Messages that failed before this change can still have an address: they are deleted once (`Docs/deployment/azure.md`).
- The account is kept if Keycloak says it is an organizer's when it is about to be deleted, because the role can be newer than the token.
- What is out of reach or kept:
  - Backups and database branches keep the data until they expire or are deleted, and a restore brings it back. Repeating erasures is manual (`Docs/deployment/azure.md`).
  - Emails, sheets and files already sent or downloaded cannot be recalled.
  - The email provider and Stripe keep their own records.
  - Application, proxy and Keycloak logs and traces are not rewritten.
  - Judges' free-text comments stay: a judge who signed one is not detected.
  - What payment records may keep still needs a legal review.
