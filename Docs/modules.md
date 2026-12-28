# Modules — BirraPoint

Reference per module (FR-112). Decision: [ADR-0044](adrs/0044-one-project-per-module.md). System overview:
[`arquitectura_viva.md`](arquitectura_viva.md). Payloads and error types: `specs/001-birrapoint-mvp/contracts/`.

Each module is a project `src/Modules/BirraPoint.<M>`. Its only public type is `<M>Module : IModule`
(`AddServices`, `MapEndpoints`). It references `BirraPoint.Common`, `BirraPoint.Contracts` and building blocks,
never another module. The host registers the modules in this order: Catalog, Organization, Judging, Publication.
All routes are under `/api/v1`. A route group without an explicit policy falls under the deny-by-default
fallback (any authenticated user).

| Module | Schema | Context | Aggregates (private setters) |
|---|---|---|---|
| Catalog | `catalog` | `CatalogDbContext` | none (read-only reference data) |
| Organization | `organization` | `OrganizationDbContext` | `Competition`, `Organizer`, `Participant`, `EntryPayment`, `BrewerProfile`, `JudgeApplication`, `JudgeProfile` |
| Judging | `judging` | `JudgingDbContext` | `Evaluation`, `TastingTable` (owns `TableJudge`, `TableSample`), `DiscrepancyAlert` |
| Publication | `publication` | `PublicationDbContext` | none |

Shared contexts live in `BirraPoint.Common` (`src/BirraPoint.Common/Persistence/`): `MessagingDbContext` and `AuditDbContext` (`audit`). Migrations live in each context's `Persistence/Migrations/`. Slices live in
`<Area>/<Slice>/{Endpoint,Request,Handler,Response}.cs`; each area has a `Setup.cs` with its route groups.

## Catalog

| Area | Routes | Policy |
|---|---|---|
| `Styles` | `GET /styles`, `GET /styles/{code}` | fallback (any authenticated user) |

| Aspect | Detail |
|---|---|
| Tables | `catalog.BjcpStyles` (125 styles, seeded by the baseline migration from embedded `bjcp-2021.json`) |
| Contracts exposed | `IStyleCatalog` (`Integration/StyleCatalog.cs`) |
| Contracts consumed | none |
| Integration events | none |
| Jobs | none |

## Organization

