# Feature Specification: RabbitMQ as the message broker

**Feature Branch**: `feature/152-rabbitmq-transport`

**Created**: 2027-01-01

**Status**: Approved (2027-01-01); FR-410 and its assumption added in the plan phase

**Input**: GitHub issue #152, "RabbitMQ transport for MassTransit (Aspire locally, CloudAMQP in the cloud)". Integration events and background work travel through the application database (ADR-0045, ADR-0047). They move to a real message broker, chosen by configuration, to practise with one, to prepare for splitting modules into services and to take the messaging load off the database. The database transport stays as the fallback and for tests.

**Baseline**: `specs/001-birrapoint-mvp/` and the later features up to `specs/138-organizer-progress/` (last ids US91, FR-393, SC-138). The product behaviour of `specs/108-masstransit-messaging/` and `specs/151-jobs-on-masstransit/` stays the same: their requirements remain the acceptance bar.

## Clarifications

### Session 2027-01-01

- Q: Managed broker or our own container in each cloud? → A: CloudAMQP, managed, with the free plan by default and the plan as a setting.
- Q: On the free plan a queue without use expires after 28 days, so failed messages could be lost. What do we do? → A: Accept it and warn. The failure is already in the log, and that of a result email in the database too. The runbook says to check the error queues before 28 days.
- Q: What about messages still waiting in the database transport when a deployment changes to the broker? → A: The application refuses to start on the broker while any is waiting. The runbook explains how to drain them.
- Q: One PR or several? → A: Two. The first has code, tests, local stack, constitution and ADR, with the cloud still on the database transport. The second has Terraform, CI, teardown and runbooks, and closes the issue.

## User Scenarios & Testing *(mandatory)*

Actors: the operator, who deploys and looks after the application, and the developer. Organizers, judges and brewers see no change.

### User Story 92 - Everything that happens in the background keeps happening, now through the broker (Priority: P1)

With the broker chosen, finalizing a competition still produces its PDFs, archive and emails, and every other reaction between modules happens as before: once, only if the change was saved, and also after a restart.

**Why this priority**: These are production flows. Changing the transport is worthless if one of them loses or repeats an effect.

**Independent Test**: With a real broker, commit a change and see the reaction, roll one back and see none, deliver a message twice and see one effect, and make a reaction fail and find it in the error queue.

**Acceptance Scenarios**:

1. **Given** the broker is chosen, **When** the organizer finalizes a competition, **Then** PDFs, archive and emails are produced once.
2. **Given** a change that is rolled back, **When** its transaction ends, **Then** no message about it reaches the broker.
3. **Given** a message already handled, **When** the broker delivers it again, **Then** nothing changes a second time.
4. **Given** a reaction that always fails, **When** its attempts run out, **Then** its message is in the error queue of that reaction, the failure is in the log without the content, and other messages keep flowing.
5. **Given** a reaction that fails, **When** its work is rolled back, **Then** the notices meant for after the commit are not sent. **Given** one that succeeds, **Then** they are sent only once its work is saved.
6. **Given** the broker cannot be reached, **When** an organizer finalizes a competition, **Then** the change is saved, and its reaction happens once the broker is back, without anybody doing anything.

---

### User Story 93 - A developer works with a real broker without extra steps (Priority: P2)

The single command that starts the local stack also starts the broker and uses it. Its console opens from the dashboard to look at exchanges, queues and failed messages.

**Why this priority**: Practising with a real broker is a goal of the issue, and the local stack is where most of that happens.

**Independent Test**: Start the stack from a clean machine, finalize a competition, and see its queues in the console of the broker and its emails in the local mailbox.

**Acceptance Scenarios**:

1. **Given** a machine with the prerequisites, **When** the developer starts the stack as today, **Then** the broker runs, the application uses it and nothing else has to be installed or set.
2. **Given** the stack is running, **When** the developer opens the console of the broker from the dashboard, **Then** they see one queue for each reaction.
3. **Given** a developer who sets the database transport, **When** they start the application, **Then** everything works without the broker.

---

### User Story 94 - The operator deploys with a managed broker (Priority: P3)

Each deployment, on Azure or AWS, gets its own managed broker, created and deleted with the rest of the infrastructure. Its address is kept like every other secret.

**Why this priority**: It needs the other two stories, and a human applies it.

**Independent Test**: The infrastructure checks of both clouds pass without an account, and the teardown tests delete the broker.

**Acceptance Scenarios**:

1. **Given** an account key for the provider, **When** the operator applies the infrastructure of a cloud, **Then** that deployment has a broker of its own near the application, on the free plan unless another is set.
2. **Given** a deployment, **When** somebody looks at the settings of the application in the cloud console, **Then** the address of the broker is not there, only in the secret store.
3. **Given** a deployment on the database transport with messages waiting, **When** the version that uses the broker starts, **Then** it refuses, saying how many are waiting and in which queues, and nothing is lost.
4. **Given** the broker does not fit, **When** the operator sets the database transport, **Then** the application works as before, with no other change.
5. **Given** a deployment that is no longer needed, **When** the operator runs its teardown, **Then** its broker is deleted and no other one is.

---

### Edge Cases

