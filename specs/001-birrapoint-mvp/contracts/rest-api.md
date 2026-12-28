# REST API Contract: BirraPoint MVP

**Base path**: `/api/v1` · **Auth**: Bearer JWT (Keycloak) on every endpoint — deny-by-default;
role requirement listed per endpoint. · **Errors**: RFC 7807 `application/problem+json` with
stable `type` URNs (see [Error catalog](#error-catalog)). · **OpenAPI**: served at `/openapi` by
the running API; this document is the source contract.

Conventions: `404` for resources outside the caller's scope (never reveal existence);
`400` for validation failures (field map in `errors`); `409` for domain/state conflicts.

## Catalog

| Method & Path | Role | Description |
|---|---|---|
| `GET /styles` | any authenticated | BJCP 2021 catalog, lightweight (import matching / searchable picker). `200` → `[{ code, name, categoryNumber, categoryName }]` |
| `GET /styles/{code}` | any authenticated | Full BJCP 2021 style detail incl. vital statistics and guide description, for the judge-facing evaluation-sheet reference panel (FR-049). `200` → `{ code, name, categoryNumber, categoryName, vitalStatistics: { ogLow, ogHigh, fgLow, fgHigh, ibuLow, ibuHigh, srmLow, srmHigh, abvLow, abvHigh }, description: { overallImpression, aroma, appearance, flavor, mouthfeel, comments, history, characteristicIngredients, styleComparison, entryInstructions, commercialExamples: [], tags: [] } }`. `404` if code not in catalog. |

## Competitions

| Method & Path | Role | Description |
|---|---|---|
| `POST /competitions` | ORGANIZER | Create draft. Body: `{ name, venue, startDate, endDate, description?, logoUrl?, entryLimit?, registrationStart?, registrationEnd?, pricePerBeerCents? }` → `201` `{ id, state: "Draft", … }`. `400` on missing required field / endDate < startDate / registrationEnd < registrationStart / a price outside 50 to 50000 (euro cents). Zero or no price means free and is returned as `null`. A price needs an account that can charge → `409 payment-account-required` (FR-289, FR-290). |
| `GET /competitions` | ORGANIZER | Own competitions summary list (US13): `[{ id, name, venue, startDate, endDate, state, slug }]`, `state` one of `Draft`\|`Active`\|`InEvaluation`\|`Finalized` (FR-050). Already implemented; the organizer dashboard is its first consumer. `slug` is `null` while `Draft` and never changes once set (FR-184). |
| `GET /competitions/{id}` | ORGANIZER | Full detail, incl. `slug` (`null` while `Draft`). |
| `PUT /competitions/{id}` | ORGANIZER | Update wizard data. Allowed in `Draft`/`Active` only → else `409 invalid-state-transition`. While `Active`, clearing `registrationStart` or `registrationEnd` → `409 publication-incomplete` (FR-185). A full replace: leaving `pricePerBeerCents` out removes the price. A new or different price needs an account that can charge → `409 payment-account-required`, and any change of price is refused while a beer is registered or waiting for payment → `409 price-locked` (FR-291). |
| `POST /competitions/{id}/state` | ORGANIZER | Body: `{ target: "Active" \| "InEvaluation" \| "Finalized" }`. Forward-only, skip-free (FR-006) → `409 invalid-state-transition` otherwise. `Finalized` additionally requires all tables closed → `409 tables-still-open` (lists open table ids). On success `200 { state }`; `Finalized` enqueues the dispatch pipeline (FR-036). Already implemented; the organizer dashboard's advance-state action (FR-051) is its first UI consumer. `Active` publishes the competition (FR-182/FR-184): it assigns the slug and needs a registration window and a category with at least one style → `409 publication-incomplete` `{ missing: ["registrationStart" \| "registrationEnd" \| "categories"] }` otherwise, listing every missing item (FR-183). With a price it also needs an account that can charge → `409 payment-account-required` (FR-290). |
| `GET /competitions/{id}/categories` | ORGANIZER | Organizer-defined categories grouping the BJCP styles allowed for this competition (FR-052, wizard step 3). `200` → `{ categories: [{ id, name, displayOrder, styleCodes: [] }] }`, ordered by `displayOrder`. `404` if not found/not owned. |
| `PUT /competitions/{id}/categories` | ORGANIZER | Full replace of the competition's categories (same "PUT replaces everything" convention as `PUT /competitions/{id}`). Body: `{ categories: [{ name, displayOrder, styleCodes: [] }] }` → `200` same shape as GET, with server-generated `id`s; a category that keeps its name keeps its `id` (FR-250). Removing a category or style that has beers → `409 category-in-use`. A style code may appear in **at most one** category per competition (DB-enforced unique index, also validated at the API boundary) — not every BJCP style needs to be assigned to a category; an unassigned style is simply not allowed in this competition. `400` on: empty `categories`, no style assigned anywhere in the payload, duplicate category name, duplicate/unknown style code. `404` if not found/not owned. `409 invalid-state-transition` outside `Draft`/`Active` (same gate as `PUT /competitions/{id}`). |

## Beer Entry Import

*(Routes live under `/imports/beers`; they replaced the older `/imports` paths, ADR-0032. The judge-roster import is `/imports/judges`, below.)*

| Method & Path | Role | Description |
|---|---|---|
| `POST /competitions/{id}/imports/beers` | ORGANIZER | Multipart `.xlsx` upload of the ACCE club format (schema: [import-file.md](./import-file.md)). Competition must be `Draft`/`Active` (`409 invalid-state-transition` otherwise). → `201` `{ importId, rows: [{ rowNumber, status: "Valid" \| "StyleMismatch" \| "CategoryMismatch" \| "CategoryStyleMismatch" \| "Invalid", data, error? }] }` where `data` is the full editable row shape (participant name/email/ACCE#/DOB/phone, category, style, submittedAt, abvPercent, brew/bottling dates, malts/hops/yeast/other, entryInstructions, beerName). `CategoryStyleMismatch` (FR-053): style is BJCP-valid but not assigned to the resolved category under this competition's FR-052 configuration. Malformed/empty file → `400 invalid-import-file`. A prior unconsolidated batch for the competition is discarded (single active batch). |
| `GET /competitions/{id}/imports/beers/{importId}` | ORGANIZER | Current row states — `status` may additionally be `Excluded` for rows resolved via the exclude action (see below). |
| `POST /competitions/{id}/imports/beers/{importId}/revalidate` | ORGANIZER | FR-054: re-runs category/style/allow-list resolution for every row that isn't `Invalid`/`Excluded`, against the competition's *current* categories and style assignments — lets the organizer fix categories/styles in the wizard's step 3 and pick back up without re-uploading. Same response shape as `GET`. No-op once the batch is `Consolidated`. |
| `PUT /competitions/{id}/imports/beers/{importId}/rows/{rowNumber}` | ORGANIZER | Full-replace edit of the row's `data` shape (see above) — `competitionCategoryId` (if given) must belong to this competition, `styleCode` (if given) must exist in the BJCP 2021 catalog, either failing → `400 invalid-import-file`. `status` recomputes to `Valid` once a well-formed `participantEmail`, `competitionCategoryId`, and `styleCode` are all present *and* the style is assigned to that category (FR-053), `CategoryStyleMismatch`/`Invalid` otherwise. Rejected with `400 invalid-import-file` on an already-`Excluded` row (terminal). |
| `POST /competitions/{id}/imports/beers/{importId}/rows/{rowNumber}/exclude` | ORGANIZER | One-way: sets `status: "Excluded"`, terminal for the row (no longer editable). |
| `POST /competitions/{id}/imports/beers/{importId}/consolidate` | ORGANIZER | `409 unresolved-import-rows` while any row is `StyleMismatch`/`CategoryMismatch`/`CategoryStyleMismatch`/`Invalid` (FR-011). `409 invalid-state-transition` if the batch was already consolidated (no re-consolidation). On success `200` `{ imported, excluded, entries: [{ id, blindCode, styleCode }] }` — blind codes generated here (FR-013); `excluded` counts `Excluded` rows. A row's `participantEmail` matching an existing Participant within this same competition updates that Participant's fields (last-import-wins) instead of creating a duplicate. |

## Entries (organizer)

| Method & Path | Role | Description |
|---|---|---|
| `GET /competitions/{id}/entries` | ORGANIZER | Every entry in the competition with its current table assignment — feeds the table-setup UI's "Unassigned" column. `200` → `[{ id, blindCode, styleCode, styleName, abvLow, abvHigh, abvPercent, beerName, notValidForBos, tastingTableId, tastingTableName, competitionCategoryName, bjcpCategoryNumber, bjcpCategoryName }]`; `abvLow`/`abvHigh` are the BJCP style's declared ABV range (catalog-sourced, may both be `null` — some styles, e.g. historical ones, have no declared range), `abvPercent` is this entry's actual submitted ABV (required at import, never `null`); `tastingTableId`/`tastingTableName` are `null` until the entry is assigned via `POST`/`PUT .../tables`. `competitionCategoryName` is the organizer-defined category from wizard step 3 (`null` for entries created outside the import flow); `bjcpCategoryNumber`/`bjcpCategoryName` are the BJCP taxonomy's own category for `styleCode` (e.g. `"21"`/`"IPA"`), an independent axis from `competitionCategoryName`. They are typed nullable defensively but are not reachable as `null`: `BeerEntry.StyleCode` is a required, non-nullable FK to the catalog with `OnDelete(Restrict)`, so an entry whose style has no catalog row cannot exist — clients need not branch on it. Organizer-only, so unlike judge-facing DTOs this includes `beerName` (no BR-01 concern). |

## Judges

| Method & Path | Role | Description |
|---|---|---|
| `POST /competitions/{id}/judges` | ORGANIZER | Body: `{ emails: [string] }`. Creates missing profiles and enqueues `ProvisionJudgeAccount` per new judge (Keycloak account created in the background, no email sent — Session 2026-08-02/R-20, supersedes the originally-automatic `SendInvitation` enqueue). → `201` `{ created: [{ id, email }], skipped: [{ email, reason: "duplicate-in-list" \| "already-registered" \| "has-application" }] }` (FR-014/FR-015). `has-application`: the address belongs to a `Pending` or `Rejected` application of this competition and to no judge; nothing is created, the organizer decides on the application (FR-220). |
| `GET /competitions/{id}/judges` | ORGANIZER | `[{ id, email, displayName, bjcpRank, bjcpId, preferredCategory, preferences, allergies, invitationStatus, attempts, lastError, sentAt }]`. `allergies` as in §Judge applications; `null` means that nothing was declared, not that there are none (FR-258). `invitationStatus` is `null` for judges who applied themselves. The four roster fields are `null` for judges created via the plain email-list flow above. |
| `PUT /competitions/{id}/judges/{judgeId}` | ORGANIZER | Correct a judge's email before first login (edge case: bounced invitation). Body: `{ email }`. Re-validates uniqueness (FR-015), updates the Keycloak account. `allergies` in the answer is `null`: a judge without an account has declared none. `409 judge-already-active` once the judge has authenticated. *(FR-082)* In the same transaction, BOS flags (FR-018) are recomputed for the entries owned by the old and the new address, and `organization.judge-email-changed` is published ([integration-events.md](./integration-events.md)). A judge already seated at a table holding an entry they now own stays seated, and organizers get `JudgeConflictDetected` (signalr-hub.md). The response is unchanged. |
| `POST /competitions/{id}/judges/{judgeId}/invitation` | ORGANIZER | Re-send invitation to this one judge (edge case: bounced email after correction). Enqueues `SendInvitation` regardless of current `invitationStatus`. A judge who applied themselves has no invitation: `404`. |
| `POST /competitions/{id}/judges/notify` | ORGANIZER | *(added FR-059)* Enqueues `SendInvitation` for every judge in the competition whose `invitationStatus` is `Pending` — the explicit "Notify judges" action, decoupled from both provisioning paths above. → `200` `{ queued: [{ id, email }] }`. A judge already `Sent`/`Failed` is untouched by this bulk action (use the per-judge resend above for those). No-op (`queued: []`) when nothing is `Pending`. Judges that already have a queued or running `SendInvitation` job are skipped, so repeat calls never send a second invitation (FR-065). *(FR-065)* Rate-limited per organizer (default 2 calls / 30 s): beyond the limit → `429 rate-limited` with `Retry-After` (seconds), nothing enqueued. |

## Judge Roster Import

*(Routes live under `/imports/judges`; they replaced the older `/judge-imports` paths, ADR-0032.)*

*(added US14 — FR-055–FR-058. Mirrors Beer Entry Import above 1:1; same upload → correction → consolidate*
*shape, `contracts/judge-import-file.md` for the file format. On consolidation, see FR-057/R-20 —*
*profiles persist and `ProvisionJudgeAccount` is enqueued per judge; no invitation is sent here.)*

| Method & Path | Role | Description |
|---|---|---|
| `POST /competitions/{id}/imports/judges` | ORGANIZER | Multipart `.xlsx` upload (schema: [judge-import-file.md](./judge-import-file.md)). Competition must be `Draft`/`Active` (`409 invalid-state-transition` otherwise, same gate as `POST .../imports/beers`). → `201` `{ importId, rows: [{ rowNumber, status: "Valid" \| "Invalid", data, error? }] }` where `data` is `{ name, email, bjcpRank, bjcpId, preferredCategory, preferences }`. Malformed/empty file → `400 invalid-import-file`. A prior unconsolidated judge-roster batch for the competition is discarded (single active batch, same rule as beer-entry import). |
| `GET /competitions/{id}/imports/judges/{importId}` | ORGANIZER | Current row states — `status` may additionally be `Excluded` for rows resolved via the exclude action below. |
| `PUT /competitions/{id}/imports/judges/{importId}/rows/{rowNumber}` | ORGANIZER | Full-replace edit of the row's `data` shape (see above). `status` recomputes to `Valid` once `name` and `email` are both present and well-formed, `Invalid` otherwise. Rejected with `400 invalid-import-file` on an already-`Excluded` row (terminal). |
| `POST /competitions/{id}/imports/judges/{importId}/rows/{rowNumber}/exclude` | ORGANIZER | One-way: sets `status: "Excluded"`, terminal for the row. |
| `POST /competitions/{id}/imports/judges/{importId}/consolidate` | ORGANIZER | `409 unresolved-import-rows` while any row is `Invalid` (FR-056). `409 invalid-state-transition` if the batch was already consolidated. On success `200` `{ created: [{ id, email }], updated: [{ id, email }], excluded: number, skipped: [{ email, reason }] }` — `updated` covers a `Valid` row whose email matches an existing judge in this competition (last-import-wins on the roster fields, same policy as beer-entry `Participant` matching); `created`/`updated` judges each get a `ProvisionJudgeAccount` job enqueued (FR-057), no email sent — except an `updated` judge whose invitation has already left `Pending` (already `Sent`/`Failed`), which is a no-op (re-provisioning would reset a password that may already have been delivered; see R-20). `skipped` reports rows dropped as duplicate emails within the same file (FR-058, same policy/shape as `POST /competitions/{id}/judges` `skipped` — `reason: "duplicate-in-list"`); the later row's values still win on the resulting judge (last-import-wins), only earlier same-email rows are reported as skipped. A row matching a judge who applied (own account, no invitation) updates the roster fields and is listed in `updated`, but creates no invitation and requests no account (FR-224). A row whose address has a `Pending` or `Rejected` application and no judge creates nothing and is listed once in `skipped` with `reason: "has-application"` (FR-220). |

## Tables (organizer)

| Method & Path | Role | Description |
|---|---|---|
| `POST /competitions/{id}/tables` | ORGANIZER | Body: `{ name, judgeIds: [], beerEntryIds: [] }`. Competition must be `Draft`/`Active` (`409 invalid-state-transition` otherwise, same gate as `POST .../imports/beers` — data-model.md §Competition state gates). Judge and participant are compared by account when both have one, otherwise by email; collaborators by email (FR-248). COI violation → `409 conflict-of-interest` `{ conflicts: [{ judgeId, beerEntryIds }] }`, nothing persisted (FR-017). A withdrawn beer is refused like one of another competition (`400 validation`, FR-273). Success → `201`; response includes `bosFlaggedEntryIds` when FR-018 fired. |
| `PUT /competitions/{id}/tables/{tableId}` | ORGANIZER | Same body and COI semantics as `POST`; the body is the table's full desired state. `Draft`/`Active`: full replacement. `InEvaluation` (live removal, FR-039, ADR-0030): accepted only as a pure judge removal — `name` and `beerEntryIds` equal the current ones and `judgeIds` is a subset of the currently active judges; any other change → `409 invalid-state-transition`. Each omitted judge gets `RemovedAt`, access revoked, audit `JudgeRemoved`, open discrepancies re-reconciled; emits `JudgeRemoved` (+ `DiscrepancyResolved` per alert that resolves) after commit. Already-submitted evaluations stay valid. A body identical to the current state is a `200` no-op. `Finalized` → `409 invalid-state-transition`. `409 table-closed` if the table itself is closed. Concurrent PUTs on a table are serialized by a row lock. `200` → same shape as the `POST` response. The former `DELETE .../tables/{tableId}/judges/{judgeId}` no longer exists. |
| `GET /competitions/{id}/tables` | ORGANIZER | `200` → `[{ id, name, state, judges: [{ id, email, displayName }], samples: [{ beerEntryId, blindCode, styleCode, styleName, abvLow, abvHigh, abvPercent, notValidForBos, entryInstructions, competitionCategoryName, bjcpCategoryNumber, bjcpCategoryName }], progress: { submitted, total }, stats: { meanAbv, styleCount, styles } }]` (same `samples`/`stats` shape is reused by the `POST`/`PUT` responses below, alongside `bosFlaggedEntryIds`). `abvLow`/`abvHigh` per sample are the BJCP style's declared range (may both be `null`); `stats.meanAbv` is the average of the table's entries' actual `abvPercent` — not the styles' declared range — and is `null` only when the table has zero samples. `competitionCategoryName`/`bjcpCategoryNumber`/`bjcpCategoryName` per sample carry the same semantics as on `GET /competitions/{id}/entries` above. |

## Judge workspace

All endpoints below return `404` for tables/samples the caller is not assigned to. Payloads are
built exclusively from the blind projection (`JudgeSampleDto`) — see data-model.md §Anonymity.

| Method & Path | Role | Description |
|---|---|---|
| `GET /me/tables` | JUDGE | Assigned tables: `[{ tableId, name, competitionState, tableState, orderFixed, orderFixedBy? }]`. Competition must be `Active`+ (invisible in `Draft`). |
| `GET /me/tables/{tableId}/samples` | JUDGE | `[JudgeSampleDto]` = `{ beerEntryId, blindCode, styleCode, styleName, abvPercent, sequenceOrder?, evaluationStatus: "NotStarted" \| "Submitted" \| "PendingConsensus", entryInstructions? }` — `entryInstructions` is the one deliberate exception to the BR-01/FR-019 anonymity boundary alongside `blindCode`/`styleCode`; `abvPercent` is the beer's own attribute (not an entrant field), same value the organizer sees on `TableSampleDto`. |
| `GET /me/tables/{tableId}/judges` | JUDGE | Every other actively-assigned judge at the table (caller excluded), informational only: `[{ displayName, bjcpRank? }]`. Same 404 scoping as the endpoint above. |
| `POST /me/tables/{tableId}/order` | JUDGE | Body: `{ orderedBeerEntryIds: [] }` (must be a permutation of the table's samples → `400`). One-shot: `409 order-already-fixed` `{ fixedBy }` if raced (US6-4). Requires competition `Active`/`InEvaluation`. Emits `TableOrderFixed`. |
| `POST /me/tables/{tableId}/evaluations` | JUDGE | Header `X-Idempotency-Key: {competitionId}:{tableId}:{judgeId}:{entryId}`. Body: `{ beerEntryId, scores: { aroma, appearance, flavor, mouthfeel, overall }, comments: { aroma, appearance, flavor, mouthfeel, overall }, descriptors?, feedback? }`. `descriptors`/`feedback` (FR-063, Session 2026-09-21) are optional structured tasting-sheet data — see data-model.md's `EvaluationDescriptorsDto` shape table — validated (range/closed-list, when supplied) but never required and never fed into `total`/the caps. Validation (FR-023/FR-025): caps 12/3/20/5/10, comments ≥ 20 chars → `400`; an out-of-range or off-catalog `descriptors` field also → `400`. Preconditions: competition `InEvaluation` (`409 invalid-state-transition`), order fixed (`409 order-not-fixed`), sample is next in sequence (`409 out-of-sequence`), table open (`409 table-closed`). Success → `201` `{ evaluationId, status: "Confirmed" \| "PendingConsensus", total, discrepancy? }`. Idempotent replay → `200` with the stored result (R-07). |
| `PUT /me/tables/{tableId}/evaluations/{evaluationId}` | JUDGE | Allowed **only** while an open discrepancy covers it and caller is involved → else `409 evaluation-locked` (Clarification Q2). Re-runs discrepancy check; may resolve the alert. |
| `GET /me/tables/{tableId}/discrepancies` | JUDGE | Open alerts involving the caller: `[{ alertId, blindCode, totals: [{ judgeDisplayName, total, isMine, evaluationId }] }]`. `evaluationId` addresses the `PUT` above. |
| `GET /me/tables/{tableId}/close-readiness` | JUDGE | *(added FR-176)* Whether the close below would succeed now, by the same rules: `{ canClose, reasons: [{ code, blindCodes }] }`. `reasons` is empty when `canClose` is true. `code` is `evaluations-incomplete`, `order-not-fixed` (only together with the former), `discrepancy-open` or `table-closed`; `blindCodes` is empty for the codes that name no sample. Blind codes only, no judge identity. Same 404 scoping as the endpoints above. |
| `POST /me/tables/{tableId}/close` | JUDGE | Close table (FR-033). `409 evaluations-incomplete` `{ missing: [...] }` or `409 discrepancy-open` `{ blindCodes }`. Success `200`; emits `TableClosed`; permanent. |

## Monitoring & audit (organizer)

| Method & Path | Role | Description |
|---|---|---|
| `GET /competitions/{id}/progress` | ORGANIZER | Initial dashboard state: `[{ tableId, name, state, completed, expected, percent }]` (deltas then arrive via SignalR). |
| `GET /competitions/{id}/entries/{entryId}/evaluations` | ORGANIZER | Audit drill-down, read-only: full evaluations incl. judge names + consolidated mean when table closed (FR-038, FR-042). Each item also carries `descriptors?`/`feedback?` (FR-063, Session 2026-09-21) — `null` when the judge left them blank. |
| `PUT /competitions/{id}/evaluations/{evaluationId}` | ORGANIZER | Post-close correction (FR-035). Body: same scores/comments shape as judge submission, plus the same optional `descriptors`/`feedback` (FR-063); same caps/length/range validation. `scores`/`comments` are required on every correction (unchanged); `descriptors`/`feedback` are **preserve-when-absent** — omitting either leaves the judge's existing value untouched, it does not clear it (a correction of just the scores must not silently wipe unrelated tasting-sheet data). Recomputes total + consolidated mean; writes AuditLog (author, timestamp, before/after — now including `descriptorsJson`/`feedbackComment`). Allowed regardless of table state; organizer-only. |

## Results & dispatch (organizer)

| Method & Path | Role | Description |
|---|---|---|
| `GET /competitions/{id}/results/archive` | ORGANIZER | `200` ZIP stream (`/CompetitionName/ParticipantID/Style_BlindCode.pdf`, FR-040) or `202 { status }` while generation is in progress. |
| `GET /competitions/{id}/dispatch` | ORGANIZER | Per-participant email status: `[{ participantId, email, status, attempts, lastError? }]` (FR-041). |
| `POST /competitions/{id}/dispatch/retries` | ORGANIZER | Body: `{ participantIds: [] }` → re-queue failed result emails. |

## Operational endpoints

Anonymous, all environments, not routed publicly in the cloud (ADR-0028). Body is `text/plain`: `Healthy`, `Degraded` or `Unhealthy`; no details.

| Method & Path | Role | Description |
|---|---|---|
| `GET /alive` | anonymous | Liveness: `live`-tagged checks only, no DB. `200` / `503`. Used by cloud probes. |
| `GET /health` | anonymous | All checks incl. `db` (connect, 4 s timeout). `200` / `503`. Not probed in the cloud (keeps Neon awake, ADR-0025). |

## Public competitions

Anonymous, read-only, approved exception of Constitution VII. The only anonymous operations besides health and the Development-only OpenAPI
document (FR-191). Rate limited per client address: `429 rate-limited` with `Retry-After` (FR-192, ADR-0053). They never return judge,
entrant, brewer, organizer or entry data, internal ids or entry counts (FR-190).

| Method & Path | Role | Description |
|---|---|---|
| `GET /public/competitions` | anonymous | Published competitions (`Active` and later). `200` → `[{ slug, name, venue, startDate, endDate, logoUrl, registrationStart, registrationEnd, registrationState }]`, `registrationState` one of `Upcoming`\|`Open`\|`Full`\|`Closed` (FR-189). Ordered `Open`, `Upcoming`, `Full`, `Closed`, then by `startDate`. `logoUrl` is `null` unless it is an `https` address. |
| `GET /public/competitions/{slug}` | anonymous | The same fields plus `{ description, categories: [{ name, styles: [{ code, name }] }], entryLimit, pricePerBeerCents }`; the price is `null` when free (FR-292). Unknown slug → `404`, the same answer as for a competition that is not published (which has no slug). |

## Accounts

| Method & Path | Role | Description |
|---|---|---|
| `POST /me/roles` | any authenticated | Grants a role to the caller's own account (FR-197, ADR-0049). Body `{ role: "ORGANIZER" \| "JUDGE" \| "BREWER" }`, exact names. `204`, also when already held; other roles are kept. Any other value → `400 validation`. The role is in the next token, so the client must refresh it. Limited per account (10 per minute by default): `429 rate-limited` with `Retry-After`. |

## Judge applications

Accepting an application makes its judge one of the competition's judges (`GET .../judges`, table board), linking the judge the organizer had
added with the same account or email if there is one. Rejecting removes them (FR-220, FR-224), and also an organizer-added judge with the same
email and no account, even when the application was still pending. A decision is audit-logged and emailed once (FR-222).

`allergies` is `null` when nothing was declared, otherwise `{ allergens, other }`: `allergens` holds any of `Gluten`, `Crustaceans`, `Eggs`, `Fish`,
`Peanuts`, `Soybeans`, `Milk`, `Nuts`, `Celery`, `Mustard`, `Sesame`, `Sulphites`, `Lupin`, `Molluscs`, and `other` is a text of up to 200 characters
or `null`. In a request it also carries `consent: { accepted: true, version }`, and `null` or an empty one declares nothing. It is health data: no
other endpoint, hub event, integration event, email or audit entry contains it (FR-259, FR-260).

| Method & Path | Role | Description |
|---|---|---|
| `GET /competitions/by-slug/{slug}/judge-application` | JUDGE | What the form needs. `200` → `{ competitionName, registrationState, canApply, profile: { bjcpRank?, bjcpId?, preferredCategory?, preferences?, allergies }, allergiesConsentVersion, application?: { id, status, selectionClosed, submittedAt, decidedAt? } }`. `selectionClosed` means the same as in `GET /me/judge-applications`. `profile` is the account's last data. Unknown slug → `404`. |
| `POST /competitions/by-slug/{slug}/judge-applications` | JUDGE | Body: the four profile fields and `allergies`, all optional. `400 validation` with the keys `allergies.allergens`, `allergies.other`, `allergies.consent.accepted` and `allergies.consent.version` for an unknown or repeated allergen, a long text, missing consent or an outdated text. → `201` `{ id, status }`, `Pending`, or `Accepted` when the organizer had already added this person (same account, or same verified email with no account); an application born accepted sends no email and leaves no audit record. Also sends a withdrawn application again. `409 registration-closed` unless `Open` or `Full`, `409 already-applied`. |
| `GET /me/judge-applications` | JUDGE | `[{ id, competitionName, competitionSlug, status: "Pending" \| "Accepted" \| "Rejected" \| "Withdrawn", selectionClosed, submittedAt, decidedAt?, allergies, allergiesEditable }]`, newest first. `allergiesEditable` is true while `Pending` or `Accepted` and the evaluation has not started. |
| `PUT /me/judge-applications/{id}/allergies` | JUDGE | Body: `{ allergies }`, with consent as above → `204`. Replaces the declaration of the application, of its judge when accepted and of the account; `null` or empty clears it. `409 selection-frozen` from `InEvaluation` on, `409 invalid-state-transition` when `Rejected` or `Withdrawn`, `400 validation` as when applying. Another person's → `404`. |
| `POST /me/judge-applications/{id}/withdraw` | JUDGE | `204`. `409 invalid-state-transition` unless `Pending`. Another person's → `404`. |
| `GET /competitions/{id}/judge-applications` | ORGANIZER | `[{ id, displayName, email, bjcpRank, bjcpId, preferredCategory, preferences, allergies, status, submittedAt, decidedAt }]`. `allergies` is always `null` while `Rejected` or `Withdrawn`, whatever was declared (FR-256). |
| `POST /competitions/{id}/judge-applications/{applicationId}/decision` | ORGANIZER | Body `{ decision: "Accepted" \| "Rejected" }` → `204`; repeating the current decision changes nothing and sends no email. `409 selection-frozen` from `InEvaluation` on, `409 judge-seated` with `tables: [{ id, name }]`, `409 invalid-state-transition` when withdrawn, or when accepting an address that an accepted judge of another account already uses (nothing changes; the `detail` says so). |

## Brewer registration

No endpoint here returns a blind code, a table or the Best of Show mark (FR-245, FR-265).

| Method & Path | Role | Description |
|---|---|---|
| `GET /competitions/by-slug/{slug}/entry-form` | BREWER | What the form needs. `200` → `{ competitionName, registrationState, categories: [{ id, name, styles: [{ code, name }] }], placesLeft, beersLeft, limits, consentVersion, email, pricePerBeerCents, paymentsPaused, brewer: { fullName?, acceMemberNumber?, dateOfBirth?, phone? } }`. `paymentsPaused` is true while a competition with a price has an account that cannot charge (FR-298). `placesLeft` is `null` without an entry limit; `beersLeft` is the brewer's own margin up to 10; `limits` is `{ fullName, acceMemberNumber, phone, beerName, malts, hops, yeast, otherIngredients, entryInstructions, collaboratorEmail, collaboratorsPerBeer, abvMin, abvMax }`: maximum lengths, collaborators per beer and the alcohol range. Only categories with at least one style are listed. Unknown or draft slug → `404`. |
| `POST /competitions/by-slug/{slug}/entries` | BREWER | Body `{ submissionId, brewer: { fullName, acceMemberNumber?, dateOfBirth?, phone? }, beers: [1..10 of { beerName, categoryId, styleCode, abvPercent, brewDate?, bottlingDate?, malts?, hops?, yeast?, otherIngredients?, entryInstructions?, collaboratorEmails? }], consent: { accepted: true, version }, pricePerBeerCents? }` → `201` `{ entries: [{ id, beerName, status: "Registered" }], payment: null }`. With a price: see below. All or none. The same `submissionId` again from the same account → `200` with the stored entries (one withdrawn since shows `Withdrawn`), answered before the window and limits are checked. An accepted judge's beer is not valid for Best of Show from the start (FR-226). Unknown or draft slug → `404`. `409 registration-closed` when the window is not open, `409 entry-limit-reached` with `{ scope: "competition" \| "brewer", available }`, also with no place left (`available: 0`), `409 email-not-verified` when an imported participant has the account's address and the account has not verified it, or that participant already belongs to another account (never linked again). `400 validation` also covers a category or style no longer offered, a future brewing date, bottling before brewing, more than two decimals of alcohol, more than 5 collaborators and an outdated consent version; keys are camelCase paths: `brewer.fullName`, `beers[0].styleCode`, `beers[0].collaboratorEmails[1]`, `consent.accepted`. |
| `GET /me/entries` | BREWER | The caller's beers, one item per competition, newest registration first: `[{ competitionId, competitionName, competitionSlug, canAdd, entries: [entry] }]`. `entry` is `{ id, beerName?, categoryName?, styleCode, styleName, status: "Registered" \| "Withdrawn" \| "PendingPayment" \| "Expired", payment?: { id, status, payUntil, canContinue }, lockedReason?, version, abvPercent, brewDate?, bottlingDate?, malts?, hops?, yeast?, otherIngredients?, entryInstructions?, collaboratorEmails, submittedAt }`. `lockedReason` is `null` while it can be changed, otherwise `"withdrawn"`, `"expired"`, `"registration-closed"` or `"at-table"`, the first that applies in that order. `beerName` is `null` for an imported beer without a name; saving it needs one. `canAdd` is true while registration is open with places left for the competition and the brewer. |
| `GET /me/entries/{id}` | BREWER | `200` → `{ competitionName, competitionSlug, entry, categoryId?, categories, limits }`; `categories` and `limits` as in the entry form. |
| `PUT /me/entries/{id}` | BREWER | Body: `version` and the fields of a beer as in the registration → `200` with the `entry`. Every field is replaced; the blind code stays. `409 entry-locked` with `reason`, `409 concurrent-edit` when `version` is not the current one, `400 validation` with the rules of the registration and keys such as `styleCode`. Audit-logged with the names of the changed fields only. |
| `POST /me/entries/{id}/withdraw` | BREWER | `204`, also when already withdrawn. Final. `409 entry-locked` with `reason`, which here can also be `"payment-pending"`: a beer waiting for payment is cancelled with its payment. Audit-logged. |

Under `/me/entries`, another brewer's or an unknown beer → `404`. Changes need the competition `Active`, its window open (also when full) and the
beer at no table (FR-266). A withdrawn beer counts for no limit and appears in no list, table, result or count (FR-272); only its brewer still sees it.

**With a price** (FR-293 to FR-298). `POST .../entries` creates the beers as `PendingPayment` and answers `payment: { id, checkoutUrl }`; the browser goes to
`checkoutUrl`, a page of Stripe. `pricePerBeerCents` in the body is the price the brewer saw and is never used as the amount: when it is not the current one
(absent counts as free) → `409 price-changed` with `{ pricePerBeerCents }`. `409 payments-paused` while the organizer's account cannot charge, `503
payments-unavailable` when the page cannot be opened; in both cases nothing stays reserved. The same `submissionId` again → `200` with the same payment;
`checkoutUrl` is `null` once it cannot be paid, or while another send of the form is still opening the page. A beer waiting for payment holds its place until its time limit, and is `Expired` from then on.

## Brewer payments

The caller's own payments (US70, US71). Another brewer's or an unknown payment → `404`. No answer contains an identifier of Stripe or a blind code (FR-306).

| Method & Path | Role | Description |
|---|---|---|
| `GET /me/payments/{id}` | BREWER | `200` → `{ id, competitionName, competitionSlug, status: "Pending" \| "Paid" \| "Expired" \| "Cancelled" \| "RefundDue", beers: [{ id, beerName }], pricePerBeerCents, totalCents, currency: "EUR", payUntil, canContinue }`. Reading never changes the state (FR-304). `canContinue` is true while `Pending` and before `payUntil`. |
| `POST /me/payments/{id}/checkout` | BREWER | `200` → `{ checkoutUrl }` of the page already open; the time limit does not change (FR-302). `409 payment-expired` after `payUntil`; `409 payment-not-pending` with `status` when paid, cancelled or `RefundDue`. If the page was never stored and cannot be opened: `503 payments-unavailable`, and the payment and its beers are deleted; if another request is still opening it, the same `503` with `retryable: true` and nothing is deleted. |
| `POST /me/payments/{id}/cancel` | BREWER | Closes the page and withdraws every beer of the payment → `204`, also when already cancelled or expired. `409 payment-not-pending` when it has been paid (also `RefundDue`), also if only Stripe knows it yet; `503 payments-unavailable` without changes when Stripe does not answer. Audit-logged. |

Only a notification of Stripe makes a payment `Paid` (FR-309). `RefundDue` (FR-318): it was charged, but its beers could not be registered; the organizer returns the
money by hand in Stripe, and the state does not change afterwards. In `GET /me/entries`, `payment` is present while the payment is `Pending`, `Paid` or `RefundDue`.

## Payment account

The organizer's own connected Stripe account (US65, US66). No answer contains its identifier (FR-280). `status` below is
`{ connected, detailsSubmitted, chargesEnabled }`.

| Method & Path | Role | Description |
|---|---|---|
| `GET /me/organizer/stripe` | ORGANIZER | `200` → `status`, as last stored; all `false` without an account. Never calls Stripe. |
| `POST /me/organizer/stripe/onboarding` | ORGANIZER | No body. Creates the account the first time, reuses it afterwards → `200` `{ url }`, a single-use page of Stripe. It returns to `/organizer/payments?stripe=return`, or `?stripe=expired` when the link is no longer valid. `503 payments-unavailable`; `409 email-not-verified` when the caller's email is not verified. |
| `POST /me/organizer/stripe/refresh` | ORGANIZER | No body. Reads the status from Stripe and stores it → `200` `status` plus `refreshed`: `false` when there is no account or the status could not be read from Stripe, with the last stored status. |

The two `POST` share a limit per account: `429 rate-limited`.

### Payment notifications (webhook)

| Method & Path | Role | Description |
|---|---|---|
| `POST /webhooks/stripe` | *anonymous*, signed | Called by Stripe only. Anonymous because Stripe has no session: the `Stripe-Signature` header is verified over the exact bytes of the body, at most 256 KB (`413` above it), before anything else (FR-283). `400 invalid-webhook-signature` without effects when it is missing, wrong or older than 5 minutes. `account.updated` makes the API read the account from Stripe again and store its status, once per event id. `checkout.session.completed` and `checkout.session.expired` settle the payment of that page (FR-309 to FR-318), without calling Stripe: confirmed, registered late if there is room, `RefundDue` or expired. When the account, amount or currency is not the stored one, nothing changes and it is logged. `200` without a body, also for repeated events, unknown types and accounts of no organizer. `503 payments-unavailable` when Stripe cannot be read: nothing is stored and Stripe repeats the event. |

### Simulated payments (never in production)

Mapped only with `Payments:Provider=Simulated`, which a production host refuses at startup (FR-212).

| Method & Path | Role | Description |
|---|---|---|
| `POST /simulated-payments/{checkoutId}/{outcome}` | *anonymous* | `outcome` is `paid` or `expired` → `200` `{ payload, signature }`: the notification the provider would send. It changes nothing in BirraPoint until it is posted to `/webhooks/stripe`. `404` for an unknown page. |

## Planned: self-service registration (NOT IMPLEMENTED)

Drafts for the children of issue #178 (ADR-0049 to ADR-0052). None of these endpoints exists yet. The spec of each child settles its
final shape and moves its rows to the sections above. Paths marked *anonymous* are the constitution's approved exceptions.

| Method & Path | Role | Issue | Draft |
|---|---|---|---|
| `POST /webhooks/stripe` | *anonymous*, signed | #125 | Exists (§Payment account); gains the events of the payment page. |

## Error catalog

| `type` URN (`urn:birrapoint:…`) | HTTP | Raised by |
|---|---|---|
| `validation` | 400 | any FluentValidation failure (`errors` field map) |
| `invalid-import-file` | 400 | unreadable/empty/mis-schema’d upload (beer-entry or judge-roster, `POST .../imports/beers` or `.../imports/judges`) |
| `invalid-state-transition` | 409 | FR-006 gates (skip/reverse/edit in wrong state) |
| `conflict-of-interest` | 409 | FR-017 table assignment |
| `unresolved-import-rows` | 409 | FR-011 consolidation (beer-entry); FR-056 consolidation (judge-roster) |
| `order-already-fixed` | 409 | US6-4 race |
| `order-not-fixed` | 409 | FR-022 precondition |
| `out-of-sequence` | 409 | FR-022 sequence enforcement |
| `evaluation-locked` | 409 | Clarification Q2 (edit outside discrepancy) |
| `table-closed` | 409 | FR-034 (incl. late offline syncs) |
| `evaluations-incomplete` | 409 | FR-033 close precondition |
| `discrepancy-open` | 409 | FR-032 close precondition |
| `tables-still-open` | 409 | FR-036 finalize precondition |
| `judge-already-active` | 409 | judge email correction after first login |
| `publication-incomplete` | 409 | FR-183 publish precondition; FR-185 edit of a published competition (`missing`) |
| `registration-closed` | 409 | FR-215 application, FR-235 beer registration, when registration does not take them (`registrationState`) |
| `already-applied` | 409 | FR-217 second application |
| `selection-frozen` | 409 | FR-220 decision, FR-255 allergy correction from `InEvaluation` on |
| `judge-seated` | 409 | FR-221 rejecting a judge who sits at a table (`tables`) |
| `entry-limit-reached` | 409 | FR-237, FR-241 more beers than the competition or the brewer can add (`scope`, `available`) |
| `email-not-verified` | 409 | FR-247 the address belongs to an imported participant and the account has not verified it; FR-280 the same with an organizer's record, on `POST /competitions`, and any unverified email on `POST /me/organizer/stripe/onboarding` |
| `invalid-webhook-signature` | 400 | FR-283 notification that does not come from Stripe |
| `payments-unavailable` | 503 | FR-276 Stripe did not answer (`retryable: true`), or payments are not configured here or Stripe refused the request (`retryable: false`) |
| `payment-account-required` | 409 | FR-290 a price, or publishing with one, without an account that can charge |
| `price-locked` | 409 | FR-291 changing the price with beers registered or waiting for payment |
| `price-changed` | 409 | FR-294 the form showed another price (`pricePerBeerCents`) |
| `payments-paused` | 409 | FR-298 the organizer's account cannot charge |
| `payment-expired` | 409 | FR-302 the payment can no longer be continued |
| `payment-not-pending` | 409 | FR-302, FR-303 the payment is already paid or cancelled (`status`) |
| `category-in-use` | 409 | FR-250 `PUT .../categories` that would lose a category or style with beers (`categories`: their names) |
| `entry-locked` | 409 | FR-266 the beer can no longer be changed (`reason`) |
| `concurrent-edit` | 409 | FR-268 the beer changed since it was loaded |
| `rate-limited` | 429 | FR-065 per-organizer limit on `POST .../judges/notify`; FR-192 per-client limit on `/public/**`; FR-197 per-account limit on `POST /me/roles`; per-account limit on the payment account; response carries `Retry-After` |

Breaking changes to any of the above require a spec amendment and a `/api/v2` decision
(Constitution Principle VI).