| Area | Routes | Policy |
|---|---|---|
| `Accounts` | `POST /me/roles` (grants `ORGANIZER`, `JUDGE` or `BREWER` to the caller's own account in Keycloak; idempotent, stores nothing, rate limited; ADR-0049) | fallback (any authenticated user) |
| `Competitions` | `POST/GET /competitions`; `GET/PUT /competitions/{id}`; `POST /competitions/{id}/state`; `GET/PUT /competitions/{id}/categories`; `GET /competitions/{competitionId}/entries` | `ORGANIZER` |
| `PublicCompetitions` | `GET /public/competitions`; `GET /public/competitions/{slug}` | anonymous, rate limited (`PublicRead`, ADR-0053) |
| `Import` | `POST /competitions/{competitionId}/imports/beers`; `GET .../beers/{importId}`; `PUT .../beers/{importId}/rows/{rowNumber}`; `POST .../beers/{importId}/rows/{rowNumber}/exclude`; `POST .../beers/{importId}/revalidate`; `POST .../beers/{importId}/consolidate`; `POST .../imports/judges`; `GET .../judges/{importId}`; `PUT .../judges/{importId}/rows/{rowNumber}`; `POST .../judges/{importId}/rows/{rowNumber}/exclude`; `POST .../judges/{importId}/consolidate` | `ORGANIZER` |
| `Entries` | `GET /competitions/by-slug/{slug}/entry-form`; `POST .../by-slug/{slug}/entries`; `GET /me/entries`; `GET/PUT /me/entries/{id}`; `POST /me/entries/{id}/withdraw` | `BREWER` |
| `EntryPayments` | `GET /me/payments/{id}`; `POST /me/payments/{id}/checkout`; `POST /me/payments/{id}/cancel` | `BREWER` |
| `JudgeApplications` | `GET /competitions/by-slug/{slug}/judge-application`; `POST .../by-slug/{slug}/judge-applications`; `GET /me/judge-applications`; `POST /me/judge-applications/{id}/withdraw`; `PUT /me/judge-applications/{id}/allergies` | `JUDGE` |
| `JudgeApplications` | `GET /competitions/{competitionId}/judge-applications`; `POST .../judge-applications/{applicationId}/decision` | `ORGANIZER` |
| `Judges` | `POST/GET /competitions/{competitionId}/judges`; `PUT .../judges/{judgeId}`; `POST .../judges/{judgeId}/invitation`; `POST .../judges/notify` (rate limited, FR-065) | `ORGANIZER` |
| `PaymentAccounts` | `GET /me/organizer/stripe`; `POST .../stripe/onboarding`; `POST .../stripe/refresh` (both `POST` rate limited) | `ORGANIZER` |
| `PaymentNotifications` | `POST /webhooks/stripe` (body up to 256 KB; `account.updated`, `checkout.session.completed`, `checkout.session.expired`) | anonymous, signature verified (FR-283) |

| Aspect | Detail |
|---|---|
| Tables | `organization.`: `Competitions`, `Organizers`, `CompetitionCategories`, `CompetitionCategoryStyles`, `Participants`, `BrewerProfiles`, `BeerEntries`, `EntryCollaborators`, `ImportBatches`, `ImportRows`, `Judges`, `JudgeApplications`, `JudgeProfiles`, `Invitations`, `JudgeImportBatches`, `JudgeImportRows`, `StripeWebhookEvents`, `EntryPayments` |
| Payments | `BuildingBlocks.Payments` (ADR-0052). Connected account and last status on `Organizers`; `StripeStatusUpdater` reads Stripe under the organizer row lock (`Persistence/OrganizerLock.cs`) |
| Paid entries | `Competitions/{Create,Update,ChangeState}` check the price against the stored account status (`Competitions/Shared/ChargingAccounts`); `Update` locks the competition row. `Entries/Register` reserves and commits, then `Entries/Shared/CheckoutOpener` opens the page with no lock held (deleting payment and beers if it cannot). `PlaceHolding.At` decides which beers hold a place |
| Payment end | `EntryPayments/Shared/PaymentSettler` confirms or expires a payment with its beers (competition lock, then payment), used by `PaymentNotifications/Receive` and the expiry consumer. A charge that cannot register is `RefundDue` |
| Value objects | `AllergyDeclaration` on `JudgeProfile`, `JudgeApplication` and `Judge` (health data: judge and organizer only, in no contract). `FromSql` cannot materialize these three: lock first, read afterwards |
| Beer rules | `BeerEntry.Edit`/`Withdraw`, `Version`; locked when `withdrawn`, `expired`, `registration-closed` or `at-table` (`EntryLock`); `payment-pending` blocks only withdrawal. Withdrawn beers count nowhere. Lock order: competition, judges, beers by id (payments: competition, then payment); seating locks beers through `IEntryDirectory.LockCompetitionEntriesAsync` |
| Contracts exposed | `ICompetitionAccess`, `IConflictOfInterestChecker`, `IEntryDirectory`, `IJudgeDirectory`, `IResultRecipients` (`Integration/`) |
| Publishing | `Competition.Publish` (from `ChangeState`, under an advisory lock) sets `Competitions.Slug` (unique; required past `Draft`) |
| Contracts consumed | `IStyleCatalog` (Catalog); `ICompetitionFinalizationGuard`, `IEntryTableAssignments`, `IJudgeSeats` (defined in `Contracts/Organization`, implemented by Judging) |
| Domain events (`DomainEvents/` handlers) | `CompetitionStateChanged` (push to organizers), `CompetitionFinalizedEvent` (publishes `CompetitionFinalized`), `JudgeEmailChangedEvent` (publishes `JudgeEmailChanged`), `JudgeAccountRequested` (publishes `ProvisionJudgeAccount`), `JudgeApplicationDecided` (publishes `SendApplicationDecision`), `InvitationSendQueued` (publishes `SendInvitation`), `BeerEntriesRegistered` (publishes `SendEntryConfirmation`), `EntryPaymentReserved` (publishes `ExpireEntryPayment`, delayed to `ReservedUntil`), `EntryPaymentRefundDue` (publishes `SendRefundNotice` for organizer and brewer), `JudgeAccountLinked` and `ParticipantOwnershipChanged` (publish `JudgeOwnershipChanged`) |
| Events published | `CompetitionFinalized`, `JudgeEmailChanged`, `JudgeOwnershipChanged` (also consumed by Organization: `RecalculateBosFlagsOnJudgeOwnershipChange`) |
| Events handled | none |
| Background messages (internal, ADR-0047) | `ProvisionJudgeAccount` (`organization.provision-judge-account`), `SendInvitation` (`organization.send-invitation`); consumers in `Judges/Jobs/`. `Invitation.SendQueuedAt` marks a queued send. `SendApplicationDecision` (`organization.send-application-decision`), consumer in `JudgeApplications/Jobs/`. `SendEntryConfirmation` (`organization.send-entry-confirmation`), consumer in `Entries/Jobs/`. `ExpireEntryPayment` (`organization.expire-entry-payment`) and `SendRefundNotice` (`organization.send-refund-notice`, one per recipient), consumers in `EntryPayments/Jobs/`. |

## Judging

| Area | Routes | Policy |
|---|---|---|
| `Tables` | `POST/GET /competitions/{competitionId}/tables`; `PUT .../tables/{tableId}` | `ORGANIZER` |
| `TastingOrder` | `GET /me/tables`; `GET /me/tables/{tableId}/samples`; `GET /me/tables/{tableId}/judges`; `POST /me/tables/{tableId}/order` | `JUDGE` |
| `Evaluations` | `POST /me/tables/{tableId}/evaluations`; `PUT .../evaluations/{evaluationId}`; `POST /me/tables/{tableId}/close`; `GET /me/tables/{tableId}/close-readiness`; `GET /me/tables/{tableId}/discrepancies` | `JUDGE` |
| `Evaluations` | `PUT /competitions/{id}/evaluations/{evaluationId}` (organizer correction, audited) | `ORGANIZER` |
| `Monitoring` | `GET /competitions/{competitionId}/progress`; `GET /competitions/{competitionId}/entries/{entryId}/evaluations` | `ORGANIZER` |

| Aspect | Detail |
|---|---|
| Tables | `judging.`: `TastingTables`, `TableJudges`, `TableSamples`, `Evaluations`, `DiscrepancyAlerts` |
| Contracts exposed | `IStoredEvaluations`, `ITableMembership` (`Contracts/Judging`); `ICompetitionFinalizationGuard`, `IEntryTableAssignments`, `IJudgeSeats` (`Contracts/Organization`, consumer-owned ports) (`Integration/`) |
| Contracts consumed | `ICompetitionAccess`, `IConflictOfInterestChecker`, `IEntryDirectory`, `IJudgeDirectory` (Organization); `IStyleCatalog` (Catalog) |
| Domain events (`DomainEvents/` handlers) | `JudgeRemoved`, `TableOrderFixed`, `EvaluationCompleted`, `TableClosed`, `DiscrepancyRaised`, `DiscrepancyResolved` (realtime pushes; the discrepancy pair fans out to the table and organizers in one handler), `EvaluationCorrectedEvent` (publishes `EvaluationCorrected`) |
| Events published | `EvaluationCorrected` |
| Events handled | `JudgeEmailChanged` and `JudgeOwnershipChanged` by `AlertOrganizersOnJudgeConflict` |
| Jobs | none |

Judge-facing DTOs (`TastingOrder/Shared/Dtos/`) carry no entrant fields (blind anonymity, contract tests assert it).

## Publication

| Area | Routes | Policy |
|---|---|---|
| `Dispatch` | `GET /competitions/{competitionId}/results/archive`; `GET .../dispatch`; `POST .../dispatch/retries` | `ORGANIZER` |

| Aspect | Detail |
|---|---|
| Tables | `publication.`: `GeneratedScoreSheets`, `ResultsArchives`, `ResultsPipelines`, `ResultEmailDeliveries` |
| Contracts exposed | none |
| Contracts consumed | `ICompetitionAccess`, `IResultRecipients` (Organization); `IStoredEvaluations` (Judging); `IStyleCatalog` (Catalog) |
| Events published | none |
| Domain events (`DomainEvents/` handlers) | `ResultEmailRetryRequested` (publishes `SendResultEmail`) |
| Events handled | `CompetitionFinalized` by `StartPipelineOnCompetitionFinalized`; `EvaluationCorrected` by `RequestRefreshOnEvaluationCorrected` |
| Background messages (internal, ADR-0047) | `GeneratePdfs` (`publication.generate-pdfs`), `BundleZip`, `SendResultEmail`, `RefreshResults`; consumers in `Dispatch/Jobs/`. Status in `ResultsPipeline` and `ResultEmailDelivery`. |

## Host and shared projects

| Project | Owns |
|---|---|
| `src/BirraPoint.Host` | `Program.cs` and the module list; auth and policy registration (`Extensions/`); error handling, forwarded headers and rate limiting; `Realtime/` (`CompetitionHub` at `/hubs/competition`, `EventPublisher`); audit writer registration (`Composition/CurrentUserAuditActor`); `StartupMigrations`, `LegacyDatabaseGuard`, `LegacyOutboxDrainGuard` and `LegacyJobsDrainGuard` (`Common/Persistence/`) |
| `src/BirraPoint.Common` | `Entity` (`Raise`), `IDomainEvent`, `ITimestamped`; `DomainEventsInterceptor`, `IAfterCommit`; `BirraPointDbContext`, `SharedTransaction` and interceptors, `AuditDbContext` with its migrations; `IEventPublisher` and Realtime names; `Policies`; `IModule`, `ICommand<T>`, `IQuery<T>` |
| `src/BirraPoint.Contracts` | `Catalog/`, `Organization/`, `Judging/`: cross-module interfaces, DTOs, `IntegrationEvents/` |

Event payloads and subscribers: `specs/001-birrapoint-mvp/contracts/integration-events.md`.
