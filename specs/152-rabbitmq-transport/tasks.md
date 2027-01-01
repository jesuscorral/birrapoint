# Tasks: RabbitMQ as the message broker

**Input**: [spec.md](spec.md), [plan.md](plan.md). Tests come first and must fail before the code. Owners: MS main session, IE infra-engineer or main session, DK docs-keeper.

## PR 1: code and local stack

### Phase 1: Base

- [X] T001 (MS) Constitution 1.10.0, `CLAUDE.md` stack and version (FR-408)
- [X] T002 (MS) Contract `integration-events.md` §RabbitMQ and `quickstart.md` scenarios 92 to 94
- [X] T003 (MS) Packages; RabbitMQ fixture with one virtual host per test class (FR-402)

### Phase 2: User Story 92 - Through the broker (P1)

- [X] T004 [US92] (MS) Failing unit tests, then options, validation and TLS policy (FR-394, FR-404, R-152-1, R-152-5)
- [X] T005 [US92] (MS) Failing integration tests, then the RabbitMQ transport: commit, rollback, inbox, retries, `_error`, queue names, no address or password in the log (FR-395, FR-396, FR-399)
- [X] T006 [US92] (MS) Tests of the after-commit notices on success and failure (FR-400)
- [X] T007 [US92] (MS) Failing tests, then delayed messages (FR-410, R-152-2, R-152-3)
- [X] T008 [US92] (MS) Failing test, then recovery after an outage (FR-397, SC-141, R-152-4)
- [X] T009 [US92] (MS) Failing tests, then `TransportDrainGuard` and the addresses of the outbox (FR-398, R-152-6, R-152-13)
- [X] T010 [US92] (MS) Whole results chain with a restart half way, and latency (SC-139, SC-140)

### Phase 3: User Story 93 - Local stack (P2)

- [X] T011 [US93] (MS) AppHost with RabbitMQ, its console and the way back to PostgreSQL (FR-401, R-152-9)

### Phase 4: Polish

- [X] T012 (DK) ADR-0059, notes in ADR-0045 and ADR-0025, living doc, README
- [ ] T013 (MS) Gates: build, format, unit, affected integration, E2E `@smoke`, `us10` and payments; PR 1, review

## PR 2: cloud

### Phase 5: User Story 94 - Managed broker (P3)

- [ ] T014 [US94] (IE) Failing `terraform test`, then module `cloudamqp` (FR-403, R-152-10, R-152-11)
- [ ] T015 [US94] (IE) Failing tests, then both roots: secret, settings, names (FR-403 to FR-405, R-152-12)
- [ ] T016 [US94] (MS) Failing test, then `ConnectionStrings--rabbitmq` among the Dapr secrets (FR-404)
- [ ] T017 [US94] (IE) Failing Pester, then both teardowns (FR-406)
- [ ] T018 [US94] (IE) Workflows and `ci-setup.md` (FR-407)
- [ ] T019 [US94] (DK) Runbooks of both clouds and living doc (FR-409); on Azure, the old revision is stopped before the transport changes (ADR-0059)
- [ ] T020 (MS) Gates of both clouds; PR 2, which closes the issue, review

## Dependencies

T001 and T003 → T004 → T005 → T006 to T010. T005 → T011 → T013. T012 before the PR. PR 1 merged → T014 → T015 → T017 to T020. T016 is independent.
