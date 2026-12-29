# 0051 - Account profiles with a copy per competition

**Status:** Accepted; refined by [ADR-0054](0054-judge-applications-as-source-of-accepted-judges.md): a judge's values are copied to a `JudgeApplication`, and to `Judge` only on acceptance. No participant is linked by email any more ([ADR-0056](0056-registration-as-only-source-of-beers.md))
**Date:** 2026-12-22

## Context

Judges and brewers come back in later competitions and should not type their data again. Today `Judge` and `Participant` exist only inside one competition and are matched by email. A later change to a profile must not alter a past competition or its published results.

## Decision

1. **`JudgeProfile` and `BrewerProfile`**, one row per account, keyed by the Keycloak user id (unique). They pre-fill the forms.
   - Judge: BJCP rank, BJCP ID, preferred category, preferences, allergies.
   - Brewer: full name, ACCE member number, date of birth, phone.
2. **Each application or registration copies the values** into the competition's `Judge` or `Participant` row, which gains `KeycloakUserId`, unique per competition. Submitting a form updates the profile and that competition's copy, and no other copy.
3. **Identity is the Keycloak user id.** Conflict of interest and Best of Show compare accounts wherever both sides have one. Collaborators have no account and keep matching by email.
4. **Name and email come from the account** and are not edited on these forms.

Refinements from brewer registration:

- The full name of a brewer is asked on the form and kept on the profile (FR-236); only the email comes from the account.
- A participant imported with the account's email is linked to it only if the email is verified, and a linked participant is never linked to another account.

Refinements from judge allergies:

- They are a closed list (the 14 allergens of Regulation (EU) 1169/2011) plus a short text, stored only with explicit, versioned consent.
- Accepting an application copies them to `Judge` also when empty, unlike the other fields, so a cleared answer does not come back.
- Declaring and correcting them leaves no audit entry, which would keep health data or reveal that it exists.

## Consequences

- Past competitions keep what was declared at the time.
- Correcting a mistake in an open competition means editing it there. The profile alone does not propagate.
- Personal data exists in several places. An erasure request must cover the profile and every copy. There is no erasure flow yet, and it needs its own issue before production.
- Allergies are health data (GDPR art. 9): organizer-only, never logged, never emailed, and never in another judge's payload.

## Alternatives considered

- **Only the profile, referenced from each competition**: editing it would rewrite closed competitions.
- **Only copies, pre-filled from the latest one**: "latest" is ambiguous with two open competitions, and there would be no place to manage the data.
