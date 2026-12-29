# Data Model: BirraPoint MVP

**Date**: 2026-07-06 | **Plan**: [plan.md](./plan.md) | **Spec**: [spec.md](./spec.md)

Server of record: PostgreSQL via EF Core code-first. Client-side stores (Dexie) at the end.
All PKs are `Guid` (v7/sequential). All entities carry `CreatedAt`/`UpdatedAt` (UTC), except the insert-only `AuditLog`, whose only timestamp is `OccurredAt`.

## Schemas (ADR-0041, ADR-0043)

Each table lives in the schema of the module that owns it. Table names carry no schema prefix in the
sections below. Each schema is mapped by exactly one data context (FR-092) and built by that
context's own baseline migration, `InitialCreate`; each context's EF history table is
`<schema>.__EFMigrationsHistory`. Startup migrates `audit`, `messaging`, `catalog`, `organization`,
`judging`, `publication` in that order (FR-097). `public` has no table; the `migrations` schema of the
shared history no longer exists (a database that still has it is refused at startup, FR-098).

| Schema | Owner | Tables |
|---|---|---|
| `catalog` | Catalog module | `BjcpStyles` |
| `organization` | Organization module | `Competitions`, `Organizers`, `CompetitionCategories`, `CompetitionCategoryStyles`, `Participants`, `BrewerProfiles`, `BeerEntries`, `EntryCollaborators`, `ImportBatches`, `ImportRows`, `Judges`, `JudgeApplications`, `JudgeProfiles`, `Invitations`, `JudgeImportBatches`, `JudgeImportRows`, `StripeWebhookEvents`, `EntryPayments` |
| `judging` | Judging module | `TastingTables`, `TableJudges`, `TableSamples`, `Evaluations`, `DiscrepancyAlerts` |
| `publication` | Publication module | `GeneratedScoreSheets`, `ResultsArchives` |
| `audit` | `BuildingBlocks.Audit` (set by the host) | `AuditLogs` |

Every schema also holds its own `__EFMigrationsHistory`.

Explicit indexes that replace those the dropped cross-module FKs created: `judging.TableJudges(JudgeId)`, `judging.Evaluations(BeerEntryId)`, `judging.DiscrepancyAlerts(BeerEntryId)`, `judging.TastingTables(OrderFixedByJudgeId)`, `organization.BeerEntries(StyleCode)`, `organization.CompetitionCategoryStyles(StyleCode)`.

**Cross-module references are ids only (FR-093)**: there is no foreign key between two schemas and no
navigation between modules' entities. In the sections below, `ref → X (id only)` marks a column that
holds another module's id; it is validated on write through the owner's contracts, never by the
database. `FK → X` marks a same-schema foreign key.

## Entity Catalog

### Competition

| Field | Type | Constraints |
|-------|------|-------------|
| Id | Guid | PK |
| Name | string(200) | required |
| Venue | string(200) | required |
| StartDate | DateOnly | required |
| EndDate | DateOnly | required, `>= StartDate` (DB check constraint) |
| Description | string(2000)? | optional |
| LogoUrl | string(500)? | optional |
| EntryLimit | int? | optional, > 0 |
| StartRegistration | DateOnly? | optional |
| EndRegistration | DateOnly? | optional; `>= StartRegistration` when both set (DB check constraint) |
| PricePerBeerCents | int? | euro cents, 50 to 50000 (DB check constraint); `null` = free (FR-289). Fixed while a beer holds a place (FR-291) |
| State | enum `CompetitionState` | `Draft` \| `Active` \| `InEvaluation` \| `Finalized` |
| Slug | string(100)? | public identifier (FR-184); null while `Draft`, set on publishing, unique, never changes. DB check: a competition past `Draft` has one |
| CreatedByUserId | string | Keycloak subject of the organizer; remains the source of truth for every existing ownership check (`c.CreatedByUserId == currentUser.Sub`) |
| OrganizerId | Guid? | FK → Organizer; additive, populated going forward by `CreateCompetitionCommandHandler` only |

**State machine (FR-006, forward-only, organizer-only):**

```text
Draft ──► Active ──► InEvaluation ──► Finalized
```

| State | Gates |
|-------|-------|
| Draft | Organizer setup only (wizard, import, judges, tables); invisible to judges |
| Active | **Published** (FR-182): on the public pages from here on. Entering needs both registration dates and a category with at least one style, and the dates cannot be cleared afterwards (FR-183/FR-185). Judges see assignments; order can be fixed; sheets locked; setup still editable |
| InEvaluation | Sheets unlock (subject to fixed order); imports & wizard edits rejected (409) |
| Finalized | Everything read-only; dispatch pipeline runs. Requires all tables `Closed` |

**Registration state** (FR-189; computed on read in `Europe/Madrid`, never stored; first match wins): `Closed` past `Active`, after
`EndRegistration` or with a date missing; `Upcoming` before `StartRegistration`; `Full` when `EntryLimit` is set and reached; `Open` otherwise.

### Organizer

Account-level profile for a competition organizer; identity lives in Keycloak (Principle VII). One
Organizer owns many Competition rows (1─\*). Resolved-or-created lazily on first authenticated
action via `IOrganizerResolver` — unlike Judge, no row can pre-exist before that first login, since
organizers self-register (`registrationAllowed`) rather than being invited ahead of time.

| Field | Type | Constraints |
|-------|------|-------------|
| Id | Guid | PK |
| KeycloakUserId | string(255) | required; unique; Keycloak subject (JWT `sub`) |
| Email | string(320) | required; unique |
| FirstName | string(200) | required; from JWT `given_name`, falls back to `"Organizer"` |
| LastName | string(200) | required; from JWT `family_name`, falls back to the Keycloak subject |
| StripeAccountId | string(255)? | unique; the connected account (FR-277). Set once, never sent to the browser |
| StripeDetailsSubmitted | bool | default `false`; last known status (FR-281) |
| StripeChargesEnabled | bool | default `false`; last known status, required by paid competitions |

