# Quickstart & Validation Guide: BirraPoint MVP

**Plan**: [plan.md](./plan.md) · **Contracts**: [contracts/](./contracts/) ·
**Data model**: [data-model.md](./data-model.md)

This is the end-to-end validation guide for the feature. Commands mirror `CLAUDE.md` (Principle X)
— keep both in sync when either changes.

## Prerequisites

- Docker Desktop (container runtime for the Aspire-managed PostgreSQL 16, Keycloak 25+, Mailpit)
- .NET 10 SDK
- No Aspire CLI install needed: `dotnet build`/`dotnet run` get it from NuGet in the version of the AppHost (ADR-0060). A CLI on the `PATH` is only used when you start through it (`aspire run`, VS Code Aspire launch; keep the same major with `aspire update --self`) and by `aspire agent mcp`, which lets coding agents read resource status, logs and traces of the running local stack (ADR-0039)
- Node.js 24+ / npm 10+ (Jest loads `jest.config.ts` via Node's native TS type stripping — no ts-node)
- Cloud deployment only (Azure or AWS, one per deployment): Azure CLI (`az login`), Terraform ≥ 1.9,
  a Docker Hub account (`docker login`), a Neon API key in `NEON_API_KEY`, a CloudAMQP API key in `CLOUDAMQP_APIKEY`, SMTP relay credentials —
  details in `Docs/deployment/azure.md` (AWS: `Docs/deployment/aws.md`)

## Environment up

```bash
# Full local topology with one command (FR-044): .NET Aspire AppHost starts PostgreSQL,
# Keycloak (birrapoint realm auto-imported: roles ORGANIZER/JUDGE, seeded organizer),
# Mailpit (SMTP sink), the backend API (the baseline EF migration incl. BJCP 2021 seed applied
# on startup in Development) and the Angular frontend.
dotnet run --project src/Aspire/BirraPoint.AppHost
# Aspire dashboard (resources, logs, traces, health): https://localhost:17202, login URL
# printed on startup
# API: http://localhost:5121 · https://localhost:7075 (OpenAPI at /openapi/v1.json; full
# endpoint surface in contracts/rest-api.md) · PWA: http://localhost:4200 · Keycloak: http://localhost:8081

# Frontend-only iteration (optional, API already running):
cd src/Birrapoint.Web && npm ci && npm start
```

### Reset the local database (ADR-0041)

Tables live in one schema per module and the history in `migrations`. A volume built before that
(history in `public.__EFMigrationsHistory`) is refused: the `api` resource stops at startup with a
log line that names the **Reset database** command. Postgres, Keycloak and Mailpit stay up.

In the Aspire dashboard open the `db` resource → **Reset database** (or the Aspire MCP
`execute_resource_command` on `db`, main session only). It drops and recreates only the
`birrapoint` database, then restarts `api`, which rebuilds it from the baseline. Competition data is
lost; Keycloak accounts are kept. Never remove the Docker volume for this: it also wipes Keycloak.

Configuration is environment-variable driven (no secrets in the repo or in any image):
`ConnectionStrings__db` (+ `ConnectionStrings__dbDirect` for migrations in the cloud),
`Database__MigrateOnStartup`, `Keycloak__Authority`, `Keycloak__AdminClientId/Secret`,
`Smtp__Host/Port/Username/Password/UseStartTls/From`, `Frontend__BaseUrl`, and the optional pair
`Stripe__SecretKey`/`Stripe__WebhookSecret` — supplied locally by
the AppHost; in the cloud the non-secret ones are Container Apps env vars and the secret ones
(`ConnectionStrings__*`, `Keycloak__AdminClientSecret`, `Smtp__Password`, `Stripe__*`) are read from Key Vault
through the Dapr secret store when `Dapr__SecretStore` is set (Neon pooled endpoint for runtime,
direct endpoint for migrations; ADR-0021). The PWA reads `/config.json` at startup
(`src/Birrapoint.Web/public/config.json` locally; generated from env vars by the web container).

## Payments (optional, US52)

Payments are off by default: the stack starts as usual and only an attempt to use them fails.
Organizers connect their account on `/organizer/payments`. A competition with a price sends brewers to Stripe, and the
signed webhook of Stripe confirms the payment (scenario 69).

The procedure below has not been run against real Stripe yet. Without keys, payments are verified by
`dotnet test tests/BuildingBlocks/BuildingBlocks.Payments.Tests` and by `npm run e2e:stack`, which uses the simulated provider
when it starts the stack itself. A stack started by hand needs `Payments__Provider=Simulated` in the environment of the AppHost.

Needs a Stripe account in test mode with Connect enabled, and the Stripe CLI (`stripe login`).

1. Start the listener and copy the signing secret (`whsec_...`) it prints. It forwards the events of
   the platform and of connected accounts:

   ```bash
   stripe listen --events checkout.session.completed,checkout.session.expired,account.updated \
     --forward-to localhost:5121/api/v1/webhooks/stripe \
     --forward-connect-to localhost:5121/api/v1/webhooks/stripe
   ```

2. Store both values as user secrets of the AppHost project, then start or restart the AppHost:

   ```bash
   dotnet user-secrets set "Parameters:stripe-secret-key" "sk_test_..." --project src/Aspire/BirraPoint.AppHost
   dotnet user-secrets set "Parameters:stripe-webhook-secret" "whsec_..." --project src/Aspire/BirraPoint.AppHost
   ```

3. As an organizer open `/organizer/payments`, press "Conectar con Stripe" and complete Stripe's pages with its test data.
   The listener shows `account.updated` answered with `200`.

Use test keys only: a live key stops the API at startup outside production. Set both values or
neither: with only one, the API does not start. Never put them in a file of the repository. To turn
payments off again, remove both with `dotnet user-secrets remove "<name>" --project ...`.

## Cloud deployment (SC-011)

Azure shown; the AWS target (`infra/aws/environments/prod`, ADR-0023) mirrors it with its own root, workspace,
workflow and teardown (commands below).

```bash
# One-time: az login; terraform login; set image_namespace + smtp_* in infra/azure/environments/prod/prod.tfvars
# (committed, non-secret); put smtp_password, dockerhub_username, dockerhub_token in the git-ignored
# infra/azure/environments/prod/terraform.tfvars or TF_VAR_* (secrets only).
# State: HCP Terraform workspace birrapoint-azure-prod in Local execution mode (ADR-0022, ADR-0046).
# Images are published to Docker Hub by GitHub Actions (ci.yml: latest; release.yml: X.Y.Z).
export TF_CLOUD_ORGANIZATION=<org> TF_WORKSPACE=birrapoint-azure-prod NEON_API_KEY=<neon api key> CLOUDAMQP_APIKEY=<cloudamqp api key>
terraform -chdir=infra/azure/environments/prod init
terraform -chdir=infra/azure/environments/prod apply -var-file=prod.tfvars -var release_version=X.Y.Z \
    [-var api_version=X.Y.Z] [-var web_version=X.Y.Z] [-var keycloak_version=X.Y.Z]
# Creates the ACA environment, the three Container Apps (web public, API internal-only, Keycloak
# public) and the Neon project with databases `birrapoint` + `keycloak`. Prints web_url /
# keycloak_url. release_version is required (`latest` allowed explicitly); `latest` does not re-pull on an existing environment, so
# later deployments use release versions (the same apply with new versions, or deploy-azure.yml).
./infra/azure/scripts/teardown.ps1 [-WhatIf]   # removes everything, data included
```

AWS equivalent (AWS CLI signed in, `TF_WORKSPACE` = the AWS workspace; guide `Docs/deployment/aws.md`):

```bash
terraform -chdir=infra/aws/environments/prod init
terraform -chdir=infra/aws/environments/prod apply -var-file=prod.tfvars -var release_version=X.Y.Z
gh workflow run deploy-aws.yml -f version=X.Y.Z   # CI path (aws-production approval)
./infra/aws/scripts/teardown.ps1 [-WhatIf]                # removes everything, data included
```

Restore: Neon point-in-time recovery, procedure in `Docs/deployment/azure.md` (FR-047).

Local production-image smoke (no Azure needed): build the three images
(`docker build -f src/BirraPoint.Host/Dockerfile .`, `docker build src/Birrapoint.Web`,
`docker build infra/keycloak`) and run them on one Docker network with a `postgres:16`
container; the web container needs `API_UPSTREAM=http://<api container>:8080` and
`KEYCLOAK_URL`.

## Test commands

```bash
# Backend unit (handlers + validators)
dotnet test tests/BirraPoint.Api.UnitTests

# Backend contract/integration (WebApplicationFactory + Testcontainers PostgreSQL)
dotnet test tests/BirraPoint.Api.IntegrationTests

# Single test
dotnet test tests/BirraPoint.Api.UnitTests --filter "FullyQualifiedName~SubmitEvaluation"

# Frontend unit / E2E (incl. offline + axe accessibility suites)
cd src/Birrapoint.Web && npx jest
cd src/Birrapoint.Web && npm run e2e:stack            # starts the AppHost if needed, runs playwright test -c e2e, stops what it started
cd src/Birrapoint.Web && npm run e2e:smoke            # only the @smoke subset
cd src/Birrapoint.Web && npm run e2e                  # same suite against an already running stack
cd src/Birrapoint.Web && npx ng lint
cd src/Birrapoint.Web && npm run format:check

# Bundle size gate (Principle IX, 500 KB gzipped initial bundle)
cd src/Birrapoint.Web && npm run build:budget

# API performance budgets (Principle IX, reads p95 <200ms / writes p95 <500ms) — needs a
# pre-obtained ORGANIZER/JUDGE bearer token; see the script's header comment
k6 run tests/perf/api-budgets.js
```

## BuildingBlocks refactor validation (ADR-0037)

Each block extraction (DaprSecrets, Keycloak, ProblemDetails/Validation, Jobs) is a
no-behaviour-change refactor. Before its PR is Done:

```bash
dotnet build BirraPoint.sln                                   # 0 warnings
dotnet test tests/BuildingBlocks/BuildingBlocks.<X>.Tests      # block tests + independence tests
dotnet test tests/BirraPoint.Api.UnitTests                     # incl. Architecture tests
dotnet test tests/BirraPoint.Api.IntegrationTests              # contract tests unchanged and green
dotnet format BirraPoint.sln --verify-no-changes
# Audit only: the model must not change the schema (expect empty Up/Down, then remove it)
dotnet ef migrations add VerifyNoSchemaChange --project src/BirraPoint.Common --startup-project src/BirraPoint.Host --context AuditDbContext --output-dir Persistence/Audit/Migrations
```

| Block | Extra check | Expected |
|---|---|---|
| DaprSecrets | `keycloak-dapr-secrets` CI job; API starts locally without `Dapr:SecretStore` | No sidecar needed locally; cloud secret names unchanged |
| Keycloak | Scenarios 1 and 49 below | Sign-in, role landing and the role of each sign-up path behave as before |
| ProblemDetails / Validation | Error-catalog contract tests | Same `type`, `status`, `title` and `errors` for every catalogued error |
| Jobs | Scenario 10 below; `DispatchConcurrencyTests` | Jobs claimed once, retried with backoff, `DispatchProgress` unchanged |

## End-to-end validation scenarios

Each scenario maps to a spec user story (US) and must pass before that story is Done.

| # | Scenario (US) | Steps | Expected |
|---|---------------|-------|----------|
| 1 | Access & roles (US1) | Open `:4200` unauthenticated → verify public welcome landing (no competition data, sign-in/create-account visible) → sign in as seeded organizer; repeat as a judge | Welcome page shown with no competition data before sign-in; choosing sign-in reaches Keycloak; organizer lands on dashboard, judge on "my tables" |
| 2 | Wizard & drafts (US2) | Create competition, leave step 2 via "Guardar borrador", reopen; separately, walk all 6 steps to completion (Basics → Details → Categories → Cervezas → Jueces → Mesas) | Draft state persisted; wizard resumes with data intact; "Siguiente" disabled until name/venue/dates valid; step 5's "Continuar" advances to step 6 (table setup, US5) rather than exiting the wizard; step 6's own action returns to the dashboard |
| 5 | Tables & COI (US5) | Assign a judge who owns an assigned beer; then a judge-entrant without direct collision | `409 conflict-of-interest` with judge+entries; second case saves and flags all their entries `NotValidForBos` |
| 6 | Order & sequence (US6) | Two judge browser sessions on one table; fix order in one | Other session reorders ≤1 s and locks; sheets openable only in fixed sequence, only after order fixed and state `InEvaluation` |
| 7 | Offline evaluation (US7) | Playwright `context.setOffline(true)` mid-sheet; restart page; go online | Badge shown; draft intact after reload (≤300 ms saves); exactly one evaluation server-side after replay (idempotency) |
| 8 | Close & immutability (US8) | Complete all sheets, close table; attempt judge edit + late offline sync; organizer correction | Judge mutations `409 table-closed`; organizer edit succeeds and lands in AuditLog |
| 9 | Live dashboard (US9) | Dashboard open while judge submits | Progress updates ≤1 s, no reload; audit drill-down read-only |
| 10 | Finalize & dispatch (US10) | Close all tables, finalize | ZIP hierarchy `/Competition/Participant/Style_BlindCode.pdf`; every participant email in Mailpit; per-recipient status + retry works |
| 11 | Discrepancy (US11) | Two judges score one sample 15 pts apart | Second submit `PendingConsensus` + alert both sessions; close blocked; adjust within 7 → resolved |
| 12 | Live removal (US12) | Remove judge from live table via dashboard | Judge session ejected instantly; their sync attempts `404/409`; submitted evaluations remain in audit |
| 13 | Competition selection (US13) | Log in as an organizer owning 2+ competitions in different states; select one, then separately start a new one; confirm-advance a `Draft` competition to `Active` from the dashboard; attempt advancing to `Finalized` with an open table | Dashboard lists all owned competitions with name/venue/dates/state; selecting one opens the wizard (`Draft`), the wizard's table step `?step=6` (`Active`) or the live monitor (`In Evaluation`/`Finalized`, which links to the read-only wizard — FR-061); "Nueva competición" opens the wizard empty; zero owned competitions shows an empty state with a create action; confirmed advance moves the badge to "Activa" with no reload; `Finalized` attempt with an open table is blocked and lists which table(s) |
| 46 | Publish and public pages (US46–US48) | Publish a draft without registration dates; complete it, publish and copy the link; signed out, go from the welcome page to the listing and the detail; repeat with a closed window; open an unknown slug | First attempt refused naming what is missing; then `Active` with a public link; the listing shows it and never a `Draft`; the two registration actions appear only as FR-194 says and lead to the sign-in; the unknown slug shows "not found" |
| 49 | Role by sign-up path (US49–US51) | Create an account from each of the three buttons and one from the plain sign-in; use the brewer button with the judge account; open a return link by hand; sign in with one, two and three roles | Each account holds exactly the role of its button, the plain one none; judge and brewer land on the registration page of their competition, the organizer on the dashboard; the existing account keeps its roles; the link by hand asks for confirmation first; several roles get the picker with only those held |
| 52 | Payment notifications (US52) | Run the block's tests. Then set test keys, run `stripe listen` and trigger a test event ([Payments](#payments-optional-us52)) | The tests pass without keys or network: a signed notification is accepted and one with a changed body is refused. The manual check needs a Stripe test account and has not been run yet |
| 54 | Judge applications (US54–US56) | Apply as a judge from the public page and open the form of a second competition; withdraw there and apply again; as the organizer accept one application and reject another; seat the accepted judge and try to reject them; start the evaluation and try to decide | Second form already filled in; statuses shown in "Mis solicitudes"; one email per decision in Mailpit; only the accepted judge on the table board; an entry of theirs is not valid for Best of Show before any seat; the seated judge cannot be rejected; no decision once in evaluation |
| 57 | Brewer registers beers (US57–US59) | From the public page register two beers, one with a collaborator; send the same form twice; open the form of a second competition; fill the last places and try one more; as the organizer seat the brewer, who is also a judge, with their own beer | Both beers in the organizer's list with blind codes that the brewer never sees; registered once; one email in Mailpit; details filled in; the refusal says how many can be added; seating refused with a conflict of interest |
| 60 | Judge allergies (US60, US61) | Apply as a judge declaring gluten and another allergy, first without the consent; open the form of a second competition; accept the judge and open the table board; change the answer from "Mis solicitudes"; as another judge at the same table open it; start the evaluation and try to change it | Refused without consent; second form filled in with the consent unticked; the review and the board show what was declared, with the change after a reload; the other judge sees nothing about it; no change once in evaluation |
| 62 | Mis cervezas (US62–US64) | As a brewer with beers in two competitions open "Mis cervezas"; correct one, with the same beer open in another tab, and save both; add a beer from the page; fill the competition, withdraw a beer and register another; as the organizer seat one and try to change it as the brewer; close the registration | Both competitions listed without blind codes; the second tab is refused and can load the current data; the withdrawn beer disappears for the organizer and frees its place; the seated beer and, after the window, all of them are read-only with the reason |
| 65 | Stripe account (US65–US67) | With the simulated provider, as an organizer open "Cobros" from the competitions list and press "Conectar con Stripe"; come back; open the page with an expired link; send a forged notification. Notifications that change the status: `StripeWebhookApiTests` | "Sin conectar" and the notice about Spain before leaving; "Lista para cobrar" on returning without reloading; a notice when the link expired; the forged one is refused |
| 68 | Paid entries (US68–US71) | With the simulated provider, as an organizer without an account set a price; connect the account, set 8,50 € and publish; as a brewer open the public page and register two beers; come back from the payment page without paying; continue from "Mis cervezas"; cancel; try to change the price before and after | The price is refused until the account can charge; the form shows 2 × 8,50 € = 17,00 €; the return page says pending with the time limit; continuing reaches the same page; cancelling withdraws both and frees their places; the price is fixed only while they hold them |
| 69 | Payment confirmation (US72–US74) | With the simulated provider, register two beers in a competition with a price; ask `/simulated-payments` for the paid notification and post it to the webhook while the payment page is open; post it again; withdraw one beer; register another, start the evaluation before paying it and post its paid notification | The page changes to paid by itself; one confirmation email with both beers; the repeat changes nothing; withdrawing warns that the money is not returned automatically; the second payment is shown as charged but not registered, and the organizer and the brewer get one email each |
| 75 | Judges by link (US75, US76) | As an organizer open the judges step of a draft; publish and copy the link; open it in another session, apply as a judge, accept them and seat them; call `POST .../judges` and open `/organizer/competitions/{id}/judges`; start the evaluation and open the step again | The draft explains that judges can apply once published; the copied link opens the competition; the judge is offered on the table board; both old addresses do not exist; the link is gone once the evaluation starts |
| 77 | Beers step (US77, US78) | As an organizer open the beers step of a draft; publish and copy the link; open it in another session and register two beers as a brewer; open the step again; call `POST .../imports/beers`; start the evaluation and open the step once more | The draft explains that brewers can register once published; the copied link opens the competition; both beers are listed with blind code, name, category and style; the old address does not exist; once the evaluation starts the link is gone and the list stays |
| 79 | Entries list and export (US79, US80) | With the simulated provider and a competition with a price, register beers as two brewers; confirm one payment and withdraw a paid beer; as the organizer open the beers step, filter by payment status and by text, clear the filters and download the file with a filter on | Every beer is listed with its brewer, status and payment status; the filters combine and announce the count; the file has every beer, whatever the filter; the table board still offers only the registered ones |
| 81 | Erase my data (US81–US83) | As a brewer with a beer in an open competition open "Ajustes", read what happens, type the word and confirm; try to sign in again; as the organizer open the entries. As an accepted judge of a competition in evaluation ask for the same. In a finished competition erase one of its judges and download the results again | The brewer is signed out and the account no longer exists; the beer is withdrawn and belongs to "Participante eliminado", without email; the judge is refused and the page names the competition; the new sheets say "Juez anónimo" with the same scores, and nobody gets an email |
| 84 | Score bars (US84) | As a judge open a sheet on a phone size; score the sections by touch and by keyboard, give a 0 in one and leave another untouched; open the summary; reload without connection | Each bar shows 0, its maximum and the score; the untouched section says "Sin puntuar" and the sheet cannot be sent; the 0 counts; after the reload everything is as it was |
| 85 | Tasting order screen (US85) | As a judge open a table at 360 px wide, before and after fixing the order; move a sample with its buttons | Nothing is cut off and there is no sideways scroll; every button is at least 44 px; the state of each sample is told apart without colour |
| 86 | Same look and language (US86) | Go through the dashboard, progress, results and judge screens | Same buttons, badges and dialogs everywhere, and every text in Spanish |
| 87 | Errors in Spanish (US87) | As an organizer create two tables with the same name; send a competition form with a field the API rejects; make a results email fail and open the results screen; repeat an action without connection | Each message is in Spanish and says what to do; the rejected field has its message next to it; the failed email shows a sentence and, below it, the technical detail in English; without connection the message says to check it |
| 88 | Tables board in Spanish (US88) | Open the table step; open a beer and a judge; seat a judge with a beer of their own; seat a judge who is also a brewer; go through the page with a screen reader | Every text and accessible name is in Spanish, also in the dialogs and the Best of Show notice; the page declares Spanish and the BJCP guide English |
| 89 | Progress by table and beer (US89) | With a table of two judges and two beers in evaluation, open its progress; submit an evaluation as a judge; remove a judge who had submitted one | Each beer says how many of its judges have evaluated it; it changes in ≤1 s without reloading; the removed judge no longer counts and nothing passes 100% |
| 90 | Inside a table (US90) | From the progress open the table; submit two evaluations more than 7 points apart; look by judge and by beer; open its address as another organizer and as a judge | The state of each judge with each beer; the discrepancy with its judges and totals; the removed judge marked as such; nobody else reaches it |
| 91 | What a judge wrote (US91) | From the table open a judge who sent a sheet with descriptors and feedback and has another beer pending | Scores, comments, total, descriptors, feedback and state of the first; the second pending; no way to change anything |
| 92 | Background work through the broker (US92) | With the stack on RabbitMQ finalize a competition; stop the broker, finalize another and start it again | PDFs, archive and one email per participant, once; the second competition is finalized at once and its emails arrive within 2 minutes of the return of the broker |
| 93 | Local broker (US93) | Start the stack; open the console of `rabbitmq` from the Aspire dashboard; start it again with `Messaging__Transport__Type=Postgres` | One queue per reaction in the console; without the broker everything works on PostgreSQL |
| 94 | Managed broker (US94) | Run the infrastructure tests of both clouds; a human applies one and looks at the settings of the API | Tests pass without an account; each deployment has its CloudAMQP instance and its address is only in the secret store |
| E1 | Whole journey of a paid competition (US46, US49, US54, US68, US72, US6, US7) | With the simulated provider, as an organizer connect the account, set 8,50 € and publish; from the public page create a judge account and apply; accept the judge; from the public page create a brewer account, register two beers and pay them; seat the judge with both beers and start the evaluation; as the judge fix the order and evaluate both. Test: `e2e/paid-competition-journey.spec.ts` | Every step follows from the one before without other accounts or data; both beers are registered once paid; both evaluations are accepted; no API response or realtime message that the judge receives has the brewer's name or email or the name of a beer |

## Quality gates (constitution)

- All endpoints exercised by contract tests asserting status codes, ProblemDetails `type` URNs,
  and — for judge-facing payloads — the **absence** of entrant fields (BR-01 structural test).
- `npm run e2e:stack -- a11y` runs axe-core (`src/Birrapoint.Web/e2e/a11y/routes.a11y.spec.ts`) against every
  organizer and judge route in `app.routes.ts` (WCAG 2.1 AA, SC-009) — a merge gate.
- Performance: dashboard latency (scenario 9) and draft-save timing (Jest fake-timer coverage in
  `sync.service.spec.ts`, more precise than an E2E wall-clock assertion) both within budget; API
  p95 budgets verified with `k6 run tests/perf/api-budgets.js`; initial bundle gzip size gated by
  `npm run build:budget` (500 KB, Principle IX).
- Operations: health endpoints for every service; locally logs, metrics and traces in the Aspire
  dashboard; in the cloud, service logs in Log Analytics (ACA) or CloudWatch Logs (ECS), metrics
  and traces only where an OTLP endpoint is configured (FR-048, Clarifications 2026-10-11); a fresh `terraform apply` into a clean resource group + Neon project
  completes with zero manual steps beyond the documented prerequisites (SC-011); Neon's
  point-in-time recovery documented as the restore path in place of a self-managed backup job
  (FR-047).
