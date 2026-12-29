# Implementation Plan: Remove judge provisioning by the organizer

**Branch**: `feature/179-remove-judge-provisioning` | **Date**: 2026-12-29 | **Spec**: [spec.md](./spec.md)

## Summary

Everything that let an organizer create judges goes away, end to end. An accepted application becomes the only source of a judge, so a judge always has an account and the matching by email disappears. The judges step of the wizard keeps the applications and gains the public link to share.

## Technical Context

**Stack**: C# 14 / .NET 10, Angular 20. No new dependency (the copy button uses `navigator.clipboard`, as the dashboard does). **Storage**: one migration in Organization, `RemoveJudgeProvisioning`. No other context changes.

**Contracts**, amended with this plan: [`rest-api.md`](../001-birrapoint-mvp/contracts/rest-api.md) §Judges and §Judge applications, [`integration-events.md`](../001-birrapoint-mvp/contracts/integration-events.md), [`data-model.md`](../001-birrapoint-mvp/data-model.md), [`quickstart.md`](../001-birrapoint-mvp/quickstart.md) scenario 75; `judge-import-file.md` deleted.

## Constitution Check

| Gate | Status |
|---|---|
| Security (VII) | Pass, improved: the API no longer creates accounts or passwords, and no judge is recognised by email. |
| Contract-first / TDD | Pass. A removal has few tests to see failing first: what is removed is checked by the closed lists (endpoints, messages, tables), changed first. |
| Anonymity (BR-01) | Pass: no judge payload changes. |
| Accessibility (VIII) | Pass: axe on the judges step. |
| Simplicity (V) | Pass: no replacement layer. |
| Breaking contract changes | Approved in the spec: not in production, no other client. |

## Decisions

| # | Decision | Reason |
|---|---|---|
| R-179-1 | `Judge.KeycloakUserId` becomes required and its unique index loses the filter. `JudgeResolver` and `JudgeIdentity` are deleted: `JudgeDirectory` reads by account and writes nothing | FR-328. Every branch about judges without an account exists only for the old path |
| R-179-2 | The migration first raises an error if a judge without an account exists, and says to reset the database. Then it drops `Invitations`, `JudgeImportRows` and `JudgeImportBatches`, all in one transaction | FR-329. Nothing changes if it stops |
| R-179-3 | `IJudgeDirectory.FindJudgeIdsAsync` loses `verifiedEmail`, also in the SignalR hub | FR-328 |
| R-179-4 | Applying never accepts by itself. Accepting still looks for a judge of the same account, because judges added the old way who signed in stay | Edge case of the spec |
| R-179-5 | An address used by a judge of another account is still refused with `409` | The address stays unique per competition: conflict of interest uses it with collaborators |
| R-179-6 | `JudgeEmailChanged` and its two sides are deleted. `JudgeOwnershipChanged` stays: brewer registrations publish it | It has no other publisher |
| R-179-7 | `IKeycloakAdminClient` keeps only `GrantRealmRoleAsync` | FR-327 |
| R-179-8 | The queues of the two removed messages stay in the transport of an existing database, without a consumer | A message left there has no effect. A reset removes them. Dropping queues from a migration would tie us to MassTransit's internal schema |
| R-179-9 | Old migrations and the start-up guard of the legacy jobs queue are not touched | They are history, and an older database still needs them |
| R-179-10 | The link is `{origin}/concursos/{slug}`, built in the PWA from the competition it already has | No API change |

## Approach

**API** (Organization): delete `Judges/{Register,Notify,ResendInvitation,UpdateEmail,Jobs,DomainEvents}`, the planner and `JudgeSkipDto`; `Import/{Upload,Get,Edit,Exclude,Consolidate}Judge*` with their DTOs and parser; `Domain/{Invitation*,JudgeImport*}`, their configurations and events; `Identity/Judge*`. Simplify `Judge`, `JudgeApplications/{Submit,Decide,Shared/ApplicantJudges}`, `Judges/List`, `JudgeDirectory`, the errors (`JudgeAlreadyActive`) and `OrganizationModule`. Migration.

**Contracts, Judging, Host, block**: `JudgeEmailChanged` and its consumer side; `CompetitionHub`; the `NotifyJudges` limit in `Policies`, `RateLimitingExtensions` and the AppHost; `BuildingBlocks.Keycloak.Admin`.

**PWA**: new `steps/judges-step.component.ts` (link, applications, step actions) in place of `judge-import-step`; the stepper says "Jueces"; `judge-management` with its route, `judge-import-api` and `judge-management-api` are deleted.

**Infra**: only comments and texts that mention invitations or the temporary password. No resource changes.

**Who**: the main session implements everything; `docs-keeper` the docs; `senior-code-reviewer` the review.

## Test strategy

- **First, failing**: closed lists of endpoints, tables, columns and messages; the migration (stops with a judge without an account and leaves everything; passes without one); a judge is not recognised by email (REST and hub); an application is never born accepted; Jest tests of the judges step.
- **Deleted** with their feature: tests of registering, notifying, resending, correcting the email, the roster import, invitations, provisioning and the `NotifyJudges` limit. The generic limit tests move to another policy if no other test covers them.
- **Test seeding**: judges get an account in the shared helpers.
- **Full integration suite** once before the PR, plus E2E smoke and the changed specs.

## Changes to existing E2E files (they need your permission)

| File | Change |
|---|---|
| `us4-judges.spec.ts`, `us14-judge-import.spec.ts`, `fixtures/judges-with-errors.xlsx` | Deleted |
| `us1-auth.spec.ts` | The test of the temporary password is deleted |
| `us5`, `us6`, `us7`, `us8`, `us9`, `us10`, `us11`, `us12`, `us45`, `us57`, `a11y/routes` | Only the setup: the competition is published first, the judges apply from the public page and the organizer accepts them. No assertion about the behaviour under test changes |
| `us54`, `us60` | Name of the wizard step. `us54` joins the `@smoke` set in place of `us14` |
| `support/*` | New helper to apply and accept; the helpers of invitations and temporary passwords are deleted; judges are created with a permanent password |
| New `us75-judges-step.spec.ts` | Scenario 75, with axe |

## Risks

- **Longer E2E**: each judge applies through the real page, some seconds more per journey. The timeouts of the longest ones may need to grow.
- **Large diff**, mostly deletions: the PR says which files to read.
- **Your local database** probably has judges without an account from earlier tests. The API will not start until it is reset from the Aspire dashboard (`db` → Reset database), which deletes its data.
