# 0050 - Judge applications and brewer registration live in the Organization module

**Status:** Accepted
**Date:** 2026-12-22

## Context

Judge applications, brewer registration, account profiles and the public listing need a home. The options are the existing Organization module or a new Registration module. Modules cannot reference each other, and a write across modules goes through an integration event, which is eventually consistent (ADR-0044, ADR-0045).

## Decision

They go in **Organization**, as new areas next to `Competitions` and `Judges`:

| Area | Holds |
|---|---|
| `PublicCompetitions` | anonymous listing and detail |
| `Accounts` | role grant (ADR-0049), judge and brewer profiles (ADR-0051) |
| `JudgeApplications` | apply, withdraw, accept, reject |
| `Entries` | brewer registration, "Mis cervezas", organizer list |

The reasons are the rules that must hold inside one transaction:

- An entry checks the competition state, the registration window, the category's allowed styles and the entry limit under a lock.
- An application checks the state and the window.
- The Best of Show flag needs the accepted judges and the owners of the entries.

All of that data already belongs to Organization. Payments stay outside: Stripe is behind `BuildingBlocks.Payments`, which knows nothing about BirraPoint.

## Consequences

- No distributed consistency for the entry limit, and no new schema or `DbContext`.
- The Judging to Organization callback (`IJudgeEngagement`) can be removed, because the Best of Show rule no longer depends on table seats.
- Organization becomes the largest module. Removing both imports, the invitations and their jobs takes out a good part of it.
- **When to revisit:** if registration needs its own release rhythm or scale, or if another module has to write entries.

## Alternatives considered

- **A Registration module** that owns applications and entries: it would need Organization's competition state, categories and limit on every write, either through synchronous calls outside its transaction or through a replicated copy that can oversell.
