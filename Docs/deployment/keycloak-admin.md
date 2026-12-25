# Keycloak production administration

Shared by the Azure and AWS deployments. The production image (`infra/keycloak/Dockerfile`) is
hardened; this page lists what that means for operators.

## What the image enforces

- **No admin console UI.** The `admin` feature is disabled at build time (`KC_FEATURES_DISABLED=admin`):
  `<keycloak_url>/admin/` and `/admin/master/console/` answer 404. The **Admin REST API stays on**
  (`admin-api` feature): the API's service account `birrapoint-api-admin` provisions judges and grants
  the sign-up path roles through it, and operators use it for the steps below.
- **Realm (`realm-prod.jq`, applied to `birrapoint-realm.json`)**: brute-force detection with temporary
  lockout (5 failures, 1 min doubling to 15 min, never permanent); password policy
  `length(12) and notUsername and notEmail`; `verifyEmail=true` (anyone can self-register and then obtain
  `ORGANIZER`, `JUDGE` or `BREWER` by a sign-up path, so the address must be proven, ADR-0049); no seeded `organizer` account; the API admin client secret comes only from `API_ADMIN_CLIENT_SECRET`.
  The password policy deliberately has no character-class rules: the temporary judge password the API
  generates (`BuildingBlocks.Keycloak.Admin` `KeycloakAdminClient.GenerateTemporaryPassword`, 24 random base64 characters) does not
  always contain digits or symbols. Adding class rules requires changing that generator first.
- **`verifyEmail` needs working SMTP.** Both Terraform roots require `smtp_host` and
  `smtp_from_address`, but cannot prove the relay works: with a wrong relay nobody can complete
  registration. Check SMTP (a judge invitation, or a self-registration) after the first deploy.
- **Fail-fast**: the container refuses to start when `API_ADMIN_CLIENT_SECRET` is unset or blank
  (after the Dapr secrets are loaded), instead of running with a client nobody can authenticate as.
