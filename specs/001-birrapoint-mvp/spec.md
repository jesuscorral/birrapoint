# Feature Specification: BirraPoint MVP — Beer Competition Blind-Tasting Platform

**Feature Branch**: `001-birrapoint-mvp`

**Created**: 2026-07-06

**Status**: Draft

**Input**: User description: "Full MVP product specification for BirraPoint: RBAC actor model (Organizer, Judge, background sync agent), system flows F-01–F-09, business rules BR-01–BR-05, per-epic acceptance criteria, and MVP exclusions (tie-break rounds and Best of Show)."

## Clarifications

### Session 2026-07-06

- Q: Can judges start evaluating samples before someone at the table fixes the tasting order? → A: No — fixing the order is a mandatory precondition; evaluation is locked until a judge confirms "Fix Order".
- Q: Can a judge edit an evaluation sheet they already submitted, before the table closes? → A: No — sheets are locked on submit; the only reopening path for a judge is an open discrepancy alert involving that sheet.
- Q: At what granularity is the "Not valid for BOS" overlap computed? → A: Any table membership — the moment a judge with entries in the competition is assigned to any table, all of that judge's entries are flagged "Not valid for BOS".
- Q: What does each lifecycle state permit, and when can judges evaluate? → A: Explicit gates per state — Draft: organizer setup only, invisible to judges; Active: judges see assignments and can fix the order, sheets locked; In Evaluation: sheets unlock (organizer-triggered); Finalized: read-only plus dispatch.
- Q: What are the required fields for creating a competition in the wizard? → A: Minimal set — competition name, venue/location, start date, and end date are required; all other fields (description, logo, entry limits, registration window) are optional.

### Session 2026-07-07

- Q: Local orchestration — Docker Compose (constitution) or .NET Aspire (new infrastructure input)? → A: Aspire replaces Compose entirely as the single local orchestrator; constitution amendment required.
- Q: Which production PostgreSQL does the infrastructure provision? → A: PostgreSQL runs as a container inside the cloud container environment with persistent storage (not an externally managed database server).
- Q: Where does the identity provider run in production? → A: As a container in the same cloud environment, provisioned by the same single-command deployment as the rest of the system.

### Session 2026-07-21