An existing record is linked to a new Keycloak subject by email only when that email is verified (FR-280).

### StripeWebhookEvent *(FR-284, ADR-0052)*

One row per notification that had an effect, written in the same transaction. No content is stored.

| Field | Type | Constraints |
|-------|------|-------------|
| EventId | string(255) | PK; Stripe's event id |
| Type | string(100) | required |
| ReceivedAt | timestamptz | required |

### BjcpStyle *(read-only seed, FR-012/FR-049; owned by the Catalog module, ADR-0034)*

| Field | Type | Constraints |
|-------|------|-------------|
| Code | string(20) | PK, e.g. `21A`; widened from string(5) — categories with no official BJCP letter subcode (Historical Beer, Appendix B local styles, named Specialty-IPA variants) use slug-style codes up to 17 chars (e.g. `27-KentuckyCommon`) |
| Name | string(100) | required, e.g. `American IPA` |
| CategoryNumber | string(3) | required, e.g. `21` |
| CategoryName | string(100) | required, e.g. `IPA` |
| OGLow / OGHigh | decimal(4,3)? | optional — some Specialty styles have no fixed range |
| FGLow / FGHigh | decimal(4,3)? | optional |
| IBULow / IBUHigh | int? | optional |
| SRMLow / SRMHigh | decimal(5,1)? | optional |
| ABVLow / ABVHigh | decimal(4,1)? | optional |
| DescriptionJson | jsonb | required; BJCP 2021 guide text — see shape below (FR-049) |

`DescriptionJson` shape (all string fields hold the Spanish guide text verbatim; `entryInstructions`
is null for styles without an "Instrucciones para la inscripción" section):

```json
{
  "overallImpression": "string",
  "aroma": "string",
  "appearance": "string",
  "flavor": "string",
  "mouthfeel": "string",
  "comments": "string",
  "history": "string",
  "characteristicIngredients": "string",
  "styleComparison": "string",
  "entryInstructions": "string | null",
  "commercialExamples": ["string", "..."],
  "tags": ["string", "..."]
}
```

Sourced from the official BJCP 2021 Style Guidelines (Spanish translation); seeded from
`src/Modules/BirraPoint.Catalog/Persistence/Data/bjcp-2021.json` (FR-049) by the baseline `InitialCreate` migration (ADR-0005, ADR-0041). Covers categories 1–34 plus the BJCP Appendix B
local styles (X1–X5, e.g. `Italian Grape Ale`, `Catharina Sour`, `New Zealand Pilsner`).

### CompetitionCategory *(organizer-defined, FR-052, wizard step 3)*

Free-text grouping, chosen per competition by the organizer (e.g. "Estilos clásicos"), used to
select which BJCP styles are allowed for that competition and how they're organized. **Not** the
same concept as `BjcpStyle.CategoryName`/`CategoryNumber` (the BJCP taxonomy's own official
category, e.g. "21"/"IPA") — that field is read-only catalog metadata; this entity is an
organizer-editable allow-list container. One Competition has many CompetitionCategory rows (1─\*).

| Field | Type | Constraints |
|-------|------|-------------|
| Id | Guid | PK |
| CompetitionId | Guid | FK → Competition, `Cascade` delete |
| Name | string(100) | required; **unique (CompetitionId, Name)** |
| DisplayOrder | int | organizer-chosen ordering |

### CompetitionCategoryStyle *(join, FR-052)*

Assigns one BjcpStyle to one CompetitionCategory. A style can be assigned to **at most one**
category per competition (DB-enforced) — not every BJCP style needs to be assigned; an unassigned
style is simply not part of this competition's allow-list. `CompetitionId` is a denormalized copy
of the owning category's competition id, needed only so the uniqueness constraint below doesn't
require a cross-table subquery.

| Field | Type | Constraints |
|-------|------|-------------|
| CompetitionCategoryId | Guid | PK (composite), FK → CompetitionCategory, `Cascade` delete |
| StyleCode | string(20) | PK (composite), ref → BjcpStyle (id only; validated through `IStyleCatalog`) |
| CompetitionId | Guid | denormalized FK → Competition, `NoAction` delete (the CompetitionCategory cascade already handles cleanup — two independent cascade paths to Competitions from this table would conflict); **unique (CompetitionId, StyleCode)** enforces "at most one category per style per competition" |

Import validates the "Categoria" cell against `CompetitionCategory.Name` (import-file.md) and sets
`BeerEntry.CompetitionCategoryId` at consolidation. It also cross-checks that the row's resolved
style is one of that category's assigned styles via this join table (FR-053): a style that is
BJCP-valid but not assigned to the resolved category yields `BeerImportRowStatus.CategoryStyleMismatch`
instead of `Valid`. This check runs at initial parse, at the full-row edit, and at revalidation
(see `BeerImportRow.Status` below).

### Participant *(brewer — never exposed to judges)*

| Field | Type | Constraints |
|-------|------|-------------|
| Id | Guid | PK |
| CompetitionId | Guid | FK → Competition |
| Name | string(200) | required |
| Email | string(320) | required; **unique (CompetitionId, Email)** |
| AcceMemberNumber | string(50)? | ACCE club membership number (import-file.md); stored as text |
| DateOfBirth | DateOnly? | |
| Phone | string(30)? | |

*(FR-239, FR-247)* Also `KeycloakUserId` string(255)?, **unique (CompetitionId, KeycloakUserId)** when set; `ConsentAt` DateTimeOffset? and
`ConsentVersion` string(20)?. The three are `null` for imported participants.

