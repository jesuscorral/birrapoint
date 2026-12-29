# Implementation Plan: Remove the .xlsx beer entry import

**Branch**: `feature/180-remove-beer-import` | **Date**: 2026-12-29 | **Spec**: [spec.md](./spec.md)

## Summary

The import goes away end to end. A brewer's registration becomes the only source of an entry, so a participant always has an account and nothing links one by email. Step 4 of the wizard becomes the public link to share plus the read-only list of registered beers.

## Technical Context

**Stack**: C# 14 / .NET 10, Angular 20. No new dependency; ClosedXML is removed. **Storage**: one migration in Organization, `RemoveBeerImport`. No other context changes.

**Contracts**, amended before the code (T001): [`rest-api.md`](../001-birrapoint-mvp/contracts/rest-api.md) (§Beer Entry Import removed, error list), [`signalr-hub.md`](../001-birrapoint-mvp/contracts/signalr-hub.md) and [`integration-events.md`](../001-birrapoint-mvp/contracts/integration-events.md) (R-180-4), [`data-model.md`](../001-birrapoint-mvp/data-model.md), [`quickstart.md`](../001-birrapoint-mvp/quickstart.md) (scenario 3 retired, new 77); `import-file.md` deleted.

## Constitution Check

| Gate | Status |
|---|---|
| Stack (V, pinned) | Pass: a library leaves; the constitution does not name it. Its follow-up note about temporary passwords and imports (line 19) has no pending work after this, so it is removed if the owner approves. |
| Contract-first / TDD | Pass. What is removed is checked by the closed lists (endpoints, errors, tables), changed first. |
| Anonymity (BR-01) | Pass: no judge payload changes. The list is organizer-only and uses the existing `GET /competitions/{id}/entries`. |
| Accessibility (VIII) | Pass: axe on the beers step. |
| Simplicity (V) | Pass: no replacement layer. |
| Breaking contract changes | Approved in the spec: not in production, no other client. |

## Decisions

| # | Decision | Reason |
|---|---|---|
| R-180-1 | `Participant.KeycloakUserId` becomes required. `Entries/Register` and `Entries/GetForm` stop looking for a participant by email. An address held by another account's participant is still refused with `409 email-not-verified` | FR-335. The address stays unique per competition: result emails go to it |
| R-180-2 | The migration first raises an error if a participant without an account exists, and says to reset the database. Then it drops `ImportRows` and `ImportBatches`, all in one transaction | FR-336, same as R-179-2 |
| R-180-3 | Imported beers already linked to an account stay. `BeerEntry.BeerName`, `SubmissionId` and `CompetitionCategoryId` stay nullable; only their notes change | They belong to an account, so they meet FR-335. Making the columns required would add a second reason to stop |
| R-180-4 | The alert "a seated judge now owns a beer of their table" is removed whole: `ParticipantOwnershipChanged`, `JudgeOwnershipChanged` with its two consumers, `JudgeConflictDetected` and its two banners in the PWA | It can no longer happen. Owners are compared by account, a participant's account never changes, collaborators cannot be edited while the beer is seated, and a new beer starts unseated. The check when a table is assembled stays, and is what protects the rule (FR-017) |
| R-180-5 | `BuildingBlocks.Spreadsheet`, its tests and ClosedXML are removed | The block only reads. #132 needs to write, and will choose with its own plan |
| R-180-6 | The step uses the existing `GET /competitions/{id}/entries`, which already returns only registered beers and carries every field | No API change |
| R-180-7 | The link with its copy button leaves `judges-step` for a shared component of the wizard, used by both steps | Same behaviour in two places |
| R-180-8 | nginx loses the 20 MB body limit it had for the files; its default of 1 MB is far above the largest form | A setting of the import |
| R-180-9 | Old migrations are not touched | They are history |

## Approach

**API** (Organization): delete `Import/`, `Domain/BeerImport*`, their configurations and the errors `invalid-import-file` and `unresolved-import-rows`. Simplify `Participant`, `Entries/{Register,GetForm}`, `Integration/ConflictOfInterestChecker`. Migration.

**Contracts, Judging, Common, block**: R-180-4 and R-180-5, with the solution, `Directory.Packages.props`, the Dockerfile and the CI step of the block.

**PWA**: new `steps/beers-step.component.ts` and `steps/share-link.component.ts`; the stepper says "Cervezas"; `beer-import-step`, `features/entry-import` (style picker), `beer-import-api` and `bp-file-dropzone` are deleted; the conflict banners leave the monitor and the tables screen.

**Infra**: comments that mention the files, and the nginx limit. No cloud resource changes.

**Who**: the main session implements everything; `docs-keeper` the docs, with a new ADR that supersedes ADR-0011 and ADR-0032; `senior-code-reviewer` the review.

## Test strategy

- **First, failing**: closed lists of endpoints, errors and tables; the migration (stops with a participant without an account and leaves everything; passes without one); a second account with the same address is refused and never linked; Jest tests of the beers step.
- **Deleted** with their feature: the import slices, the workbook parser, the block, linking an imported participant, and the ownership event.
- **Moved**: the generic checks that used the import or the ownership event as their example (repeated delivery, outbox and restart, shared transaction, Best of Show mark for a new beer) use a registration or another event.
- **Test seeding**: participants get an account in the shared helpers.
- **Full integration suite** once before the PR, plus E2E smoke and the changed specs, on a separate local database.

## Changes to existing E2E files (they need your permission)

| File | Change |
|---|---|
| `us3-import.spec.ts`, `us3-import-scale.spec.ts`, `fixtures/entries-with-errors.xlsx`, `fixtures/tables-assignment.xlsx` | Deleted |
| `us5`, `us6`, `us7`, `us8`, `us9`, `us10`, `us11`, `us12`, `us45`, `us54` | Only the setup: brewers register the beers from the public page once the competition is published. In `us5` and `us54` the judge with a conflict registers their own beer. Names and addresses that came from the file come from the accounts. No assertion about the behaviour under test changes |
| `a11y/routes.a11y.spec.ts` | Same setup; the scans of the import screens become scans of the beers step in a draft and published |
| `support/*` | New helper to register beers; `importEntries` deleted; the helpers that read blind codes use the new list; name of step 4 |
| New `us77-beers-step.spec.ts` | Scenario 77, with axe. It joins the `@smoke` set in place of `us3-import` |

## Risks

- **Longer E2E**: each brewer registers through the real page. One brewer registers all the beers wherever the test does not need several owners.
- **Large diff**, mostly deletions: the PR says which files to read.
- **Your local database** has to be reset once, as with #179.
