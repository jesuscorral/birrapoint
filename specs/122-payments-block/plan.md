# Implementation Plan: Payments building block

**Branch**: `feature/122-payments-block` | **Date**: 2026-12-25 | **Spec**: [spec.md](./spec.md)

## Summary

New `BuildingBlocks.Payments` with one gateway interface, a Stripe implementation, a simulated one and a disabled one. Both secrets follow the path `Smtp--Password` already uses. Nothing in the product calls it yet. Rules: [ADR-0052](../../Docs/adrs/0052-entry-payment-states-and-webhook-idempotency.md); provider findings: [the spike](../116-registration-governance/research.md) (R-3, R-4).

## Technical Context

**Stack**: C# 14 / .NET 10, Terraform. **Storage**: none. **Contracts**: no endpoint; [`quickstart.md`](../001-birrapoint-mvp/quickstart.md) gains the local webhook steps.

**New dependency**: `Stripe.net` 53.3.0, already approved by the constitution (v1.8.0). It brings signature verification, idempotency keys and the connected-account header, which would otherwise be written by hand.

## Constitution Check

| Gate | Status |
|---|---|
| Security (VII) | Pass: secrets only from the store or local parameters; signature checked before parsing; nothing sensitive logged. |
| Dependencies (V) | Pass: one, approved and isolated in the block. |
| Contract-first / TDD | Pass: no endpoint; tests first. |
| Anonymity, accessibility, performance | Not affected. |

## Decisions

| # | Decision | Reason |
|---|---|---|
| R-122-1 | `IPaymentGateway`: create account, create onboarding link, read account status, create checkout, expire checkout, read webhook. Own records only; no Stripe type is public | The callers and their tests do not depend on the SDK |
| R-122-2 | Settings `Payments:Provider` (`Stripe` by default, or `Simulated`), `Stripe:SecretKey`, `Stripe:WebhookSecret` | Same naming as the other blocks. The `STRIPE_*` names of the issue become `Stripe__*` in the environment and `Stripe--*` in the stores |
| R-122-3 | No keys: a disabled gateway whose calls fail with "payments not configured". One key without the other: the start fails | FR-212 |
| R-122-4 | The host tells the block whether it runs in production. There, `Simulated` and test keys are refused; elsewhere, live keys are | Edge case of the spec. The block stays unaware of BirraPoint |
| R-122-5 | The simulated gateway lives in the block, not in the tests | The E2E of the paid flow needs it inside the running API |
| R-122-6 | Two error kinds: provider unavailable (network, timeout, 5xx, rate limit) and request rejected. Timeout of 10 s and 2 retries, which the SDK makes safe with the idempotency key | The caller decides whether a retry makes sense |
| R-122-7 | A webhook is verified over the raw text with a tolerance of 5 minutes, and without requiring the SDK's API version | A version change in the Stripe account must not stop confirmations. The fields read are few and covered by tests |
| R-122-8 | Account creation takes options, with no default type | #123 decides it |
| R-122-9 | The simulated gateway signs its webhooks with the same scheme | The tests go through the real verification |

## Approach

- `src/BuildingBlocks/BuildingBlocks.Payments/`: interface, records, options and `AddPayments` public; the three gateways internal. Tests in `tests/BuildingBlocks/BuildingBlocks.Payments.Tests/`, with a stub HTTP handler for Stripe.
- `BirraPoint.Host`: registration in `Program.cs`; two optional secrets in `BirraPointSecrets.cs`.
- `AppHost`: two optional secret parameters. Without them the stack starts as today.
- Terraform, both clouds: `stripe_secret_key` and `stripe_webhook_secret`, sensitive and empty by default, stored only when set and readable only by the API. A validation refuses one without the other. The deploy workflows pass them.

## Test strategy

Unit tests offline for each operation, error kind, signature case and start rule, and one that captures the logs. `terraform test` for with, without and only one. No E2E: nothing visible changes.

## Risks

- **Not verified against the real Stripe** until a person creates the test account. The stub proves the request sent, not that Stripe accepts it.
- **Test keys in the production environment are refused**, so a public demo with test payments needs its own environment.