- **The broker is unreachable when the application starts**: the application starts and serves requests, and connects when the broker answers.
- **The monthly allowance of the free plan runs out**: the provider blocks the broker until the first of the month. Messages wait in the database as in any outage, and the operator can change the plan or go back to the database transport.
- **A queue is deleted in the broker, or the whole instance**: a queue is created again when the application next connects. An instance is created again by applying the infrastructure, and the application is restarted to read its new address. The provider deletes free instances after two months without traffic; the runbook says so.
- **Going back to the database transport with messages in the broker**: nothing prevents it. The runbook says to drain them first.
- **Messages in the error queues of the database transport**: they do not prevent the change. They stay there to be inspected.
- **The same message handled by two revisions during a deployment**: it still has one effect.

## Requirements *(mandatory)*

### Functional Requirements

**Transport**

- **FR-394**: The operator MUST be able to choose between the database and RabbitMQ as transport with one setting. Without it the application uses the database. An unknown value, or RabbitMQ without an address, MUST prevent the start with a message that says what is missing.
- **FR-395**: With either transport, integration events and background work MUST keep these guarantees: a message leaves only if the change that caused it is saved (FR-123), a message handled twice has one effect (FR-124), and the retries and waits are the same (FR-126).
- **FR-396**: On the broker there MUST be one exchange for each type of message and one durable queue for each reaction, with the names that are already part of the contract (FR-125, ADR-0047). A message that fails all its attempts MUST end in the error queue of its reaction.
- **FR-397**: With the broker unreachable, at the start or later, the application MUST keep serving requests and saving changes. Pending messages MUST be delivered when it is back, without anybody doing anything.
- **FR-398**: The application MUST refuse to start on RabbitMQ while messages wait in the queues of the database transport, saying how many and in which queues. Messages in its error queues, or in queues of reactions that no longer exist, MUST not count, because nothing would ever drain them.
- **FR-399**: Messages MUST keep carrying identifiers only, without names or other personal data, and the address or password of the broker MUST never appear in the log.
- **FR-400**: Notices meant for after the commit MUST be sent only when the work of the reaction is saved, and never when it fails.

- **FR-410**: A message published with a delay MUST reach its reaction only when the delay is over, with either transport and without any plugin of the broker. If the place where it waits is missing in the broker, the message MUST be kept and sent later, never lost.

**Local stack**

- **FR-401**: The command that starts the local stack MUST also start the broker, and the application MUST use it. The console of the broker MUST open from the dashboard.
- **FR-402**: The tests that exist MUST keep running on the database transport. Delivery, redelivery, error queue and outage MUST also be tested against a real RabbitMQ.

**Cloud**

- **FR-403**: Each deployment MUST have its own CloudAMQP instance, created with its infrastructure, with the free plan by default and the plan and region as settings.
- **FR-404**: The connection to the cloud broker MUST be encrypted, with its certificate checked. Its address MUST live only in the secret store of the cloud and in the state of the infrastructure, and reach the application as the other secrets do.
- **FR-405**: The transport MUST be a setting of each deployment, RabbitMQ by default.
- **FR-406**: The teardown of a deployment MUST delete its CloudAMQP instance, and only that one.
- **FR-407**: The deployment workflows MUST take the key of the CloudAMQP account from the CI secrets. No agent or workflow without a human applies infrastructure.

**Governance**

- **FR-408**: The constitution MUST add the message broker to the stack, and an ADR MUST record the decision, the limits of the free plan and the way back.
- **FR-409**: The runbooks of both clouds MUST cover the account and key, the cost and limits, the change from the database transport, the way back, and how to inspect failed messages before the 28 days of the free plan.

### Key Entities

- **Transport**: the way messages travel, the database or RabbitMQ. One for each running application.
- **Reaction queue**: where the messages of one reaction wait. It has an error queue beside it.

No data of the product changes.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-139**: With the broker, a finalized competition produces all its PDFs, its archive and its emails, with none missing or repeated, also with a restart half way.
- **SC-140**: With the broker, a reaction starts in under 1 second after the change is saved, in 95% of the cases, the same limit as today (SC-042).
- **SC-141**: After an outage of the broker of 1 minute, every message saved meanwhile is delivered within 2 minutes of its return.
- **SC-142**: The whole test suite passes with each test on its transport, and the infrastructure checks of both clouds pass without an account.
- **SC-143**: Changing the transport of a deployment takes one setting and no change of code.
- **SC-144**: The topology uses fewer than half of the queues (100) and connections (20) of the free plan.

## Assumptions

- The free plan allows 1 million operations a month, where sending and receiving count one each, 100 queues, 10,000 waiting messages and 20 connections (provider's plans page, January 2027). The plan phase counts the real topology against them.
- MassTransit stays on 8.5.x. Its maintenance was announced until the end of 2026 (ADR-0045), so the ADR of this feature repeats that risk. Changing the library is out of scope.
- The outbox and inbox stay in the database, unchanged: a saved change is never lost because of the broker.
- Three messages are sent with a delay today: the end of a payment (35 minutes), the next try to close an erased account (5 minutes, and 1 hour to forget it) and the next try to rebuild results (5 minutes). The free plan has no plugins, so the delay cannot depend on one.
- The first PR leaves the cloud on the database transport, because the default without the setting is the database.
- Splitting modules into services, Kafka, Dapr pub/sub and a screen for failed messages are out of scope.
- The real `terraform apply` and the check against a real CloudAMQP instance are done by a human.
