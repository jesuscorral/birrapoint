# 0055 - An accepted application is the only source of a judge

**Status:** Accepted (supersedes [ADR-0029](0029-notify-judges-rate-limit-and-duplicate-guard.md); amends [ADR-0026](0026-production-keycloak-hardening.md), [ADR-0032](0032-unified-import-feature.md), [ADR-0037](0037-building-blocks-phase-2.md), [ADR-0047](0047-background-work-on-masstransit.md) and [ADR-0054](0054-judge-applications-as-source-of-accepted-judges.md)). Amended by [ADR-0056](0056-registration-as-only-source-of-beers.md): only collaborators are compared by email; [ADR-0058](0058-erasing-personal-data-on-request.md) adds role removal and account deletion to the Keycloak Admin client
**Date:** 2026-12-29

## Context

Judges apply from the public page (ADR-0054). The older paths (email list, `.xlsx` roster) still created accounts for third parties with temporary passwords, sent invitations, and left judges with no account that had to be recognised by email.

## Decision

1. **Accepting an application is the only way to create a judge.** Email registration, roster import, email correction, invitations and their messages, events, tables and rate limit are removed.
2. **The API creates no accounts and sets no passwords or emails.** `IKeycloakAdminClient` only has `GrantRealmRoleAsync`.
3. **A judge always has an account** (`Judge.KeycloakUserId` is required) and is recognised only by it, never by email. Conflict of interest still compares emails where a beer or a collaborator has no account.
4. **The upgrade stops instead of deleting data.** Migration `RemoveJudgeProvisioning` raises, with a hint to reset the database, if a judge without an account exists. The application is not in production, so nothing is backfilled.
5. **The organizer shares the public link** of the competition from the judges step.

## Consequences

- No third-party accounts, temporary passwords or email-based identity; less code and fewer tables.
- Every judge must sign up and apply. To add one after registration closes, the organizer extends the registration end date, which reopens beer registration too.
- A database with judges that never signed in must be reset.
- The API keeps its Keycloak service account only to grant roles.
- The queues of the removed messages stay in an existing transport database without a consumer. Dropping them in a migration would depend on MassTransit's internal schema.

## Alternatives considered

- **Keeping the organizer paths beside applications:** two identity rules and two sets of failure modes.
- **Deleting account-less judges in the migration:** silent data loss, including their seats.