- **Existing environments**: the realm is imported on the first start only (`IGNORE_EXISTING`). The
  realm hardening reaches a new environment only. For a running one, change the realm settings
  through the Admin REST API (below), or wipe and re-create it. A realm imported while `ORGANIZER` was
  still a default role needs [the role update](#move-an-existing-realm-to-sign-up-path-roles).

## Replace the temporary bootstrap admin

`KC_BOOTSTRAP_ADMIN_USERNAME/PASSWORD` create a *temporary* `admin` in the `master` realm on first
start. Replace it with a permanent administrator, then delete it. With no console, use the Admin REST
API through the public Keycloak URL (PowerShell 5.1 or 7). The bootstrap password is the Terraform
output `keycloak_admin_password`.

```powershell
$kc = '<keycloak_url>'                                    # Terraform output keycloak_url
$boot = terraform -chdir=infra/<azure|aws>/environments/prod output -raw keycloak_admin_password

function Get-KcToken($user, $pass) {
  (Invoke-RestMethod -Method Post -Uri "$kc/realms/master/protocol/openid-connect/token" -Body @{
    grant_type = 'password'; client_id = 'admin-cli'; username = $user; password = $pass }).access_token
}
function Kc($method, $path, $body) {
  $p = @{ Method = $method; Uri = "$kc/admin/realms/$path"; Headers = @{ Authorization = "Bearer $script:tok" } }
  # -InputObject (not a pipe): a pipe unrolls a top-level array, and role-mappings needs `[ {...} ]`.
  if ($null -ne $body) { $p.Body = ConvertTo-Json -InputObject $body -Depth 10; $p.ContentType = 'application/json' }
  Invoke-RestMethod @p
}

# 1. Create the permanent admin. Use a long random password (>= 20 characters, from a password
#    manager): the master realm is internet-reachable and this account has full admin rights.
$tok = Get-KcToken 'admin' $boot
$sec = Read-Host 'New admin password' -AsSecureString      # not echoed
$new = [System.Net.NetworkCredential]::new('', $sec).Password
Kc Post 'master/users' @{ username = 'birrapoint-admin'; enabled = $true; email = '<you@example.com>'
  emailVerified = $true; credentials = @(@{ type = 'password'; value = $new; temporary = $false }) }
$id = (Kc Get 'master/users?username=birrapoint-admin&exact=true')[0].id
Kc Post "master/users/$id/role-mappings/realm" @(Kc Get 'master/roles/admin')

# 2. Authenticate as the new admin, harden the master realm, then delete the bootstrap admin.
$tok = Get-KcToken 'birrapoint-admin' $new
#    The master realm's token endpoint (admin-cli, password grant) is public and `realm-prod.jq` only
#    hardens the birrapoint realm: turn on the same temporary lockout (never permanent) here.
$master = Kc Get 'master'
$master.bruteForceProtected = $true; $master.permanentLockout = $false; $master.failureFactor = 5
$master.waitIncrementSeconds = 60; $master.maxFailureWaitSeconds = 900; $master.minimumQuickLoginWaitSeconds = 60
Kc Put 'master' $master
Kc Get 'master' | Select-Object bruteForceProtected, permanentLockout, failureFactor   # verify: True / False / 5
$bootId = (Kc Get 'master/users?username=admin&exact=true')[0].id
Kc Delete "master/users/$bootId"
Kc Get 'master/users' | Select-Object username
```

The same operations work from inside the container with `kcadm.sh` (`config credentials`, `create
users`, `set-password`, `add-roles --rolename admin`, `delete users/<id>`) where a shell is available
(`az containerapp exec` on Azure; ECS Exec is not enabled on AWS).

After this, `keycloak_admin_password` in Terraform state and Key Vault / Secrets Manager no longer
opens anything: the bootstrap variables are only read on an empty database. Keep a note of the
permanent admin credentials outside the repository.

## Day-2 changes without the console

Use the same `Kc` helper: for example `Kc Get 'birrapoint'` reads the realm and
`Kc Put 'birrapoint' @{ ... }` updates it (send the full representation from the `Get`, edited).
Rotating the API admin client secret: `Kc Get 'birrapoint/clients?clientId=birrapoint-api-admin'`, then
`Kc Put "birrapoint/clients/$cid" ...` with the new `secret`, matching the Key Vault / Secrets
Manager value.

## Move an existing realm to sign-up path roles

A new account holds no BirraPoint role: a sign-up path grants `ORGANIZER`, `JUDGE` or `BREWER`
([ADR-0049](../adrs/0049-role-by-sign-up-path.md)). An existing realm needs the `BREWER` role, and
`ORGANIZER` removed from `default-roles-birrapoint`. Without `BREWER` the brewer path fails; with the old
default every new account is still an organizer.

This needs a realm administrator. The API's service account `birrapoint-api-admin` cannot do it.

**Effect on accounts**: those holding `ORGANIZER` only through the default role (every self-registered
one, judges created by an organizer included) lose it from their next token. Their data is kept. To get it
back they sign out, press "Crear cuenta de organizador" on the welcome page and sign in with the same
account (an account left without any role can also press "Ser organizador"). Tell them beforehand.

With `$kc`, `Get-KcToken` and `Kc` from [the first section](#replace-the-temporary-bootstrap-admin):

```powershell
$tok = Get-KcToken 'birrapoint-admin' (Read-Host 'Admin password')

# 1. Create BREWER (409 Conflict means it already exists).
Kc Post 'birrapoint/roles' @{ name = 'BREWER'; description = 'Brewer who enters beers in competitions' }

# 2. Take ORGANIZER out of the default role.
Kc Delete 'birrapoint/roles/default-roles-birrapoint/composites' @(Kc Get 'birrapoint/roles/ORGANIZER')

# Verify: no ORGANIZER, JUDGE or BREWER in the list, and BREWER exists.
(Kc Get 'birrapoint/roles/default-roles-birrapoint/composites').name
(Kc Get 'birrapoint/roles/BREWER').name
```