### BrewerProfile *(FR-246, ADR-0051)*

One row per account: `KeycloakUserId` (unique), `FullName`, `AcceMemberNumber`, `DateOfBirth`, `Phone`, with the limits of `Participant`.

### BeerEntry *(sample)*

| Field | Type | Constraints |
|-------|------|-------------|
| Id | Guid | PK |
| CompetitionId | Guid | FK → Competition |
| ParticipantId | Guid | FK → Participant |
| BeerName | string(200)? | optional — the ACCE import format has no beer-name column; always null coming out of import, organizer-editable afterward. **Never serialized into judge-facing DTOs** |
| StyleCode | string(20) | ref → BjcpStyle (id only; validated through `IStyleCatalog`) |
| BlindCode | string(10) | system-generated at consolidation or registration; **unique (CompetitionId, BlindCode)** |
| CompetitionCategoryId | Guid? | FK → CompetitionCategory, `Restrict` delete (a category referenced by entries can't be deleted out from under them). Nullable only because entries seeded outside the Import slice predate this field; Import consolidation and registration always set it |
| SubmittedAt | DateTimeOffset | when the entry form was submitted ("Marca temporal" for imports) |
| AbvPercent | decimal(4,2) | "Grado alcohol: (%)" |
| BrewDate | DateOnly? | "Fecha de elaboración" |
| BottlingDate | DateOnly? | "Fecha de embotellado" |
| Malts | string(1000)? | "Maltas utilizadas" — stored verbatim |
| Hops | string(1000)? | "Lupulos utilizados" — stored verbatim |
| Yeast | string(1000)? | "Levadura utilizada" — stored verbatim |
| OtherIngredients | string(1000)? | "Otros ingredientes" — stored verbatim |
| EntryInstructions | string(1000)? | "Instrucciones de entrada" — **judge-facing**, the one deliberate exception to BR-01/FR-019 alongside BlindCode/StyleCode |
| NotValidForBos | bool | default false; true while an accepted judge owns or collaborated on the entry (FR-018, FR-226) |

*(FR-268, FR-271 to FR-273)* `Version` int, grows with each edit by the brewer. `Withdrawn` is final: the row stays, and no limit, list, table, conflict
check, Best of Show mark or result includes it. A withdrawn beer loses `CompetitionCategoryId` if its category is removed. Seating a beer and
withdrawing it lock its row, so it is never in both states.

*(FR-299 to FR-301)* A beer of a competition with a price is born `PendingPayment` with `PaymentId` Guid? (FK → EntryPayment) and `ReservedUntil`
DateTimeOffset?. It **holds a place** while `Registered`, or `PendingPayment` before `ReservedUntil`; that rule counts for the entry limit, the brewer's 10
beers, the `Full` registration state, the categories in use and the price lock. Everything else sees only `Registered`.

*(FR-242, FR-243, ADR-0052)* Also `Status` enum, `Registered`, `PendingPayment`, `Expired` or `Withdrawn`, and `SubmissionId` Guid?, indexed: the form that registered it,
`null` when imported.

### EntryPayment *(FR-293 to FR-303, ADR-0052)*

| Field | Type | Constraints |
|-------|------|-------------|
| Id | Guid | PK; the only identifier in the addresses Stripe returns to |
| CompetitionId, ParticipantId | Guid | FK, cascade |
| SubmissionId | Guid | the form; **unique (ParticipantId, SubmissionId)** |
| UnitPriceCents, Quantity | int | > 0; copied when created. The total is their product |
| Currency | string(3) | `EUR` |
| StripeAccountId | string(255) | the account charged; never returned |
| Status | enum | `Pending` → `Paid` \| `Expired` \| `Cancelled` \| `RefundDue`; `Expired` → `Paid` \| `RefundDue` (a late confirmation, FR-317, FR-318) \| `Cancelled` (a cancellation whose own closed page was notified first, FR-303); `Cancelled` → `RefundDue`. `Paid` and `RefundDue` are final. `Pending` past `ReservedUntil` is read as `Expired` |
| PaymentIntentId | string(255)? | Stripe's reference of the charge; only in the email to the organizer (FR-312, FR-319) |
| ConfirmedAt | DateTimeOffset? | when the confirmation was applied |
| CheckoutId, CheckoutUrl | string(255)?, text? | `null` only while the page is being opened. `CheckoutId` is unique and never returned |
| PayUntil, ReservedUntil | DateTimeOffset | 31 and 35 minutes after the reservation, to the second |
| CreatedAt | DateTimeOffset | |

If the page cannot be opened the row and its beers are deleted.

The beers follow the payment in the same transaction: `Paid` → `Registered`, `Expired` → `Expired`; with `RefundDue` they end `Expired`, or stay `Withdrawn`.
A late confirmation needs the competition `Active`, room for all the beers (entry limit and the brewer's 10) and their categories and styles still offered.

### EntryCollaborator

| Field | Type | Constraints |
|-------|------|-------------|
| BeerEntryId | Guid | composite PK, FK → BeerEntry |
| Email | string(320) | composite PK; used for COI matching (FR-017) |

Populated by brewer registration (at most 5 per beer, lower-cased, without the brewer's own address). The ACCE import
format has no collaborators column.

### BeerImportBatch *(slice-owned staging area, src/Modules/BirraPoint.Organization/Domain; table `ImportBatches`/`ImportRows`, ADR-0032)*

| Field | Type | Constraints |
|-------|------|-------------|
| Id | Guid | PK |
| CompetitionId | Guid | FK → Competition |
| Status | enum `BeerImportBatchStatus` | `Pending` \| `Consolidated`; **at most one `Pending` batch per competition** (partial unique index on `Status = 'Pending'`) — a new upload discards the prior unconsolidated batch (import-file.md §Semantics) |

### BeerImportRow *(slice-owned staging area, src/Modules/BirraPoint.Organization/Domain; table `ImportBatches`/`ImportRows`, ADR-0032)*

Mirrors the ACCE `.xlsx` column set 1:1 (import-file.md) so the Mapping & Correction screen
operates purely off staged data before consolidation.

| Field | Type | Constraints |
|-------|------|-------------|
| Id | Guid | PK |
| BeerImportBatchId | Guid | FK → BeerImportBatch (DB column `ImportBatchId`, unchanged); **unique (BeerImportBatchId, RowNumber)** |
| RowNumber | int | 1-based position among the file's data rows (excludes the header row) |
| Status | enum `BeerImportRowStatus` | `Valid` \| `StyleMismatch` \| `CategoryMismatch` \| `CategoryStyleMismatch` \| `Invalid` \| `Excluded` — the first five are parse-time outcomes (import-file.md; `CategoryStyleMismatch` per FR-053 — category and style each individually valid, but the style isn't assigned to that category); `Excluded` is a resolution outcome set only via `POST .../rows/{rowNumber}/exclude`. `Valid` and `Excluded` never block consolidation; the other four do (FR-011) |
| ParticipantName | string(200)? | raw parsed cell, may be null/malformed when Status = `Invalid` |
| ParticipantEmail | string(320)? | raw parsed cell |
| AcceMemberNumberText | string(50)? | raw parsed cell, stored as plain digits when the source cell was numeric |
| DateOfBirth | DateOnly? | raw parsed cell |
| Phone | string(30)? | raw parsed cell, stored as plain digits when the source cell was numeric |
| CategoryText | string(200)? | raw "Categoria" cell text — may not match any of this competition's CompetitionCategory names |
| ResolvedCompetitionCategoryId | Guid? | FK → CompetitionCategory (not DB-enforced, staging data); set at parse time when CategoryText matched, or by the organizer via the full row edit |
| StyleText | string(200)? | raw "Estilo" cell text as read from the file — may not match any catalog style |
| ResolvedStyleCode | string(20)? | FK → BjcpStyle.Code (not DB-enforced, staging data); set at parse time when Estilo matched, or by the organizer via the full row edit |
| SubmittedAt | DateTimeOffset? | raw parsed "Marca temporal" cell |
| AbvPercent | decimal(4,2)? | raw parsed "Grado alcohol: (%)" cell |
| BrewDate | DateOnly? | raw parsed cell |
| BottlingDate | DateOnly? | raw parsed cell |
| Malts, Hops, Yeast, OtherIngredients, EntryInstructions | string(1000)? each | raw parsed cells |
| BeerName | string(200)? | always null coming out of import; purely organizer-editable via the full row edit |
| ErrorMessage | string(1000)? | present for `StyleMismatch`/`CategoryMismatch`/`Invalid`; null once resolved |

These two entities are staging data only — never referenced outside the Import slice. On
consolidation (FR-013), every `Valid` row becomes a `Participant` (matched by email within the
competition — an existing row's Name/AcceMemberNumber/DateOfBirth/Phone are updated from the row,
last-import-wins; otherwise a new row is created) + `BeerEntry` (with a generated unique
`BlindCode` and `CompetitionCategoryId` set from `ResolvedCompetitionCategoryId`); `Excluded` rows
are simply skipped.

**Revalidation** (FR-054, `POST .../imports/beers/{importId}/revalidate`) re-runs category/style/allow-
list resolution for every row currently `Valid`/`StyleMismatch`/`CategoryMismatch`/
`CategoryStyleMismatch` (categories can change after staging: one that keeps its name keeps its id, FR-250, but a
removed or renamed one leaves a previously-resolved `CompetitionCategoryId` pointing at a deleted id). Per row: if the currently-resolved
category id still exists it is kept, otherwise it is re-matched by the row's raw `CategoryText`;
same for style by `ResolvedStyleCode`/`StyleText`; the two are then cross-checked against the
current `CompetitionCategoryStyle` allow-list. `Invalid` and `Excluded` rows are skipped (their
failure/exclusion is unrelated to category/style state). No-op (returns the batch unchanged) once
`BeerImportBatch.Status` is `Consolidated`.

### JudgeImportBatch *(slice-owned staging area, src/Modules/BirraPoint.Organization/Domain — added US14/FR-055)*

Mirrors `BeerImportBatch` exactly, same semantics (`contracts/judge-import-file.md` §Semantics): at
most one `Pending` batch per competition, a new upload discards the prior unconsolidated one.

| Field | Type | Constraints |
|-------|------|-------------|
| Id | Guid | PK |
| CompetitionId | Guid | FK → Competition |
| Status | enum `JudgeImportBatchStatus` | `Pending` \| `Consolidated`; **at most one `Pending` batch per competition** (partial unique index on `Status = 'Pending'`) |

### JudgeImportRow *(slice-owned staging area, src/Modules/BirraPoint.Organization/Domain — added US14/FR-055)*

Mirrors the judge-roster `.xlsx` column set 1:1 (`contracts/judge-import-file.md`). Simpler than
`BeerImportRow`: no catalog resolution happens for any judge-roster field, so there is no
mismatch/unresolved-reference status — only whether the two required fields are present.

| Field | Type | Constraints |
|-------|------|-------------|
| Id | Guid | PK |
| JudgeImportBatchId | Guid | FK → JudgeImportBatch; **unique (JudgeImportBatchId, RowNumber)** |
| RowNumber | int | 1-based position among the file's data rows (excludes the header row) |
| Status | enum `JudgeImportRowStatus` | `Valid` \| `Invalid` \| `Excluded` — `Invalid` when `Name` or `Email` is missing/malformed (FR-056); `Valid` and `Excluded` never block consolidation, `Invalid` does (FR-056) |
| Name | string(200)? | raw parsed "Nombre y apellidos" cell, may be null/malformed when Status = `Invalid` |
| Email | string(320)? | raw parsed "Correo electrónico" cell |
| BjcpRank | string(100)? | raw parsed "Rango BJCP" cell |
| BjcpId | string(50)? | raw parsed "BJCP ID" cell, stored verbatim (incl. the `Pte` placeholder) |
| PreferredCategory | string(200)? | raw parsed "Categoría preferida" cell |
| Preferences | string(2000)? | raw parsed "Preferencias" cell, stored verbatim as plain text (never interpreted as markup — R-20) |
| ErrorMessage | string(1000)? | present for `Invalid`; null once resolved |

On consolidation (FR-057), every `Valid` row upserts a `Judge` (matched by email within the
competition — an existing row's `BjcpRank`/`BjcpId`/`PreferredCategory`/`Preferences` are updated
from the row, last-import-wins, same policy as `Participant` in beer-entry consolidation) +
`Invitation{Status=Pending}` if one doesn't already exist, and enqueues a `ProvisionJudgeAccount`
job (R-20); `Excluded` rows are skipped. Duplicate emails within the same file resolve to a single
upsert, reported the same way `BeerImportBatch` consolidation reports beer-entry duplicates (FR-058).

### Judge *(competition-scoped judge profile)*

| Field | Type | Constraints |
|-------|------|-------------|
| Id | Guid | PK |
| CompetitionId | Guid | FK → Competition; **unique (CompetitionId, Email)** |
| Email | string(320) | required; COI key vs `Participant` (account when both have one, else email) and `EntryCollaborator.Email` |
| KeycloakUserId | string? | set when an application is linked, or on the first visit of an organizer-added judge (verified email); unique per competition when set |
| DisplayName | string(200) | defaults to email local-part until first login |
| BjcpRank | string(100)? | *(added US14/FR-057)* free text, club vocabulary (e.g. "Certificado", "Reconocido", "Pendiente de Rango") — not a controlled catalog |
| BjcpId | string(50)? | *(added US14/FR-057)* stored verbatim; observed formats include `E####`, bare numeric, and the placeholder `Pte` ("not yet assigned") — never parsed or validated |
| PreferredCategory | string(200)? | *(added US14/FR-057)* free text; informational only, not cross-checked against this competition's `CompetitionCategory` names (spec.md Assumptions) |
| Preferences | string(2000)? | *(added US14/FR-057)* free-text notes (table-mate requests, availability, aversions); rendered as plain text only — never interpreted as markup, even when the source cell contains literal `<br>`-style text |

Judges created via either provisioning path — the email-list flow (FR-014) or the roster import
(FR-057) — are the same entity; `BjcpRank`/`BjcpId`/`PreferredCategory`/`Preferences` are simply
null for judges created via the simpler email-list flow, which doesn't collect them.

### JudgeProfile *(FR-216, ADR-0051)*

One row per account: `KeycloakUserId` (unique), `BjcpRank`, `BjcpId`, `PreferredCategory`, `Preferences`, with the limits of `Judge`.

### Allergy declaration *(FR-251 to FR-255, FR-260)*

Same four columns on `JudgeProfile`, `JudgeApplication` and `Judge`, all `null` when nothing is declared: `Allergens` text[] (closed list of 14),
`OtherAllergies` string(200), `AllergiesConsentAt` DateTimeOffset, `AllergiesConsentVersion` string(20). A declaration always has its consent.
Copied from the application to the judge as it is, also when empty. Health data: organizer-only, never in logs, audit, emails or messages.

### JudgeApplication *(FR-215 to FR-222, ADR-0054)*

| Field | Type | Constraints |
|-------|------|-------------|
| Id | Guid | PK |
| CompetitionId | Guid | FK → Competition; **unique (CompetitionId, KeycloakUserId)** |
| KeycloakUserId | string(255) | required |
| Email, DisplayName | string(320), string(200) | from the account when applying |
| BjcpRank, BjcpId, PreferredCategory, Preferences | as in `Judge` | copy of the profile when applying |
| Status | enum | `Pending` → `Accepted` \| `Rejected` \| `Withdrawn`; `Accepted` ↔ `Rejected` until `InEvaluation`; `Withdrawn` → `Pending` by applying again |
| SubmittedAt, DecidedAt | DateTimeOffset, DateTimeOffset? | |

A `Judge` row means an accepted judge: accepting creates or links it, rejecting deletes it (with its `Invitation`). `Judge.KeycloakUserId`
is unique per competition when set. Judges created by the organizer have no application unless they apply too; judges who applied have no
`Invitation`.

The `JudgeApplications` migration keeps the account link only in the most recently updated of two judge rows of one account in the same
competition, and recalculates `NotValidForBos` for `Draft` and `Active` competitions only.

### Invitation

| Field | Type | Constraints |
|-------|------|-------------|
| Id | Guid | PK |
| JudgeId | Guid | FK → Judge |
| Status | enum | `Pending` \| `Sent` \| `Failed` |
| Attempts | int | default 0 |
| LastError | string? | last SMTP failure |
| SentAt | DateTimeOffset? | |
| SendQueuedAt | DateTimeOffset? | *(added FR-140, #151)* set when an invitation email is queued (`Notify`, per-judge resend); cleared on `Sent` and on the final failed attempt. Notify queues only `Pending` invitations with `SendQueuedAt` null, under the competition row lock, so overlapping notifies never double-send. The `organization.send-invitation` message carries this stamp (`queuedAt`, truncated to whole microseconds); the consumer sends only while the stamp equals the current value, so a resend makes older in-flight messages no-ops. Not exposed by the API. |

Background work (FR-134, ADR-0047): the provisioning and invitation steps below run as the module-internal messages
`organization.provision-judge-account` and `organization.send-invitation` ([integration-events.md §Background
messages](./contracts/integration-events.md#background-messages)); "enqueue a job" means "publish that message
through the shared outbox". Every failed send attempt sets `Failed`, increments `Attempts` and stores `LastError`
(written outside the rolled-back attempt), as before.

**Behavior change (Session 2026-08-02, R-20)**: `Pending` no longer auto-progresses to `Sent`
shortly after `Judge` creation. Both provisioning paths (FR-014, FR-057) create the `Judge` +
`Invitation{Status=Pending}` row and enqueue a `ProvisionJudgeAccount` job (creates the Keycloak
account only, no email); `Status` stays `Pending` until the organizer's explicit "Notify judges"
action (FR-059) enqueues `SendInvitation` for every `Pending` judge in the competition, which sends
the email and transitions to `Sent`/`Failed` exactly as it does today. The existing per-judge
resend (`POST .../judges/{judgeId}/invitation`) is unchanged and still applies after a `Failed` or
already-`Sent` invitation.

### TastingTable

| Field | Type | Constraints |
|-------|------|-------------|
| Id | Guid | PK |
| CompetitionId | Guid | ref → Competition (id only) |
| Name | string(100) | required; unique (CompetitionId, Name) |
| State | enum `TableState` | `Open` \| `Closed` |
| OrderFixedByJudgeId | Guid? | ref → Judge (id only); null until order fixed |
| OrderFixedAt | DateTimeOffset? | null until order fixed |
| ClosedAt | DateTimeOffset? | |

**Invariants:** order fix is one-shot (second attempt → 409, Clarification Q1 / US6-4);
`Closed` requires: every (judge × sample) evaluation submitted **and** zero open
`DiscrepancyAlert` (FR-032/FR-033); `Closed` is terminal.

### TableJudge

| Field | Type | Constraints |
|-------|------|-------------|
| TastingTableId | Guid | composite PK, FK → TastingTable |
| JudgeId | Guid | composite PK, ref → Judge (id only) |
| RemovedAt | DateTimeOffset? | set on live removal (FR-039); rows are never hard-deleted once evaluations exist |

**COI invariant (FR-017, FR-248):** insert rejected if the judge is the participant of any `TableSample` entry at this
table (same account when both have one, else same email) or their email is one of its collaborators — checked
transactionally at assignment.

### TableSample

| Field | Type | Constraints |
|-------|------|-------------|
| TastingTableId | Guid | composite PK, FK → TastingTable |
| BeerEntryId | Guid | composite PK, ref → BeerEntry (id only); an entry belongs to at most one table: **unique (BeerEntryId)** |
| SequenceOrder | int? | null until order fixed; then 1..M, unique (TastingTableId, SequenceOrder) |

### Evaluation

| Field | Type | Constraints |
|-------|------|-------------|
| Id | Guid | PK |
| TastingTableId | Guid | FK → TastingTable |
| JudgeId | Guid | ref → Judge (id only) |
| BeerEntryId | Guid | ref → BeerEntry (id only); **unique (JudgeId, BeerEntryId)** — idempotency backstop (FR-029, R-07) |
| AromaScore | int | 0–12 |
| AppearanceScore | int | 0–3 |
| FlavorScore | int | 0–20 |
| MouthfeelScore | int | 0–5 |
| OverallScore | int | 0–10 |
| AromaComment … OverallComment | string(2000) ×5 | each required, min length 20 (FR-025) |
| DescriptorsJson | string? (`jsonb`) | Session 2026-09-21, FR-063 — optional, serialized `EvaluationDescriptorsDto` (see below); never feeds Total/caps |
| FeedbackComment | string?(4000) | Session 2026-09-21, FR-063 — optional holistic free-text, distinct from the five section comments |
| Total | int | **computed column** = sum of the five scores (never client-supplied, FR-024) |
| Status | enum `EvaluationStatus` | `Confirmed` \| `PendingConsensus` |
| SubmittedAt | DateTimeOffset | required |

**DescriptorsJson shape (FR-063, ADR-0015)** — `EvaluationDescriptorsDto`
(`src/BirraPoint.Contracts/Judging/Dtos/EvaluationDescriptorsDto.cs`), camelCase on the
wire and in storage (`JsonSerializerDefaults.Web`). Every field below is independently optional;
none of it feeds `Total` or the FR-023 caps.

| Section | Fields |
|---------|--------|
| `appearance` | `color` (closed list: Yellow/Golden/Amber/Copper/Brown/Black/Other) + `colorOther` (free text) + `colorInappropriate` (bool); `clarity` (Clear/Hazy/Opaque) + `clarityInappropriate`; `foam` (White/Ivory/Beige/Tan/Brown/Other) + `foamOther` + `foamInappropriate`; `retention` (int 0–100, continuous) + `retentionInappropriate`; `texture` (free text); `notes` (free text) |
| `aroma` | `malt`/`hops`/`fermentation` (int 0–3, discrete 4-stop intensity — Nada/Bajo/Medio/Alto) + `maltInappropriate`/`hopsInappropriate`/`fermentationInappropriate` (bool) |
| `flavor` | `malt`/`hops`/`bitterness`/`fermentation` (int 0–3) + `maltInappropriate`/`hopsInappropriate`/`bitternessInappropriate`/`fermentationInappropriate`; `balance` (int 0–100, continuous, Lupulado↔Maltoso) + `balanceInappropriate`; `finish` (int 0–100, continuous, Seco↔Dulce) + `finishInappropriate` |
| `mouthfeel` | `body`/`carbonation`/`alcoholWarmth`/`creaminess`/`astringency` (int 0–3) + `bodyInappropriate`/`carbonationInappropriate`/`alcoholWarmthInappropriate`/`creaminessInappropriate`/`astringencyInappropriate` (bool); `notes` (free text) |
| `overall` | `classicExample`/`defects`/`vitality` (int 0–100, continuous — Ejemplo clásico↔No acorde al estilo / Sin defectos↔Defectos significativos / Maravillosa↔Sin vida) + `classicExampleInappropriate`/`defectsInappropriate`/`vitalityInappropriate` (bool) |
| `offFlavors` | string list, each a member of a fixed 20-term closed list (`EvaluationDescriptorCatalog.OffFlavorTerms`) |

Every closed-list field (`color`, `clarity`, `foam`, each `offFlavors` entry) is validated against
its catalog by `EvaluationDescriptorsDtoValidator`, shared (not duplicated) by
`SubmitEvaluationCommandValidator`/`CorrectEvaluationCommandValidator` — see ADR-0015 for why this
one departs from this codebase's usual per-command validation-rule duplication.

**Lifecycle (Clarifications Q2 + FR-030/FR-031/FR-034):**

```text
(client draft — never on server)
        │ submit
        ▼
 PendingConsensus ◄──► adjusted via open DiscrepancyAlert only
        │ all totals within 7
        ▼
    Confirmed ──(table close)──► read-only for judges (state unchanged; lock derived
                                  from TastingTable.State = Closed)
```

Terminology: the spec's "held as provisional" state is `PendingConsensus` here and in the API
contract. Submission with no >7 divergence goes directly to `Confirmed`. Judge mutation rules:
- `INSERT`: only own evaluation, own open table, competition `InEvaluation`, sample is the next
  in sequence (FR-022).
- `UPDATE`: only while an open `DiscrepancyAlert` covers this evaluation's (table, entry) and the
  judge is involved.
- Anything else → 409 ProblemDetails.

### DiscrepancyAlert

| Field | Type | Constraints |
|-------|------|-------------|
| Id | Guid | PK |
| TastingTableId | Guid | FK → TastingTable |
| BeerEntryId | Guid | ref → BeerEntry (id only); **unique open alert per (TastingTableId, BeerEntryId)** (partial unique index on Status = Open) |
| Status | enum | `Open` \| `Resolved` |
| CreatedAt / ResolvedAt | DateTimeOffset / ? | |

Involved judges are derived at read time: every judge whose total for the entry differs by > 7
points from any other submitted total (spec edge case: ≥3 judges).

### DispatchJob *(removed, #151)*

The R-06 background queue is gone (FR-134, FR-142, ADR-0047). Migration `DropLegacyJobs` drops `jobs."DispatchJobs"`
and the `jobs` schema; it fails while a row is `Pending` or `Running`. Dispatch status lives in §ResultsPipeline and
§ResultEmailDelivery.

### ResultsPipeline *(Publication, added FR-137/FR-139, #151)*

One row per finalized competition; where the results pipeline stands. Created by the `organization.competition-finalized`
consumer, advanced by the `publication.generate-pdfs` and `publication.bundle-zip` consumers. `GET .../results/archive`
answers `202 { status }` with `ArchiveStatus` (`Pending` when no row exists).

| Field | Type | Constraints |
|-------|------|-------------|
| CompetitionId | Guid | PK; ref → Competition (id only, no FK) |
| SheetsStatus | enum (text) | `Pending` \| `Running` \| `Completed` \| `Failed` |
| ArchiveStatus | enum (text) | same values; the archive starts only after `SheetsStatus = Completed` |
| PendingRefreshEntryIds | uuid[] | default empty; entries corrected (FR-083) before the archive was built. The refresh consumer appends under a row lock (`FOR UPDATE`) while `ArchiveStatus != Completed`; the archive consumer, under the same lock, publishes one refresh per entry and clears the list when it completes |
| CreatedAt / UpdatedAt | DateTimeOffset | |

### ResultEmailDelivery *(Publication, added FR-137, #151)*

One row per competition and participant; the per-participant status of `GET .../dispatch` (replaces the
`SendResultEmail` job row). Rows are created `Pending` by the archive consumer, which publishes one
`publication.send-result-email` per new row.

| Field | Type | Constraints |
|-------|------|-------------|
| Id | Guid | PK |
| CompetitionId | Guid | ref → Competition (id only); unique together with `ParticipantId` |
| ParticipantId | Guid | ref → Participant (id only) |
| Status | enum (text) | `Pending` → `Running` → `Completed` (terminal); a failed attempt returns to `Pending`, the final one sets `Failed`; `Failed` → `Pending` only via `POST .../dispatch/retries` (attempts reset, new message) |
| Attempts | int | failed attempts of the current round (written outside the rolled-back attempt, ADR-0047) |
| LastError | string? | truncated to 2000 chars |
| SentAt | DateTimeOffset? | |
| CreatedAt / UpdatedAt | DateTimeOffset | |

### GeneratedScoreSheet / ResultsArchive *(US10 — added during implementation)*

Neither entity was in the original design pass; added when implementing US10 revealed no blob/file
storage was ever decided anywhere in this stack (`plan.md`'s Storage section is Postgres +
IndexedDB only). PDF and ZIP bytes are stored directly in Postgres (`bytea`) — the only durable
medium this stack has, consistent with Postgres being the server of record.

| Field | Type | Constraints |
|-------|------|-------------|
| **GeneratedScoreSheet** | | one row per `BeerEntry`, upserted on regeneration |
| Id | Guid | PK |
| BeerEntryId | Guid | ref → BeerEntry (id only); unique (upsert key) |
| PdfBytes | bytea | rendered by `ScoreSheetDocument` (QuestPDF) |
| GeneratedAt | DateTimeOffset | |
| **ResultsArchive** | | one row per `Competition`, upserted on regeneration |
| Id | Guid | PK |
| CompetitionId | Guid | ref → Competition (id only); unique (upsert key) |
| ZipBytes | bytea | `/CompetitionName/ParticipantID/Style_BlindCode.pdf` hierarchy (FR-040) |
| GeneratedAt | DateTimeOffset | |

### AuditLog

Provided by the `BuildingBlocks.Audit` block (ADR-0035) and mapped by `AuditDbContext`; entries commit in the
writing module's transaction (shared connection, FR-096).

| Field | Type | Constraints |
|-------|------|-------------|
| Id | Guid | PK |
| ActorUserId | string | Keycloak subject |
| Action | string(100) | e.g. `EvaluationCorrected`, `JudgeRemoved`, `TableClosed`, `StateChanged` |
| EntityType / EntityId | string(100) / string(50) | target reference |
| DataJson | jsonb | before/after payload (FR-035, FR-039) — MUST NOT log evaluation comment bodies beyond diffs; never logs credentials |
| OccurredAt | DateTimeOffset | |

### Messaging tables *(integration events, FR-122–FR-128, ADR-0045)*

Owned by MassTransit (EF Core outbox, mapped in the shared `MessagingDbContext` in `BirraPoint.Common` with
`AddInboxStateEntity`, `AddOutboxStateEntity`, `AddOutboxMessageEntity`; own migrations); their columns are the
library's and are not redefined here. Message types and payloads:
[contracts/integration-events.md](./contracts/integration-events.md).

| Schema | Tables | Role |
|---|---|---|
| `messaging` | `OutboxMessage`, `OutboxState`, `InboxState` | one bus outbox for every module's publishes; inbox for every consumer |
| `transport` | library-managed | SQL transport queues, topics and messages, including `_error` and `_skipped` queues |

The outbox row commits in the publishing module's transaction (shared unit of work, FR-096); the inbox row commits with the consumer's effect.
Inbox rows are kept for the duplicate-detection window (default 30 d).

The ADR-0042 tables `OutboxMessages`/`InboxMessages` no longer exist: the `DropLegacyOutbox` migrations (Organization,
Judging, Publication) dropped them, and refuse to run while any `OutboxMessages` row is `Pending` or `Delivering` (FR-128).

## Anonymity boundary (BR-01 / FR-019 — structural enforcement)

Judge-facing read models are built exclusively from this projection and MUST live in a dedicated
set of DTOs that have no properties for entrant data. They live under `src/Modules/BirraPoint.Judging/TastingOrder/`: `JudgeSampleDto` in `Shared/Dtos/`, the table summary as `GetMyTables/Response.cs` and the table member as `GetTableJudges/Response.cs`:

```text
JudgeSampleDto { BeerEntryId, BlindCode, StyleCode, StyleName, SequenceOrder?, EvaluationStatus, EntryInstructions? }
```

`BeerName`, `Participant.*`, `EntryCollaborator.*` are never referenced by any judge-facing
query. `EntryInstructions` is the one deliberate exception to this boundary (import-file.md) —
free text the organizer enters per entry, alongside BlindCode/StyleCode. Contract tests assert the
serialized payloads contain none of the entrant fields, while still surfacing EntryInstructions.

## Client-side stores (Dexie / IndexedDB — R-08)

| Store | Key | Contents |
|-------|-----|----------|
| `drafts` | `beerEntryId` | in-progress sheet fields; written ≤300 ms after each change (SC-003); deleted on successful submit |
| `outbox` | `idempotencyKey` | submitted-but-unsynced evaluation payloads + attempt metadata; replayed per R-08. Secondary index on `tastingTableId` — the judge-removal flow looks up "outbox items for this table" when a judge is removed |

Client stores are caches, never sources of truth; a device wipe loses only unsynced work, which
the UI surfaces via the offline badge (FR-027).

## Relationship overview

Module ownership (ADR-0033/0034): Catalog = `BjcpStyle`; Organization = organizers, competitions, categories, participants, entries, judges, invitations, import staging; Judging = tables, table judges, samples, evaluations, discrepancy alerts; Publication = generated score sheets, results archive; shared kernel = `DispatchJob`; `AuditLog` comes from `BuildingBlocks.Audit` (ADR-0035).

```text
Organizer 1─* Competition (OrganizerId, additive alongside the existing CreatedByUserId claim check)
Competition 1─* Participant 1─* BeerEntry *─1 BjcpStyle
Participant 1─* EntryPayment 1─* BeerEntry (only with a price)
Competition 1─* CompetitionCategory 1─* CompetitionCategoryStyle *─1 BjcpStyle (style in ≤1 category per competition)
Competition 1─* BeerImportBatch 1─* BeerImportRow (staging; consolidates into Participant/BeerEntry/EntryCollaborator)
Competition 1─* JudgeImportBatch 1─* JudgeImportRow (staging; consolidates into Judge — added US14/FR-055)
Competition 1─* Judge 1─* Invitation
Competition 1─* TastingTable 1─* TableJudge *─1 Judge
TastingTable 1─* TableSample *─1 BeerEntry (entry in at most one table)
TastingTable 1─* Evaluation *─1 Judge ; Evaluation *─1 BeerEntry
TastingTable 1─* DiscrepancyAlert *─1 BeerEntry
Competition 1─1 ResultsArchive
BeerEntry 1─1 GeneratedScoreSheet
BeerEntry 1─* EntryCollaborator
```
