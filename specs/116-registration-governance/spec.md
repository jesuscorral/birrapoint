# Feature Specification: Registration governance

**Feature Branch**: `feature/116-registration-governance`

**Created**: 2026-12-22

**Status**: Approved by the user on 2026-12-23, with the changes to ADR-0052 on retries and withdrawals. Written unattended at the user's request.

**Input**: GitHub issue #116, first child of #178. The self-service registration model needs a third role, an anonymous public surface and a payment provider. The constitution allows none of them, so they are decided here before any code.

This is a decision document. It adds no user story and no `FR-`/`SC-` id: each child of #178 brings its own.

## Decisions approved

| # | Decision | Where |
|---|---|---|
| D-1 | Roles `ORGANIZER`, `JUDGE`, `BREWER`; granted in Keycloak through the Admin API after an explicit user action | Constitution VII, ADR-0049 |
| D-2 | One anonymous exception: the read-only listing and detail of published competitions, rate limited, without judge or entrant data | Constitution VII |
| D-3 | The Stripe webhook is anonymous too, authenticated by its signature | Constitution VII |
| D-4 | Stripe (Connect, direct charges, hosted Checkout) and `Stripe.net` enter the stack | Constitution, stack (Payments) |
| D-5 | Registration lives in the Organization module | ADR-0050 |
| D-6 | Profiles per account, with a copy per competition | ADR-0051 |
| D-7 | Entry payment states, 30-minute expiry, webhook as the only confirmation | ADR-0052 |
| D-8 | Amazon SES as the SMTP relay on both clouds | [research.md](research.md) R-2 |
| D-9 | Draft endpoints and error types | `rest-api.md`, "Planned" section |

## Differences from the issue

- The issue asks to remove the constitution line about judges provisioned with temporary passwords. The constitution has no such line; `CLAUDE.md` and the living docs do. They describe code that still exists, so #179 updates them.
- D-3 is not in the issue. Without it, #123 would break the deny-by-default rule.
- ADR-0052 adds an `Expired` state that the children's issues do not name.
- #124 asks for a retry that creates a new Checkout Session. ADR-0052 reuses the open one instead, so that a session never outlives the reservation.

## Pending, needs a human

- Stripe test-mode platform account with Connect enabled, and its keys.
- A sending domain and the SES production-access request.

## Acceptance

- The constitution is at v1.8.0 with its Sync Impact Report, and the four ADRs are accepted.
- The drafts in `rest-api.md` are marked as planned.
- No application code changes.
