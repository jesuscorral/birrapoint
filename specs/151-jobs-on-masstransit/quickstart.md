# Quickstart: Background jobs on MassTransit (#151)

Validation scenarios for US33–US35. The baseline scenarios of US7/US10 (dispatch) and US14 (judges) in
[specs/001 quickstart](../001-birrapoint-mvp/quickstart.md) still apply unchanged.

1. **US34 — judges** (after PR 1): start the stack (`dotnet run --project src/Aspire/BirraPoint.AppHost`), register two
   judges: each gets a Keycloak account, Mailpit shows no email. Click **Notify** twice quickly: Mailpit shows exactly
   one invitation per judge. Resend one: one more email for that judge only.
   `SELECT "SendQueuedAt" FROM organization."Invitations"` is null for every sent invitation.
2. **US33 — results** (after PR 2): finalize an `InEvaluation` competition with all tables closed. The dispatch page
   shows `Generating PDFs`/`Bundling ZIP` progress, then every participant `Completed`; Mailpit shows one email per
   participant; the ZIP downloads. `publication."ResultsPipelines"` has both stages `Completed`.
3. **US33 — correction**: correct an evaluation of that competition: the downloaded ZIP shows the new total; no new
   email in Mailpit.
4. **US35 — error queue**: `dotnet test tests/BirraPoint.Api.IntegrationTests --filter "FullyQualifiedName~BackgroundWork"`;
   the failing-consumer tests show the message in the consumer's `_error` queue and the status `Failed` with attempts.
5. **US35 — cutover** (before deploying PR 2 and again before PR 3; no competition being finalized):
   `SELECT count(*) FROM jobs."DispatchJobs" WHERE "Status" IN ('Pending','Running')` returns 0; PR 3's startup refuses
   to migrate otherwise.