- Q: A third-party UI mockup showed a per-competition choice of scoring standard (BJCP/AHA/custom) with organizer-editable section caps and a percentage-based consensus threshold — adopt it? → A: No — competitions stay BJCP-only with the fixed section caps of FR-023 and the fixed 7-point discrepancy threshold of FR-031; explicitly rejected, recorded under Out of Scope.
- Q: The same mockup merged beer-entry import (US3) and judge registration (US4) into one combined screen — adopt it? → A: No — they stay two separate capabilities, as already built.
- Q: The same mockup redesigned table setup (US5) as flat list cards instead of the already-built and E2E-tested physical-table/seat metaphor — adopt it? → A: No — keep the existing, already-validated design; no visual rework.
- Q: The organizer dashboard (FR-002's landing target) has no way to see or choose which competition to work on beyond a directly-typed address — is a competition list/selection screen in scope? → A: Yes — added as User Story 13 / FR-050.

### Session 2026-07-22

- Q: FR-006 already defines the competition lifecycle state machine, but no requirement says where an organizer actually triggers a transition — after shipping US13's dashboard, there is still no UI control anywhere to advance a competition past `Draft`. In scope now? → A: Yes — the dashboard (US13) is the right home for it; added as Acceptance Scenario 5 / FR-051.

### Session 2026-07-30

- Q: Organizers need to restrict which BJCP styles brewers may enter for a given competition, and group the allowed subset under free-text, organizer-chosen labels (e.g. "Estilos clásicos") — a new wizard step. In scope? → A: Yes — added as FR-052. Scoped to persistence only for this pass (organizer defines categories + allowed styles, stored per competition); wiring this allow-list into beer-entry import/consolidation validation (FR-010/FR-011) is deliberately deferred to a later requirement. A style may belong to at most one organizer-defined category per competition; not every BJCP style needs to be assigned to one (an unassigned style is simply not part of that competition). This is distinct from the Session 2026-07-21 rejection of a per-competition scoring-standard choice — FR-052 doesn't touch scoring (still BJCP-only, fixed section caps) or the BJCP catalog itself (still the single read-only FR-012 source); it only restricts and labels which of its styles apply to one competition.

### Session 2026-08-01

- Q: The Session 2026-07-30 deferral left FR-052's allow-list unwired from import validation, and the organizer had no way to fix a rejected row's root cause (missing/misconfigured category) without losing the in-progress import. In scope now? → A: Yes — closes that deferral. Added FR-053 (an imported row whose style is BJCP-valid but not assigned to its resolved category is now routed to the correction screen, same as an unrecognized style) and FR-054 (the pending import survives navigating to another wizard step and back — e.g. to fix categories/style assignments in step 3 — without re-uploading the file, and is automatically re-validated against the competition's current categories/allow-list on return, with each failing row showing its specific reason). This supersedes the Out-of-Scope bullet on FR-052's import/entry-time enforcement.
- Q: FR-007's stepper/Back navigation silently discards unsaved edits in the step being left — an organizer who jumps away mid-edit loses that work with no warning. Fix? → A: Yes — FR-007 amended so leaving a step (Back or a stepper jump) with unsaved edits prompts the organizer to keep editing or discard and continue; navigation without unsaved edits is unaffected (immediate, no prompt). This is deliberately a stay-or-discard prompt, not a save-and-leave one — there's no single "save" action that composes cleanly across all four steps' differing save semantics (some steps auto-save per field, others only on their own explicit submit), so the prompt's role is limited to not losing work silently, not to triggering a save on the organizer's behalf.

### Session 2026-08-02

- Q: The judge sample/table DTOs already carry the entrant-authored `entryInstructions` field (e.g. "serve at cellar temperature") alongside blind code and style, since some BJCP styles genuinely need serving/tasting guidance the judge can't infer from style alone — but FR-019 as written is unconditional and doesn't acknowledge this exception, contradicting the contract docs. Formalize? → A: Yes — `entryInstructions` is a deliberate, narrow exception to FR-019: the import/consolidation workflow gives the organizer the ability to review and, if necessary, edit or clear each entry's `entryInstructions` text before it becomes visible to a judge, to strip anything that could identify the brewer, beer name, or brewery. This is a capability the workflow offers, not a system-enforced guarantee that every row was reviewed — consolidation is not gated on it. The exception covers only this one field; every other entrant/registration field stays excluded from judge-facing views exactly as FR-019 already requires.
- Q: `keycloak.providers.ts` was changed (via an inline code comment, not a spec update) from `onLoad: 'login-required'` to `onLoad: 'check-sso'`, backing a new public `/welcome` landing page — but FR-001 still unconditionally requires redirecting unauthenticated users before showing any content, and the test asserting the old behavior was left failing. Formalize? → A: Yes — FR-001 amended: unauthenticated users now land on a public product landing page (no competition data, no organizer/judge workspace content) with explicit "Iniciar sesión" / "Crear cuenta" actions; authenticated users are still auto-routed to their role's workspace with no re-prompt, via `check-sso` silently detecting an existing session. See ADR-0012.
- Q: User Story 14 (new wizard step 5, judge roster spreadsheet import) creates each judge's account but defers sending their invitation email to a separate "Notify judges" action — a behavior change from FR-014's existing email-list flow, which today auto-dispatches the invitation immediately on creation. Should FR-014 be unified onto the same deferred-notification behavior, or kept as-is (auto-dispatch) so only the new import path defers? → A: Unify — FR-014 amended to also defer notification to the same explicit FR-059 "Notify judges" action, reusing it rather than maintaining two different judge-provisioning behaviors within one competition.

### Session 2026-08-04

- Q: User Story 5's table setup (FR-016–FR-018) has been reachable only from the organizer dashboard after a competition is activated past `Draft` — never from inside the creation wizard itself, unlike every other setup capability (categories, entry import, judge import). Organizer asked for it as a wizard step, since judge-visible beers at login are entirely determined by table assignment (FR-020), making this the natural place to configure it during initial setup. In scope now? → A: Yes — added as a sixth wizard step (FR-060) embedding the same table-management screen, immediately after judge import. Deliberately reuses the existing US5 screen rather than introducing a second table-assignment UI; the screen also remains reachable unchanged at its original post-activation entry point, since an organizer may still want to adjust tables after activating. Advancing the competition `Draft` → `Active` (FR-051) stays a separate, explicit dashboard action — not fused into finishing the wizard, since the organizer may want to keep refining tables (or any other step) before committing to activation.

### Session 2026-09-19

- Q: Opening an `Active` competition from the dashboard landed on the standalone table-management screen with no page shell and no indication of where it sits in the setup process, and once a competition leaves `Draft` there is no way to review the six wizard steps at all. Should the wizard be viewable in every state, and from which state is it read-only? → A: The wizard MUST open in every lifecycle state with all six steps visible and reachable (FR-061). Editing stays exactly as FR-006 already gates it: editable in `Draft` and `Active`, **read-only from `In Evaluation` onwards** — every field still displayed, mutating actions hidden or disabled. Locking `Active` as well was considered and dropped by the organizer because it would contradict FR-006 (setup remains adjustable while `Active`, the API accepts it) and break the table-assignment flow organizers use in that state. The dashboard opens `Draft` competitions in the wizard and `Active` ones directly on its sixth step (tables); `In Evaluation`/`Finalized` still open the monitor, which links to the wizard for read-only review. The current step is reflected in the address (`?step=N`) so a step can be linked and survives a reload.

### Session 2026-09-20

- Q: FR-002 assumes each account holds exactly one realm role, routing straight to that role's workspace — but a real account can hold both ORGANIZER and JUDGE (e.g. the same person organizes one competition and judges another, sharing one Keycloak identity across both). What should such a dual-role account see after login? → A: A dual-role account is prompted, once per browser tab, to choose which workspace to enter (organizer or judge); the choice is scoped to that tab (not persisted beyond it, and never shared across other tabs or devices) and can be changed at any time via an explicit "switch role" action available in either workspace, without affecting the account's underlying permissions in either role — every endpoint still enforces the account's real Keycloak roles regardless of which workspace is currently selected. A single-role account is unaffected: it still routes straight to its one workspace with no prompt.
- Q: The judge table/sample list didn't show each beer's ABV or who else was judging the same table — the former is a beer attribute already shown to organizers (not an entrant field, so outside BR-01/FR-019's restriction), the latter useful context for a judge coordinating with tablemates. In scope? → A: Yes — added as FR-062: ABV% per sample, plus the other actively-assigned judges' display names (and BJCP rank, when recorded) for that table, purely informational with no editing capability. Also: the "Ajustes"/"Cerrar sesión" (and, for dual-role accounts, "Cambiar rol") actions are now fixed on every organizer and judge screen via the shared page shell, not just the organizer dashboard — closing a UX gap where a judge had no visible way to reach account settings or sign out. `UserSettingsComponent` moved to a top-level `/settings` route reachable by either role instead of only `/organizer/settings`.

### Session 2026-09-21

- Q: The organizer supplied a reference paper BJCP-style score sheet (per-attribute descriptor sliders — discrete intensity ratings for things like Malt/Hops/Fermentation, continuous bipolar ratings for Balance/Finish and Overall Impression's three axes, closed-choice Color/Clarity/Foam with a free-text "Otros", a fixed 20-term off-flavor checklist, a holistic Feedback box) and asked the judge-facing evaluation sheet to mirror it. Should these descriptors be persisted as real structured data, or only a frontend composition aid? → A: Persisted as real structured data — added as FR-063. Every descriptor field is optional and none of it feeds FR-024's computed total or FR-023's caps (those five section scores/caps are unchanged); this is additive support data, readable by the organizer's audit drill-down and included in the results PDF. Not a reopening of the BJCP-only/fixed-caps decision from 2026-07-21. The evaluation sheet's UI also changed from a single long scrolling form to a per-section step layout (one BJCP section visible at a time) with free navigation between sections — a judge can jump back to an earlier section to revise it at any point before submitting, not just move forward.

### Session 2026-09-24

- Q: Constitution v1.3.0 (2026-09-23) moved the production database to Neon (managed Postgres) and the IaC tool to Terraform, but FR-043/FR-047 still required an in-environment database container with a self-managed backup/restore procedure. Which wins? → A: The constitution — FR-043 now scopes "container" to the application components (the database is containerized only locally), and FR-047 is rewritten for a managed external database whose provider-side point-in-time recovery is the documented restore path. Also: container images are published to Docker Hub rather than an Azure Container Registry (user decision; constitution v1.3.1) — the registry is not a spec concern, noted here only for traceability.

### Session 2026-10-04

- Q: Must the cloud target stay Azure only? → A: No — BirraPoint is deployable to either Azure (Container Apps) or AWS (ECS Fargate), as independently as possible; a single deployment never targets both (user decision; constitution v1.5.0, ADR-0023, research R-21). FR-045/FR-046/SC-011 are cloud-agnostic and apply to each target unchanged: each has its own IaC root, remote state, teardown and pipeline; only the Docker Hub images, the Keycloak image and the Neon account are shared.

### Session 2026-10-11

- Q: FR-048 requires logs, metrics and traces "in both local and cloud environments". Does the MVP need a cloud telemetry backend for metrics and traces? → A: No (user decision). Locally, logs, metrics and traces go to the Aspire dashboard. In the cloud, telemetry is the structured console logs collected by the platform (Log Analytics on ACA, CloudWatch Logs on ECS); metrics and traces are exported via OTLP only where an OTLP endpoint is configured, and no paid cloud telemetry backend is provisioned in the MVP. Health endpoints stay mandatory in every service and environment; cloud probes use the liveness endpoint only, so probes never wake the Neon database (ADR-0025, ADR-0028).

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Secure Access with Role-Based Entry (Priority: P1)

Any user (organizer or judge) signs in through the platform's central identity portal. Judges who
received system-generated temporary credentials must set their own password before seeing any
competition data. After login, each user lands on the workspace matching their role.

**Why this priority**: Nothing else is usable without controlled access, and judge privacy depends
on forced credential rotation before any data exposure.

**Independent Test**: Provision one organizer and one judge (judge flagged for mandatory password
change); verify the public landing page renders for an unauthenticated visitor with no competition
data, choosing to sign in reaches the central identity portal, forced password change, and
role-based landing pages with no bypass.

**Acceptance Scenarios**:

1. **Given** an unauthenticated visitor, **When** they navigate to any address of the platform, **Then** they land on the public welcome page — no competition data, only sign-in / create-organizer-account actions.
2. **Given** an unauthenticated visitor on the welcome page, **When** they choose to sign in or create an account, **Then** they are redirected to the central identity portal.
3. **Given** an authenticated organizer, **When** login completes, **Then** they land on the organizer dashboard.
4. **Given** an authenticated judge, **When** login completes, **Then** they land on their assigned-tables view.
5. **Given** a judge whose account is flagged as requiring a password change, **When** they authenticate, **Then** they must set a new password before any competition data is shown, **and** navigating directly to internal addresses cannot bypass this step.
6. **Given** an authenticated account holding both the ORGANIZER and JUDGE realm roles, **When** login completes, **Then** they are prompted to choose which workspace to enter for this browser tab, **and** an explicit "switch role" action in either workspace lets them change that choice at any time without affecting their underlying permissions in either role.

---

### User Story 2 - Competition Creation Wizard with Drafts (Priority: P1)

An organizer creates a competition through a step-by-step wizard covering the base event data, and
can leave at any point by saving a draft to resume later.

**Why this priority**: The competition is the root record every other capability hangs from.

**Independent Test**: Walk the wizard, abandon mid-way with "Save draft", return, resume, and
complete the competition.

**Acceptance Scenarios**:

1. **Given** a wizard step with required fields incomplete, **When** the organizer tries to advance, **Then** the "Next" action stays disabled until the current step is valid.
2. **Given** an organizer mid-wizard, **When** they choose "Save draft", **Then** the competition is stored in `Draft` state and the organizer can exit without any data-integrity penalty.
3. **Given** a competition in `Draft`, **When** the organizer reopens it, **Then** the wizard resumes with all previously entered data intact.
4. **Given** unsaved edits in the current step, **When** the organizer tries to leave it via "Back" or a stepper jump, **Then** a prompt asks whether to keep editing or discard the edits, and navigation proceeds only if they choose to discard (or if the step had no unsaved edits, in which case there is no prompt at all).
5. **Given** the organizer has just completed judge import (step 5), **When** they confirm to continue, **Then** the wizard advances to a sixth step for table setup (User Story 5), where they can create tables and assign judges/beers before leaving to the dashboard; this step is subject to the same unsaved-edits prompt as scenario 4.

---

### User Story 3 - Beer Entry Import with In-Flow Correction (Priority: P1)

An organizer bulk-loads registered beers from an `.xlsx` file. Every row is validated against the
official BJCP 2021 master style catalog. Rows with unrecognized styles do not abort the load;
instead a "Mapping & Correction" screen lets the organizer fix them against the catalog before
consolidating the import.

**Why this priority**: Competitions typically have hundreds of entries; manual entry is not viable
and import failure at the venue is unacceptable.

**Independent Test**: Import a file mixing valid rows and rows with misspelled/unknown styles;
resolve every failure in the correction screen and consolidate.

**Acceptance Scenarios**:

1. **Given** a well-formed file whose rows all match the catalog, **When** it is uploaded, **Then** all entries are imported and each is linked to its official style.
2. **Given** a file containing rows whose style code/name does not exactly match the BJCP 2021 catalog, **When** validation runs row by row, **Then** the load is not aborted and the failing rows appear in a correction screen where the organizer assigns the right style from a searchable catalog list.
3. **Given** unresolved failing rows, **When** the organizer attempts to consolidate the import, **Then** consolidation is blocked until every failing row is either corrected or explicitly excluded.
4. **Given** a consolidated import, **When** entries are persisted, **Then** each entry receives a unique alphanumeric blind code.
5. **Given** a row rejected because its resolved category no longer exists or its style isn't assigned to it, **When** the organizer navigates to the categories step, fixes the category/style assignment, and returns to this step, **Then** the pending import is still there (no re-upload needed), the affected rows are automatically re-validated, and each still-failing row shows the specific reason why.

---

### User Story 4 - Judge Registration and Deferred Invitations (Priority: P1)

> **Retired** (issue 179, `specs/179-remove-judge-provisioning/`): judges apply by themselves (US54, US55). Kept as history.

An organizer pastes a list of email addresses; the system creates passive judge profiles, each
with a temporary-credentialed platform account. Sending the invitation email is a separate,
explicit "Notify judges" action the organizer triggers when ready (shared with User Story 14's
spreadsheet import — Session 2026-08-02: previously this dispatched automatically on creation).

**Why this priority**: Judges cannot participate without accounts, and manual account creation
does not scale to a full panel.

**Independent Test**: Submit a list of emails (including a duplicate); verify profiles and accounts
are created with no invitation sent yet, deduplication is reported, then trigger "Notify judges"
and verify every not-yet-notified judge receives their invitation.

**Acceptance Scenarios**:

1. **Given** a list of judge emails, **When** the organizer submits it, **Then** a passive profile and a temporary-credentialed account are created for each address, and no invitation has been emailed yet.
2. **Given** a list containing duplicates or already-registered addresses, **When** it is submitted, **Then** duplicates are not created and the organizer is shown what was skipped and why.
3. **Given** judges created and not yet notified, **When** the organizer triggers "Notify judges," **Then** each receives their invitation email with temporary credentials.
4. **Given** a newly invited judge, **When** they first sign in, **Then** the forced password change of User Story 1 applies.

---

### User Story 5 - Table Setup with Conflict-of-Interest Protection (Priority: P1)

An organizer creates tasting tables and assigns each one a group of judges and a set of beers. The
system blocks assignments where a judge would evaluate a beer they own or collaborated on, and
flags all entries owned by judging participants as ineligible for Best of Show. Reachable both as
the competition wizard's sixth step (FR-060, during initial Draft setup) and, unchanged, from the
organizer dashboard once the competition is `Active` or later.

**Why this priority**: Table assignments define the entire judging workload, and undetected
conflicts of interest invalidate results.

**Independent Test**: Assign judges and beers to a table including one judge who owns an assigned
beer; verify rejection. Repeat with a judge who owns entries elsewhere in the competition; verify
all of that judge's entries are flagged "Not valid for BOS".

**Acceptance Scenarios**:

1. **Given** a table with beers assigned, **When** the organizer assigns a judge who is owner or collaborator of any of those beers, **Then** the assignment is rejected as a whole with a conflict error identifying the judge and the entries involved (no partial save).
2. **Given** valid selections, **When** the organizer saves the table, **Then** the table persists with its N judges and M beers.
3. **Given** a judge who has entries in the competition, **When** that judge is assigned to any table (without a direct own-beer collision), **Then** all of the judge's entries in the competition are automatically flagged "Not valid for BOS" and the organizer is warned.

---

### User Story 6 - Blind Table Dynamics: Shared Fixed Order (Priority: P1)

Judges see their table's samples identified only by blind code and style. One judge arranges the
tasting sequence and fixes it; every table member is then locked to that exact order and must
evaluate strictly in sequence.

**Why this priority**: Blind, uniformly ordered evaluation is the core integrity guarantee of the
whole product.

**Independent Test**: With two judge sessions on one table, reorder and fix the order from one;
verify the other session reorders immediately, ordering is frozen for all, and out-of-sequence
evaluation is impossible.

**Acceptance Scenarios**:

1. **Given** a judge viewing their table's sample list, **Then** each sample shows only its blind code and style/category — never brewer name, beer name, brewery, origin, or any registration metadata.
2. **Given** the order not yet fixed, **When** a judge rearranges samples (by drag & drop or an equivalent keyboard-accessible interaction) and confirms "Fix Order", **Then** all table members' lists reorder to that sequence within 1 second, further reordering is disabled for everyone, and an indicator shows "Order fixed by Judge X".
3. **Given** a fixed order, **When** any judge attempts to open a sample out of sequence, **Then** the system prevents it — the next sample only unlocks when the current one is submitted.
4. **Given** two judges fixing the order at nearly the same time, **When** both confirm, **Then** exactly one sequence wins and the other judge is notified and refreshed to the winning order.
5. **Given** a table whose order has not been fixed yet, **When** any judge attempts to open an evaluation sheet, **Then** the system prevents it and indicates that the tasting order must be fixed first.
6. **Given** a judge viewing their table's sample list, **Then** each sample also shows the beer's own real ABV% — not an entrant field, so it's shown alongside blind code and style — **and** the judge can see the display name (and BJCP rank, if recorded) of every other judge actively assigned to that table, informational only, with no ability to view or edit their identity beyond that or their evaluations.

---

### User Story 7 - Offline-First Validated Evaluation Sheet (Priority: P1)

A judge fills a five-section evaluation sheet whose scores are capped per section and totaled
automatically. Everything typed is preserved on the device instantly, works without connectivity,
and syncs silently — exactly once — when the network returns.

**Why this priority**: Score capture is the product's reason to exist, and venue connectivity
cannot be assumed.

**Independent Test**: Fill a sheet in airplane mode, restart the app, verify data intact, restore
connectivity, and verify exactly one evaluation reaches the server.

**Acceptance Scenarios**:

1. **Given** the evaluation form, **Then** its sections enforce these maxima and nothing beyond them can be entered: Aroma 12, Appearance 3, Flavor 20, Mouthfeel 5, Overall Impression 10; the total is the exact computed sum (max 50) and cannot be edited manually.
2. **Given** any section with a descriptive comment shorter than 20 characters, **When** the judge attempts to submit, **Then** submission is blocked and the incomplete sections are indicated.
3. **Given** the judge typing or changing focus, **Then** the draft is persisted locally within 300 ms of each change.
4. **Given** lost connectivity, **Then** a discreet badge shows "Offline mode — data protected locally" and the judge can keep working normally.
5. **Given** connectivity returns, **Then** pending evaluations sync in the background with no user action, **and** retries after network failures never produce duplicate evaluations — at most one evaluation exists per judge and sample.
6. **Given** an open evaluation sheet, **When** the judge opens the style reference panel, **Then** it shows the BJCP 2021 description (overall impression, aroma, appearance, flavor, mouthfeel, vital statistics) for the sample's declared style, read-only, without leaving the evaluation flow, and remains available offline since it was cached with the app shell.
7. **Given** an open evaluation sheet, **When** the judge fills any subset of the structured tasting descriptors (FR-063) and leaves the rest blank, **Then** submission is not blocked by the unfilled descriptor fields — only the five sections' scores/comments (Scenario 2) gate submission — and whatever descriptors were filled are persisted and later visible to the organizer's audit drill-down and in the results PDF.

---

### User Story 8 - Table Closing and Score Immutability (Priority: P1)

When every evaluation at a table is complete, a judge closes the table, permanently locking all
its evaluations against modification by any judge.

**Why this priority**: Immutability after close is what makes the digital scores trustworthy as
official results.

**Independent Test**: Complete all sheets at a table, close it, then attempt edits as each judge
(must fail) and as organizer (allowed, logged).

**Acceptance Scenarios**:

1. **Given** a table where all evaluations are complete and no discrepancy alert is unresolved, **When** a judge confirms "Close Table", **Then** all the table's evaluations become permanently read-only for every judge.
2. **Given** a closed table, **When** any user without the organizer role attempts to create, modify, or delete one of its evaluations (including delayed offline syncs), **Then** the operation is rejected.
3. **Given** a closed table, **When** the organizer performs a correction, **Then** the change is applied and recorded with who/when/what for audit.
4. **Given** a table with incomplete evaluations, **When** a judge attempts to close it, **Then** closing is blocked and the missing evaluations are listed.

---

### User Story 9 - Live Monitoring Dashboard with Audit (Priority: P2)

The organizer watches per-table progress update in real time as judges complete evaluations, and
can drill into any evaluated sample to read the judges' notes without being able to alter them.

**Why this priority**: Live visibility lets the organizer run the event; it depends on evaluation
capture (P1) existing first.

**Independent Test**: With the dashboard open, submit an evaluation from a judge session and watch
the table's progress update without reloading; open the sample's notes read-only.

**Acceptance Scenarios**:

1. **Given** the organizer dashboard open, **When** a judge completes an evaluation, **Then** the corresponding table's progress indicator updates within 1 second, smoothly, with no flicker or full page reload.
2. **Given** an evaluated sample on the dashboard, **When** the organizer selects it, **Then** all its submitted evaluations open in read-only mode.

---

### User Story 10 - Event Closing with Automated Results Dispatch (Priority: P2)

When the competition ends, the organizer closes the event; the system generates a PDF for every
evaluation sheet in the background, packages them as a structured ZIP for download, and emails
each participant their own sheets automatically.

**Why this priority**: This delivers the competition's final product to participants, but only
matters once evaluations exist.

**Independent Test**: Close an event with completed tables; verify the platform stays responsive
during generation, the ZIP structure is correct, and every participant receives their PDFs.

**Acceptance Scenarios**:

1. **Given** a competition ready to finish, **When** the organizer closes the event, **Then** its state becomes `Finalized` and PDF generation for all evaluation sheets starts in the background while the platform remains responsive.
2. **Given** generation is complete, **When** the organizer downloads the results archive, **Then** the ZIP follows the hierarchy `/CompetitionName/ParticipantID/Style_BlindCode.pdf`.
3. **Given** generation is complete, **Then** each participant automatically receives an email with their own evaluation sheets attached as PDFs.
4. **Given** one or more emails fail to deliver, **Then** the organizer sees per-recipient delivery status and can retry the failed ones.

---

### User Story 11 - Discrepancy Consensus Alert (Priority: P2)

When a judge submits a total that deviates more than 7 points from another judge's total for the
same sample, both submissions are held as provisional and a discrepancy alert forces the judges to
reconcile before the table can close.

**Why this priority**: Score consensus is a recognized quality standard for competition judging,
but the core capture loop works without it.

**Independent Test**: Have two judges score the same sample 15 points apart; verify the alert
opens, adjustments are possible, and table close stays blocked until totals converge within 7.

**Acceptance Scenarios**:

1. **Given** at least one already-submitted total for a sample, **When** another judge of the same table submits a total differing by more than 7 points from any of them, **Then** the submission is held as provisional and a discrepancy alert opens for the judges involved.
2. **Given** an open discrepancy alert, **When** the involved judges adjust their scores so that all totals for the sample are within 7 points of each other, **Then** the evaluations can be finalized and the alert closes.
3. **Given** an unresolved discrepancy on any sample, **When** a judge attempts to close the table, **Then** closing is blocked and the conflicting samples are listed.
4. **Given** a sample evaluated by only one judge so far, **When** that judge submits, **Then** no alert is raised.

---

### User Story 12 - Live Judge Removal for Conflict of Interest (Priority: P3)

If a conflict of interest surfaces during the live event (a judge recognizes a beer or
self-reports), the organizer removes the judge from the table directly from the live dashboard;
the judge's device reflects the removal immediately and all their editing rights over that
table's samples are revoked.

**Why this priority**: A safety valve for the exceptional case; the primary defense is the
assignment-time validation of User Story 5.

**Independent Test**: With a judge session open on a table, remove that judge from the dashboard;
verify their panel ejects them instantly and any further edit or sync attempt for those samples is
rejected.

**Acceptance Scenarios**:

1. **Given** a live table, **When** the organizer removes a judge from it, **Then** the judge's device updates immediately: the table disappears from their workspace and editing rights over its samples are revoked at once (including pending offline syncs, which are rejected and reported).
2. **Given** a removed judge who had already submitted evaluations for that table, **Then** those submitted evaluations remain valid — the conflict is mitigated by the assignment-time controls and the "Not valid for BOS" flag of User Story 5, not by voiding third-party scores.
3. **Given** a removal, **Then** the action is recorded (who removed whom, from which table, when) for audit.

---

### User Story 13 - Organizer Competition Selection (Priority: P2)

After login, an organizer sees every competition they have created, each with its name, venue,
dates, and current lifecycle state, and can either open one to continue working on it or start a
new one — without needing to know or type any internal address.

**Why this priority**: An organizer running more than one competition (or returning to one created
in a prior session) needs a way to find it; the core single-competition flows (creation, setup,
judging) already work end to end without this, so it layers on top rather than blocking them.

**Independent Test**: As an organizer with two competitions in different lifecycle states, log in,
confirm both are listed with the correct state, open each and land in the screen appropriate to its
state, then separately start and complete creating a brand-new competition from the same screen.

**Acceptance Scenarios**:

1. **Given** an authenticated organizer with one or more competitions, **When** login completes, **Then** the organizer dashboard lists every competition they created, each showing its name, venue, dates, and current lifecycle state.
2. **Given** the organizer dashboard, **When** the organizer selects a listed competition, **Then** they land in the screen matching its current state: the full six-step setup wizard for the still-editable states (`Draft` and `Active`), or the live monitoring view once evaluation has begun (`In Evaluation`, `Finalized`). Selecting an `Active` competition MUST NOT drop the organizer directly into a single isolated setup screen — table setup is reached as the wizard's sixth step (FR-060), keeping steps 1–5 available for continued editing.
3. **Given** the organizer dashboard, **When** the organizer chooses to start a new competition, **Then** the creation wizard of User Story 2 opens with no prior data.
4. **Given** an organizer with no competitions yet, **When** login completes, **Then** the dashboard shows an empty state with a clear call to action to create the first one.
5. **Given** a competition the organizer owns, **When** they confirm advancing it, **Then** it moves to its single next lifecycle state per FR-006 (`Draft`→`Active`→`In Evaluation`→`Finalized`) and the dashboard reflects the new state without a page reload; **When** advancing to `Finalized` is blocked because tables remain open, **Then** the organizer sees which tables must close first.

---

### User Story 14 - Judge Roster Import via Spreadsheet (Priority: P1)

> **Retired** (issue 179, `specs/179-remove-judge-provisioning/`): replaced by judge applications (US54, US55). Kept as history.

An organizer bulk-loads the competition's judge panel from a `.xlsx` file — name, email, BJCP
rank, BJCP ID, preferred tasting category, and free-text preferences per judge — as wizard step 5,
right after entry import. Every row is editable in a correction screen before the organizer
consolidates. Consolidating persists each judge's full profile and creates their platform account
with a randomly generated temporary password, but does not email them; sending each judge's
invitation is a separate, explicit action available afterward.

**Why this priority**: A competition's full judge panel — often dozens of people, each with BJCP
credentials and scheduling/table preferences the organizer needs when building tables — cannot
realistically be entered one email at a time the way User Story 4's simple flow requires.

**Independent Test**: Import a spreadsheet of judges including one duplicate email and one row
missing a required field; resolve the failing row in the correction screen, consolidate, and
verify one account per unique judge with the correct profile data, no invitations sent yet, and
the duplicate reported.

**Acceptance Scenarios**:

1. **Given** a well-formed judge spreadsheet, **When** it is uploaded, **Then** every row's data (name, email, BJCP rank, BJCP ID, preferred category, preferences) is parsed and shown for review before anything is persisted.
2. **Given** a row missing a required field (name or email), **When** validation runs, **Then** the row is flagged in a correction screen and consolidation is blocked until it is fixed or excluded — the same pattern as the beer-entry import correction screen (User Story 3).
3. **Given** a corrected, fully valid set of rows, **When** the organizer consolidates, **Then** each judge's full profile is persisted and a platform account with a temporary password is created for each, and no invitation email has been sent yet.
4. **Given** two rows in the same file share an email address, **When** validation runs, **Then** only one profile/account is created for that address and the organizer is shown what was deduplicated and why (same policy as User Story 4).
5. **Given** judges already imported and consolidated with accounts created but not yet notified, **When** the organizer triggers "Notify judges," **Then** each not-yet-notified judge receives their invitation email with temporary credentials, and a judge's first sign-in still forces the password change of User Story 1.

---

### Edge Cases

- An organizer with no competitions yet: the dashboard shows an empty state with a create action, not a blank or broken screen.
- An organizer attempts to advance a competition to `Finalized` while one or more of its tables are still open: blocked, and the organizer sees exactly which tables need closing first (FR-006/FR-036).

- A judge goes offline before the table order is fixed: on reconnection their list reorders to the fixed sequence; samples already submitted remain valid regardless of their position in the new order.
- A judge's offline sync arrives after the table was closed: the sync is rejected (immutability), the judge is notified, and the held data is surfaced to the organizer for manual resolution rather than silently discarded.
- Two judges press "Fix Order" almost simultaneously: exactly one wins; the loser is refreshed to the winning order (User Story 6, scenario 4).
- The imported file is empty, malformed, or not a spreadsheet: the upload is rejected with a clear reason before row validation starts.
- The organizer edits categories/style assignments (FR-052) after uploading an import and returns to the correction screen: previously valid rows may become unresolved and vice versa; the screen re-validates automatically and shows updated statuses/reasons without requiring re-upload (FR-054).
- An invitation email address is invalid or bounces: the profile still exists; the organizer sees the delivery failure and can correct the address and resend.
- A judge row's BJCP rank, BJCP ID, preferred category, or preferences cell is blank: parsed and stored as unset, not a validation error — only name and email are required (User Story 14).
- Removing a judge leaves a table with no judges or below the minimum needed: the organizer is warned that the table cannot produce results until staffed.
- A discrepancy involves three or more judges: the alert includes every judge whose total is more than 7 points from any other total for that sample.
- A discrepancy is detected from a late offline sync while an involved judge is offline: the alert is shown to each involved judge as soon as they are next online; the table remains blocked from closing until resolved (per FR-031/FR-032).
- Local device storage is unavailable or full: the judge is warned immediately that offline protection is compromised instead of failing silently.
- The organizer closes the event while a table is still open: closing is blocked until every table is closed.

## Requirements *(mandatory)*

### Functional Requirements

**Identity & Access**

- **FR-001**: Unauthenticated users MUST see only a public product landing page — no competition data and no organizer/judge workspace content — with explicit actions to sign in or create an organizer account; the system MUST NOT force an immediate login redirect before this page renders. Authenticated users MUST be routed automatically to the workspace matching their role, with no re-prompt for credentials (Session 2026-08-02).
- **FR-002**: After login the system MUST route users to the workspace matching their role: organizers to the organizer dashboard, judges to their assigned-tables view. An account holding both the ORGANIZER and JUDGE realm roles MUST instead be prompted, once per browser tab, to choose which workspace to enter; the choice is scoped to that tab (not shared across other tabs or devices) and can be changed at any time via an explicit "switch role" action, without affecting the account's underlying permissions in either role (Session 2026-09-20).
- **FR-003** *(retired by FR-326, FR-327)*: Accounts flagged as requiring a password change MUST be forced to set a new password before any competition data is displayed; direct navigation MUST NOT bypass this step.
- **FR-004**: Judges MUST be able to view and edit only the samples assigned to their table(s); removing an assignment revokes that access immediately.
- **FR-005** *(amended by FR-326)*: Only organizers can: manage the competition lifecycle, import entries, accept or reject judges, manage tables, view audit panels, close the event, and trigger dispatch.

**Organizer Workspace Navigation**

- **FR-050**: After login, the organizer dashboard MUST list every competition owned by the caller (name, venue, dates, current lifecycle state) and let the organizer open any of them into the screen appropriate for its state, or start creating a new one; this MUST NOT require knowing or typing an internal address for an existing competition.
- **FR-051**: The organizer dashboard MUST let the organizer advance a listed competition to its next lifecycle state, showing only the single valid next transition per FR-006 (never a menu of all four states) and requiring an explicit confirmation step before the change takes effect, since the transition is forward-only and cannot be undone. Advancing to `Finalized` while any of the competition's tables remain open MUST be blocked with the blocking tables identified to the organizer (FR-036).
- **FR-061**: The competition wizard MUST be openable for a competition in any lifecycle state, with all six steps shown in the stepper and reachable. While the competition is `In Evaluation` or `Finalized` the wizard MUST be read-only: every step keeps displaying its full data (fields rendered but disabled, already-imported entries and registered judges listed, tables and their assignments shown) while every mutating action (save draft, upload, consolidate, row edit/exclude, category edits, table creation, drag & drop and move reassignment) is hidden or disabled, and "Next" moves between steps without saving. The current step MUST be reflected in the address so a specific step can be linked to and a reload returns to it. From the dashboard (FR-050), `Draft` competitions open the wizard, `Active` competitions open the wizard's table step, and `In Evaluation`/`Finalized` competitions open the live monitor, which links to the read-only wizard (Session 2026-09-19).

**Competition Categories & Allowed Styles**

- **FR-052**: The competition creation wizard MUST offer a third step letting the organizer define one or more free-text categories (organizer-chosen names, distinct from the BJCP catalog's own style categories) and assign a subset of BJCP 2021 styles to them, restricting which styles brewers may enter for that competition. A style MUST belong to at most one category per competition; not every catalog style needs to be assigned to one — an unassigned style is not part of that competition. This step MUST require at least one category with at least one assigned style before it can be completed. This configuration MUST persist per competition, editable while `Draft`/`Active` (same as the rest of the wizard, FR-006), and is validated against at import time (FR-053). To speed up assigning many BJCP sub-styles at once, the style-assignment UI MUST also let the organizer assign an entire BJCP catalog group (e.g. all sub-styles under "Standard American Beer") to one category in a single action; this overwrites any of that group's styles already individually assigned to a different category.

**Competition Lifecycle**

- **FR-006**: A competition MUST move through the states `Draft` → `Active` → `In Evaluation` → `Finalized`; transitions are organizer-only, forward-only, and skip-free. Each state gates capabilities:
  - `Draft`: organizer setup only (wizard, entry import, judge registration, tables); the competition is invisible to judges.
  - `Active`: judges see their table assignments and the tasting order can be fixed; evaluation sheets remain locked; the organizer can still adjust setup (imports, tables, judges).
  - `In Evaluation`: evaluation sheets unlock (still subject to the fixed-order precondition of FR-022); entry imports and wizard edits are no longer allowed; live monitoring and judge removal apply.
  - `Finalized`: everything becomes read-only and results generation/dispatch runs (FR-036, FR-040, FR-041).
- **FR-007**: The creation wizard MUST validate the required fields of each step and keep the "Next" action disabled until the current step is valid. Required fields: competition name, venue/location, start date, and end date (end date must not precede start date); all other fields (description, logo, entry limit, registration window start/end) are optional. The stepper indicator MUST also let the organizer jump directly to any step whose prerequisite data already exists (a step becomes reachable once the competition has been saved at least once — immediate when editing an existing competition). Leaving a step with unsaved edits — via the "Back" action or a stepper jump — MUST prompt the organizer to either keep editing (stay on the step) or discard the edits and continue; a step with no unsaved edits navigates immediately without prompting.
- **FR-008**: The wizard MUST allow saving as `Draft` at any step and resuming later with all entered data intact.

**Entry Import**

- **FR-009**: The system MUST accept `.xlsx` files and validate them row by row against the expected structure.
- **FR-010**: Each row's style MUST match the official BJCP 2021 catalog by exact code or exact name; non-matching rows MUST be routed to a correction screen instead of aborting the load.
- **FR-011**: The correction screen MUST let the organizer resolve each failing row by picking a style from the catalog or explicitly excluding the row; consolidation MUST be blocked while unresolved rows remain.
- **FR-012**: The official BJCP 2021 style catalog MUST be preloaded in the system as read-only master data.
- **FR-013**: On consolidation, every imported entry MUST receive a unique alphanumeric blind code.
- **FR-053**: A row whose resolved style is valid in the BJCP 2021 catalog but not assigned to its resolved category under that competition's FR-052 configuration MUST be routed to the correction screen the same as an unrecognized style, with a message distinguishing this cause ("style not assigned to this category") from a plain style/category mismatch. This check MUST apply at initial parse, at manual row edits (FR-011), and at the FR-054 revalidation.
- **FR-054**: The correction screen's pending import (its rows and their statuses) MUST survive the organizer navigating away to another wizard step — e.g. to create/edit categories or adjust style assignments per FR-052 — and back, without re-uploading the file. On returning to this step the system MUST automatically re-validate every row not already excluded or blocked by a plain field error against the competition's current categories and BJCP allow-list (FR-010/FR-053), updating each row's status accordingly (a previously valid row may become unresolved, and vice versa). Each unresolved row MUST show the specific reason it failed, not only a coarse status label.

**Judge Provisioning**

- **FR-014** *(retired by FR-326, FR-327)*: The system MUST create passive judge profiles from a submitted email list, generating a platform account and temporary credentials for each; sending the invitation email is a separate, explicit action (FR-059), not automatic on creation (Session 2026-08-02 — supersedes the originally-automatic dispatch, unified with User Story 14's spreadsheet import so both judge-provisioning paths behave the same way).
- **FR-015** *(retired by FR-326, FR-327)*: Duplicate addresses (within the list or already registered) MUST NOT create duplicate profiles and MUST be reported to the organizer.
- **FR-055** *(retired by FR-326, FR-327)*: The competition creation wizard MUST offer a fifth step, immediately after entry import, accepting a `.xlsx` judge roster file (name, email, BJCP rank, BJCP ID, preferred category, free-text preferences) and validating it row by row; a row missing a required field (name or email) MUST be routed to a correction screen instead of aborting the load — same pattern as FR-009/FR-011.
- **FR-056** *(retired by FR-326, FR-327)*: The correction screen MUST let the organizer edit any field of a pending row, or exclude it, before consolidation; consolidation MUST be blocked while any row is missing a required field.
- **FR-057** *(retired by FR-326, FR-327)*: On consolidation, the system MUST persist every resolved row as a judge profile for the competition — including BJCP rank, BJCP ID, preferred category, and preferences — and create a platform account for each judge with a randomly generated temporary password. The invitation email MUST NOT be sent as part of this step.
- **FR-058** *(retired by FR-326, FR-327)*: Duplicate judge email addresses (within the file, or already registered for this competition) MUST NOT create duplicate profiles/accounts and MUST be reported to the organizer, per the same policy as FR-015.
- **FR-059** *(retired by FR-326, FR-327)*: The organizer MUST have a single explicit "Notify judges" action — covering judges created via either path, the email-list flow (FR-014) or the spreadsheet import (FR-055–FR-058) — that sends the invitation email (temporary credentials) to every not-yet-notified judge in the competition. A judge already notified MUST NOT be re-notified by this action (the existing per-judge resend already covers the bounced-email correction case).
- **FR-065** *(retired by FR-326, FR-327)*: The "Notify judges" action (FR-059) MUST be rate-limited per organizer — by default at most 2 calls per organizer per 30-second fixed window, configurable per environment — and a call beyond the limit MUST be rejected with `429` and the `urn:birrapoint:rate-limited` problem type plus a `Retry-After` header, without enqueuing anything; one organizer's usage MUST NOT throttle another organizer. Independently of the limit, repeated calls MUST NOT enqueue a second invitation for a judge whose invitation is already queued or being delivered, so a judge never receives duplicate invitation emails or a second temporary password from this action (Session 2026-10-25).

**Tables & Conflict of Interest**

- **FR-016**: Organizers MUST be able to create tables and assign each one a set of judges and a set of beers.
- **FR-017**: An assignment placing a judge at a table containing a beer they own or collaborated on MUST be rejected atomically with a conflict error identifying the judge and entries involved.
- **FR-018**: *(amended by FR-226)* When an accepted judge of the competition owns or collaborated on an entry, the system MUST flag that entry "Not valid for BOS", whether or not the judge sits at a table, warn the organizer when seating them, and carry the flag into audit views and result exports. The flag is recalculated when the selection of judges or the entries change, and is lifted only when no accepted judge owns or collaborated on the entry. The selection is frozen once the evaluation starts.
- **FR-060** *(amended by FR-325)*: The competition creation wizard MUST offer a sixth step, immediately after the judges step, embedding table setup and assignment (FR-016–FR-018) so organizers can create tables and assign judges/beers during Draft creation rather than only after later activating the competition; the same table-management screen MUST remain available for continued editing once the competition is `Active` — reached from the organizer dashboard through the wizard's table step (FR-061, Session 2026-09-19; previously the dashboard linked the standalone table-management screen, which is kept as a direct route).

**Blind Tasting Dynamics**

- **FR-019**: Judge-facing views MUST identify samples exclusively by blind code and style/category; brewer name, beer name, brewery, origin, and registration metadata MUST never appear in any judge-facing screen, list, message, or notification. The one deliberate exception is the entrant-authored `entryInstructions` field (e.g. serving/tasting guidance some BJCP styles require) — permitted in judge-facing views because the import/consolidation workflow gives the organizer the ability to review and, if necessary, edit or clear that text to strip anything identifying before it becomes visible; this is an available capability, not a system-enforced review gate on consolidation (Session 2026-08-02).
- **FR-020**: Judges MUST be able to reorder their table's samples via drag & drop and via an equivalent keyboard-accessible interaction.
- **FR-021**: Confirming "Fix Order" MUST persist the sequence for the table, propagate it to all table members within 1 second, disable further reordering for everyone, and display who fixed it.
- **FR-062**: A judge's table/sample view MUST additionally show each sample's real ABV% (the beer's own physical attribute — not a BR-01/FR-019 entrant field, so it is exempt from that restriction the same way `entryInstructions` already is) and the display name (plus BJCP rank, when recorded) of every other judge actively assigned to that table; this is informational only — no capability to edit or otherwise act on another judge's identity, evaluations, or table membership is exposed (Session 2026-09-20).
- **FR-022**: Fixing the order is a mandatory precondition for evaluation: no evaluation sheet at a table can be opened until the table's order is fixed. Once fixed, evaluation MUST be strictly sequential: a sample only becomes available when the previous one has been submitted.

**Evaluation Sheet**

- **FR-023**: The evaluation sheet MUST have five scored sections with hard caps — Aroma 12, Appearance 3, Flavor 20, Mouthfeel 5, Overall Impression 10 — enforced at input so no section can exceed its maximum.
- **FR-024**: The total score MUST be the exact computed sum of the five sections (maximum 50) and MUST NOT be manually editable.
- **FR-025**: Each section MUST require a descriptive comment of at least 20 characters before the sheet can be submitted.
- **FR-063**: The evaluation sheet MUST additionally offer structured tasting descriptors per section (e.g. discrete intensity ratings for Malt/Hops/Fermentation, continuous bipolar ratings for Balance/Finish, single-choice fields with a closed list for Color/Clarity/Foam), a fixed 20-term off-flavor checklist, and a holistic free-text Feedback field, mirroring a paper BJCP-style score sheet. Every descriptor field is OPTIONAL — a judge may fill as many or as few as they like — and none of it feeds FR-024's computed total or FR-023's caps; it is additive, persisted support data alongside the five authoritative section scores/comments, readable by the organizer's audit drill-down (FR-038) and included in the results PDF (FR-040). This is not FR-023's per-competition scoring standard reopened — the five caps and the closed BJCP-only standard (Clarification 2026-07-21) are unchanged; these are additional structured notes, not an alternate scoring model (Session 2026-09-21).
- **FR-026**: Drafts MUST persist on the judge's device within 300 ms of every keystroke or focus change.
- **FR-027**: On connectivity loss the interface MUST show a discreet "Offline mode — data protected locally" indicator while remaining fully usable.
- **FR-028**: Pending evaluations MUST sync automatically and silently when connectivity returns.
- **FR-029**: Sync retries MUST never create duplicates: the system MUST recognize resubmissions of the same evaluation (same competition, table, judge, and sample) and store at most one evaluation per judge and sample.
- **FR-030**: Once submitted, an evaluation sheet becomes read-only for its judge; the only path for a judge to modify a submitted sheet is an open discrepancy alert involving it (FR-031). Organizer corrections follow FR-035.

**Discrepancy Consensus**

- **FR-031**: On submission, the system MUST compare the sheet's total with every already-submitted total for the same sample at the same table; if any difference exceeds 7 points, the submission MUST be held as provisional and a discrepancy alert opened for the judges involved.
- **FR-032**: A table MUST NOT close while any of its samples has an unresolved discrepancy; resolution means all submitted totals for the sample are within 7 points of each other.

**Table & Event Closing**

- **FR-033**: Any judge of a table MUST be able to trigger "Close Table" once all its evaluations are complete and no discrepancy is unresolved; closing is permanent.
- **FR-034**: After close, the table's evaluations become read-only: create/modify/delete attempts by any user without the organizer role MUST be rejected, including late offline syncs.
- **FR-035**: Organizer corrections after close MUST be recorded with author, timestamp, and change for audit.
- **FR-036**: Closing the event MUST require all tables closed, set the competition to `Finalized`, and trigger background generation of one PDF per evaluation sheet without degrading platform responsiveness.

**Monitoring & Dispatch**

- **FR-037**: The organizer dashboard MUST reflect each completed evaluation in the corresponding table's progress within 1 second, without page reloads or flicker.
- **FR-038**: The organizer MUST be able to open any evaluated sample from the dashboard and read all its submitted evaluations in read-only mode.
- **FR-039**: The organizer MUST be able to remove a judge from a table during the live event; the judge's device MUST reflect the removal immediately and all editing rights over that table's samples MUST be revoked at once, with the action recorded for audit. Evaluations the judge had already submitted remain valid.
- **FR-040**: The results archive MUST be a downloadable ZIP structured `/CompetitionName/ParticipantID/Style_BlindCode.pdf`.
- **FR-041**: On event close, each participant MUST automatically receive an email with their own evaluation sheets attached as PDFs; per-recipient delivery status MUST be visible to the organizer with the ability to retry failures.
- **FR-042**: Once a table closes, the system MUST compute each sample's consolidated score as the arithmetic mean of its submitted totals and expose it to the organizer.

**Operations & Deployment** *(added 2026-07-07)*

- **FR-043**: Every application runtime component (frontend, backend, identity provider) MUST run as an isolated container built reproducibly from source — as does the database in the local environment; images MUST NOT contain secrets or environment-specific configuration.
- **FR-044**: A developer MUST be able to start the complete system locally — database, identity provider, backend, frontend, and mail sink — with a single command, through a single orchestrator whose topology mirrors production.
- **FR-045**: All cloud infrastructure MUST be defined declaratively (infrastructure as code); a fresh environment MUST be provisionable and the full system deployable end to end with a single command and zero manual configuration steps.
- **FR-046**: The production environment MUST host the frontend (publicly reachable), the backend API, and the identity provider (reachable for login flows) as separately deployable containers inside one secured environment boundary; all configuration and secrets are injected at deploy time (environment variables / secret store).
- **FR-047**: The production database MUST be a managed PostgreSQL service outside the container environment, provisioned by the same infrastructure-as-code as the rest of the system; its connection strings are injected into consuming containers as secrets at deploy time, and the provider's point-in-time recovery MUST be documented as the restore procedure (no self-managed backup job).
- **FR-048**: Every service MUST expose health-check endpoints in every environment and emit standardized telemetry. Locally, logs, metrics and traces MUST be visible in the Aspire dashboard. In the cloud, logs MUST be collected by the platform log service (Log Analytics on ACA, CloudWatch Logs on ECS); metrics and traces MUST be exported via OTLP when an OTLP endpoint is configured (none is provisioned in the MVP; see Clarifications 2026-10-11).
- **FR-064**: Image publication and deployment MUST be automated by three separate pipelines: (a) integration — every change merged to `main` that affects build inputs MUST publish `latest` images of all three containers after quality gates pass (documentation-only changes and the release version bump publish nothing, as they change no image content); (b) release — a manually triggered pipeline MUST build a selected branch or commit and publish immutable, semver-tagged images to dedicated release repositories, taking the version from a file in the repository and advancing it for the next release; (c) deploy — a manually triggered, approval-gated pipeline MUST deploy a chosen released version to production. A version, once released, MUST NOT be overwritten.

**Style Reference (US7)**

- **FR-049**: The BJCP 2021 style catalog MUST carry, per style, the full guide description (overall impression, aroma, appearance, flavor, mouthfeel, comments, history, characteristic ingredients, style comparison, vital statistics OG/FG/IBU/SRM/ABV, commercial examples, tags) in addition to code/name/category, and the judge-facing evaluation sheet MUST expose it as an in-app, read-only reference panel for the sample's declared style — available offline, since style data is preloaded read-only master data with no entrant fields (no BR-01 concern).

### Key Entities

- **Competition**: root event record; required: name, venue/location, start date, end date; optional wizard data (description, logo, entry limit, registration window start/end); lifecycle state (`Draft`, `Active`, `In Evaluation`, `Finalized`) with per-state capability gates (FR-006).
- **Style (BJCP 2021 Catalog)**: read-only master data; official code, name, category, plus the full guide description (overall impression, aroma, appearance, flavor, mouthfeel, comments, history, characteristic ingredients, style comparison, vital statistics, commercial examples, tags). Preloaded; target of import matching (FR-010/FR-012) and judge-facing style reference during evaluation (FR-049).
- **Beer Entry (Sample)**: a registered beer; participant (owner), optional collaborators, style, blind code, "Not valid for BOS" flag. Judge-facing views expose only blind code + style.
- **Participant (Brewer)**: entrant identity and contact email; owner of entries; recipient of result PDFs. Never visible to judges.
- **Judge**: platform user with judge role; profile created passively from email; may also be a participant (drives conflict-of-interest rules).
- **Table (Mesa)**: judging unit binding a set of judges and a set of samples; holds the fixed tasting sequence and its open/closed state.
- **Tasting Sequence**: the per-table sample order; unset until a judge fixes it, then immutable and shared by all table members.
- **Evaluation Sheet**: one judge's assessment of one sample; five section scores with caps, per-section comments (≥20 chars), computed total (≤50), lifecycle: draft → submitted (locked for its judge) → provisional while a discrepancy alert is open → read-only for all judges after table close.
- **Discrepancy Alert**: raised when totals for a sample diverge by more than 7 points; tracks involved judges and resolution state; blocks table close while open.
- **Invitation**: dispatched email with temporary credentials; tracks delivery status.
- **Results Package**: generated PDFs per evaluation sheet, ZIP archive, and per-participant email dispatch status.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: Zero brewer-identifying data appears in any judge-facing view, message, or notification across the entire evaluation flow (verified by audit of every judge-facing screen).
- **SC-002**: 100% of evaluations captured offline reach the server exactly once after connectivity returns — no losses and no duplicates — under repeated disconnect/reconnect cycles.
- **SC-003**: Everything a judge types is preserved within 300 ms and survives an app restart or page reload mid-evaluation.
- **SC-004**: A fixed tasting order is visible to all connected table members within 1 second of confirmation.
- **SC-005**: The organizer dashboard reflects a completed evaluation within 1 second, without page reloads.
- **SC-006**: An import of 500 entries with up to 20% style errors can be fully resolved and consolidated in a single session, without restarting the upload.
- **SC-007**: After a table closes, zero score modifications by judges succeed, including delayed offline submissions.
- **SC-008**: 100% of participants receive their evaluation PDFs by email after event close with no manual per-participant action; any failure is visible to the organizer and retryable.
- **SC-009**: A judge can complete and submit an evaluation sheet end to end using only the keyboard, and all judge-facing flows satisfy WCAG 2.1 AA.
- **SC-010**: A first-time judge completes their first evaluation sheet in under 10 minutes without external help or training material, verified in usability testing with at least 5 judges.
- **SC-011**: A fresh cloud environment is provisioned and the full system deployed by executing a single command, with zero manual configuration steps; a fresh local environment starts with a single command.
- **SC-012**: An organizer with multiple competitions can locate and open any existing one from the post-login dashboard in under 10 seconds, without navigating by a directly-typed address.
- **SC-013**: An organizer can import a spreadsheet of 100 judges, correct any flagged rows, and have every judge's account created and ready to notify in a single session, without re-uploading the file.

## Assumptions

- Any judge of a table can rearrange and fix the tasting order; the platform has no separate "table lead" role in the MVP — whoever fixes the order acts as the de facto coordinator and is identified in the UI (derived from backlog US-3.1.2; the actor model's "lead/coordinator" is interpreted as this de facto role).
- Conflict-of-interest detection matches judges to entries via the participant's registered email and declared collaborators from the import file; the import structure therefore includes at least: participant name, participant email, beer name, style (code or name), and optional collaborator emails.
- Blind codes are generated by the system at import consolidation, unique per competition.
- Best of Show and tie-break rounds stay manual and out of scope, but the "Not valid for BOS" flag is recorded and exported so the manual BOS process can honor it.
- Discrepancy resolution requires actual convergence to within 7 points; the MVP offers no organizer override for deadlocks.
- The consolidated score per sample is the arithmetic mean of submitted totals, computed once the table closes.
- Expected scale per event: up to ~500 entries, ~100 judges, ~25 tables; the platform may host multiple competitions but a single live event at a time is the design center.
- Judges use their own mobile devices at venues with intermittent connectivity; offline capability is an architectural property of the evaluation flow, not a feature toggle.
- Authentication, credential lifecycle, and forced password change are delegated to the platform's central identity provider as fixed by the project's approved technology definition.
- A transactional email delivery service is available for invitations and result dispatch (external dependency); in production it is configured via environment variables.
- The concrete containerization, local orchestration, IaC tooling, and cloud target for FR-043–FR-048 are fixed by the project's approved technology definition (constitution, Technology & Architecture Constraints — amended for this feature) rather than restated here.
- Because the production database is a managed service (FR-047), backup retention and point-in-time recovery are the provider's responsibility; the deployment only documents how to use them. The provider's retention window depends on its plan and is an operational choice, not a spec requirement.
- Excluding a row during import correction removes it from the import only; it is reported in the import summary.
- An organizer may own multiple competitions simultaneously (the platform already scopes every competition to its creating organizer); User Story 13 exposes that existing scoping in the UI rather than introducing new multi-tenancy behavior.
- The existing single-email judge registration (User Story 4) remains available alongside the spreadsheet import (User Story 14) for ad-hoc additions after the wizard; the spreadsheet import is the primary path for provisioning the full panel up front, not a replacement for the other.
- BJCP rank, BJCP ID, preferred category, and preferences are stored as informational judge-profile fields for the organizer's own reference; this pass does not add any automated matching or suggestion behavior based on them (e.g., no automatic table assignment) — consistent with how FR-052 initially scoped category definitions to persistence only, before later requirements wired them into validation.
- "Preferred category" values in the judge roster file are free text and are not validated against this competition's own step-3 categories (FR-052) in this pass; a mismatch is not an error.

## Out of Scope (MVP)

- **Tie-break rounds and Best of Show (BOS)**: algorithmic or visual handling of ties and the final BOS round are excluded. These continue on paper, coordinated in person by organizers and head judges. The platform's only contribution is the recorded "Not valid for BOS" eligibility flag on affected entries.
- **Configurable/multi-standard scoring**: only the BJCP 2021 catalog and the fixed five-section score caps (FR-023) are supported; a per-competition choice of scoring standard (e.g. AHA), organizer-editable section caps, or an editable consensus threshold (in place of the fixed 7-point rule of FR-031) are out of scope for the MVP (considered and explicitly rejected, Clarifications 2026-07-21).
- **Preference-driven table suggestions**: using a judge's imported preferred category or free-text preferences (User Story 14) to automatically suggest or assign table placement is out of scope; table assignment (User Story 5) stays a fully manual organizer decision, with the imported fields available only as reference text.
