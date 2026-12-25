# Tasks: Payments building block

**Input**: [spec.md](spec.md), [plan.md](plan.md). Tests come first and must fail before the code. Owners: BE backend-, IN infra-engineer, DK docs-keeper.

## Phase 1: User Story 52 - The block (P1)

- [X] T001 (BE) Projects `src/BuildingBlocks/BuildingBlocks.Payments/` and `tests/BuildingBlocks/BuildingBlocks.Payments.Tests/` in the solution; `Stripe.net` in `Directory.Packages.props`
- [X] T002 [US52] (BE) Failing tests: the six operations through a stub HTTP handler (connected-account header, repeat-safe key, amounts, expiry, fee), both error kinds, timeout
- [X] T003 [US52] (BE) Failing tests of the webhook: valid, wrong, missing and old signature, altered body, unknown type, other API version
- [X] T004 [US52] (BE) Failing tests of the start rules (no keys, one key, live or test key in the wrong place, simulated in production) and of the logs without secrets or bodies
- [X] T005 [US52] (BE) Interface, records, options, Stripe gateway and disabled gateway
- [X] T006 [US52] (BE) Simulated gateway, with tests that run the same operations and sign a webhook

## Phase 2: User Story 53 - Secrets (P2)

- [X] T007 [P] [US53] (IN) Failing `terraform test` cases in `infra/{azure,aws}`: both, none, only one, readable only by the API
- [X] T008 [US53] (IN) Variables, secrets and roles in both clouds; `deploy-{azure,aws}.yml`
- [X] T009 [US53] (BE) `Program.cs`, `BirraPointSecrets.cs` and the optional parameters of the AppHost

## Phase 3: Polish

- [X] T010 (DK) `quickstart.md` (Stripe CLI), `Docs/deployment/{azure,aws}.md`, `Docs/arquitectura_viva.md`, `CLAUDE.md` (list of blocks, with the user's approval)
- [ ] T011 Gates: build, format, block tests, unit tests (architecture), `terraform fmt`, `validate` and `test`, one full integration run in CI

## Dependencies

T001 → T002 to T004 → T005 → T006 → T009. T007 → T008, in parallel with Phase 1.

## Coverage

| Requirement | Tasks |
|---|---|
| FR-206, FR-207 | T002, T005 |
| FR-208 | T003, T005 |
| FR-209 | T001, T011 |
| FR-210 | T004, T006 |
| FR-211 | T004 |
| FR-212 | T004, T007 to T009 |
| FR-213 | T010 |
