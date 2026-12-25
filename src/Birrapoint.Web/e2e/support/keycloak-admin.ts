// Test-only helper around Keycloak's Admin REST API, used to provision/clean up accounts and to
// read or grant their realm roles. Deliberately NOT editing infra/keycloak/birrapoint-realm.json: Keycloak only
// imports that file once at container start, so seeding a fixed judge credential there would make
// the first test run pass and every rerun after it flaky (the temp password would already be
// consumed/changed). Values below mirror src/Birrapoint.Web/public/config.json and the
// `birrapoint-api-admin` service-account client in infra/keycloak/birrapoint-realm.json — the
// client secret is the same committed LOCAL-DEV placeholder already used by Program.cs/AppHost.cs
// (FR-046; production injects a real one and never runs this suite against it).

import { KEYCLOAK_ORIGIN as KEYCLOAK_URL } from './env';

const REALM = 'birrapoint';
const ADMIN_CLIENT_ID = 'birrapoint-api-admin';
const ADMIN_CLIENT_SECRET = 'dev-only-secret-change-me';

export interface ProvisionedJudge {
  id: string;
  email: string;
  tempPassword: string;
}

interface KeycloakRole {
  id: string;
  name: string;
}

async function getAdminToken(): Promise<string> {
  const response = await fetch(`${KEYCLOAK_URL}/realms/${REALM}/protocol/openid-connect/token`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
    body: new URLSearchParams({
      grant_type: 'client_credentials',
      client_id: ADMIN_CLIENT_ID,
      client_secret: ADMIN_CLIENT_SECRET,
    }),
  });
  if (!response.ok) {
    throw new Error(
      `Keycloak admin token request failed: ${response.status} ${await response.text()}`,
    );
  }
  const body = (await response.json()) as { access_token: string };
  return body.access_token;
}

// Mirrors the shape the app's KeycloakAdminClient will use in-app: temporary password + required
// action UPDATE_PASSWORD, so the forced-change flow this spec asserts is the real one (FR-003).
// Creation time of the password credential each pre-created judge started with. A password reset
// (PUT reset-password) keeps the credential id but stamps a new `createdDate`, so a different value
// proves the app's provisioning ran.
const preCreatedCredentialDates = new Map<string, number>();

async function getPasswordCredentialDate(
  userId: string,
  headers: HeadersInit,
): Promise<number | null> {
  const response = await fetch(
    `${KEYCLOAK_URL}/admin/realms/${REALM}/users/${userId}/credentials`,
    {
      headers,
    },
  );
  if (!response.ok) {
    throw new Error(
      `Keycloak credentials lookup failed: ${response.status} ${await response.text()}`,
    );
  }
  const credentials = (await response.json()) as { type: string; createdDate: number }[];
  return credentials.find((credential) => credential.type === 'password')?.createdDate ?? null;
}

export async function createJudgeUser(email: string): Promise<ProvisionedJudge> {
  const token = await getAdminToken();
  const tempPassword = `Temp-${crypto.randomUUID()}`;
  const authHeader = { Authorization: `Bearer ${token}` };

  const createResponse = await fetch(`${KEYCLOAK_URL}/admin/realms/${REALM}/users`, {
    method: 'POST',
    headers: { ...authHeader, 'Content-Type': 'application/json' },
    body: JSON.stringify({
      username: email,
      email,
      // firstName/lastName avoid Keycloak's default User Profile config adding an unplanned
      // VERIFY_PROFILE required action after UPDATE_PASSWORD — a real invited judge would
      // always have these, so this keeps the test flow representative rather than a workaround.
      firstName: 'Test',
      lastName: 'Judge',
      enabled: true,
      emailVerified: true,
      requiredActions: ['UPDATE_PASSWORD'],
      credentials: [{ type: 'password', value: tempPassword, temporary: true }],
    }),
  });
  if (!createResponse.ok) {
    throw new Error(
      `Keycloak user creation failed: ${createResponse.status} ${await createResponse.text()}`,
    );
  }
  const location = createResponse.headers.get('Location');
  if (!location) {
    throw new Error('Keycloak user creation response is missing the Location header');
  }
  const id = location.substring(location.lastIndexOf('/') + 1);

  // Looked up via the user-scoped "available roles" endpoint rather than the realm-scoped
  // /admin/realms/{realm}/roles/{name}: the latter requires the realm-management `view-realm`
  // permission, which the birrapoint-api-admin service account (manage-users/view-users only,
  // per infra/keycloak/birrapoint-realm.json) doesn't have.
  const availableRolesResponse = await fetch(
    `${KEYCLOAK_URL}/admin/realms/${REALM}/users/${id}/role-mappings/realm/available`,
    { headers: authHeader },
  );
  if (!availableRolesResponse.ok) {
    throw new Error(
      `Keycloak available-roles lookup failed: ${availableRolesResponse.status} ${await availableRolesResponse.text()}`,
    );
  }
  const availableRoles = (await availableRolesResponse.json()) as KeycloakRole[];
  const judgeRole = availableRoles.find((role) => role.name === 'JUDGE');
  if (!judgeRole) {
    throw new Error('JUDGE realm role not found among roles available to the new user');
  }

  const assignResponse = await fetch(
    `${KEYCLOAK_URL}/admin/realms/${REALM}/users/${id}/role-mappings/realm`,
    {
      method: 'POST',
      headers: { ...authHeader, 'Content-Type': 'application/json' },
      body: JSON.stringify([judgeRole]),
    },
  );
  if (!assignResponse.ok) {
    throw new Error(
      `Keycloak JUDGE role assignment failed: ${assignResponse.status} ${await assignResponse.text()}`,
    );
  }

  const initialCredentialDate = await getPasswordCredentialDate(id, authHeader);
  if (initialCredentialDate !== null) {
    preCreatedCredentialDates.set(email, initialCredentialDate);
  }

  return { id, email, tempPassword };
}

export interface ProvisionedOrganizer {
  id: string;
  email: string;
  password: string;
}

/**
 * Creates a second organizer with a permanent password (no forced change), for specs that need two
 * distinct organizers (ownership isolation, FR-050). The realm default role carries no BirraPoint
 * role (FR-195), so ORGANIZER is assigned explicitly.
 */
export async function createOrganizerUser(email: string): Promise<ProvisionedOrganizer> {
  const token = await getAdminToken();
  const password = `Org-${crypto.randomUUID()}`;
  const authHeader = { Authorization: `Bearer ${token}` };

  const createResponse = await fetch(`${KEYCLOAK_URL}/admin/realms/${REALM}/users`, {
    method: 'POST',
    headers: { ...authHeader, 'Content-Type': 'application/json' },
    body: JSON.stringify({
      username: email,
      email,
      firstName: 'Test',
      lastName: 'Organizer',
      enabled: true,
      emailVerified: true,
      credentials: [{ type: 'password', value: password, temporary: false }],
    }),
  });
  if (!createResponse.ok) {
    throw new Error(
      `Keycloak user creation failed: ${createResponse.status} ${await createResponse.text()}`,
    );
  }
  const location = createResponse.headers.get('Location');
  if (!location) {
    throw new Error('Keycloak user creation response is missing the Location header');
  }
  const id = location.substring(location.lastIndexOf('/') + 1);

  const availableRolesResponse = await fetch(
    `${KEYCLOAK_URL}/admin/realms/${REALM}/users/${id}/role-mappings/realm/available`,
    { headers: authHeader },
  );
  if (!availableRolesResponse.ok) {
    throw new Error(
      `Keycloak available-roles lookup failed: ${availableRolesResponse.status} ${await availableRolesResponse.text()}`,
    );
  }
  const organizerRole = ((await availableRolesResponse.json()) as KeycloakRole[]).find(
    (role) => role.name === 'ORGANIZER',
  );
  if (organizerRole) {
    const assignResponse = await fetch(
      `${KEYCLOAK_URL}/admin/realms/${REALM}/users/${id}/role-mappings/realm`,
      {
        method: 'POST',
        headers: { ...authHeader, 'Content-Type': 'application/json' },
        body: JSON.stringify([organizerRole]),
      },
    );
    if (!assignResponse.ok) {
      throw new Error(
        `Keycloak ORGANIZER role assignment failed: ${assignResponse.status} ${await assignResponse.text()}`,
      );
    }
  }

  return { id, email, password };
}

// Read-only regression helper: confirms a judge provisioned through the real
// app code path (KeycloakAdminClient, via judge registration or roster import + "Notificar")
// actually ended up with the JUDGE realm role assigned — the bug this branch fixes is that it
// previously never did, so every invited judge got 403 on every judge endpoint forever. Looks the
// user up by email (the app-provisioned path doesn't hand the test its Keycloak user id the way
// createJudgeUser above does) then reads its *assigned* realm roles.
export async function getUserRealmRoles(email: string): Promise<string[]> {
  const token = await getAdminToken();
  const authHeader = { Authorization: `Bearer ${token}` };

  const lookupResponse = await fetch(
    `${KEYCLOAK_URL}/admin/realms/${REALM}/users?email=${encodeURIComponent(email)}&exact=true`,
    { headers: authHeader },
  );
  if (!lookupResponse.ok) {
    throw new Error(
      `Keycloak user lookup by email failed: ${lookupResponse.status} ${await lookupResponse.text()}`,
    );
  }
  const users = (await lookupResponse.json()) as { id: string }[];
  const user = users[0];
  if (!user) {
    throw new Error(`No Keycloak user found with email ${email}`);
  }

  // Assigned realm roles (not "available" ones, unlike createJudgeUser's lookup above) — the
  // realm-scoped listing endpoint requires the realm-management `view-realm` permission, which the
  // birrapoint-api-admin service account (manage-users/view-users only, per
  // infra/keycloak/birrapoint-realm.json) doesn't have, so this user-scoped mapping endpoint is
  // used instead, same reasoning as the comment at lines 80-83 above.
  const rolesResponse = await fetch(
    `${KEYCLOAK_URL}/admin/realms/${REALM}/users/${user.id}/role-mappings/realm`,
    { headers: authHeader },
  );
  if (!rolesResponse.ok) {
    throw new Error(
      `Keycloak realm role-mappings lookup failed: ${rolesResponse.status} ${await rolesResponse.text()}`,
    );
  }
  const roles = (await rolesResponse.json()) as KeycloakRole[];
  return roles.map((role) => role.name);
}

// Sync point for asserting an absence: judge accounts are created by a background consumer
// (FR-014), so once the user exists the provisioning step has run and any unwanted follow-up
// delivery would be queued behind it. Resolves true when the user is found, polling until timeout.
export async function keycloakUserExists(email: string): Promise<boolean> {
  const token = await getAdminToken();
  const response = await fetch(
    `${KEYCLOAK_URL}/admin/realms/${REALM}/users?email=${encodeURIComponent(email)}&exact=true`,
    { headers: { Authorization: `Bearer ${token}` } },
  );
  if (!response.ok) {
    throw new Error(
      `Keycloak user lookup by email failed: ${response.status} ${await response.text()}`,
    );
  }
  return ((await response.json()) as unknown[]).length > 0;
}

// True once the app's provisioning of the judge account (R-20/FR-014) has finished. A judge the
// spec pre-created already has a password credential, so provisioning shows up as that credential
// being reset (new creation time); an account the app creates itself is ready once it holds a password.
export async function keycloakProvisioningFinished(email: string): Promise<boolean> {
  const token = await getAdminToken();
  const headers = { Authorization: `Bearer ${token}` };
  const lookup = await fetch(
    `${KEYCLOAK_URL}/admin/realms/${REALM}/users?email=${encodeURIComponent(email)}&exact=true`,
    { headers },
  );
  if (!lookup.ok) {
    throw new Error(
      `Keycloak user lookup by email failed: ${lookup.status} ${await lookup.text()}`,
    );
  }
  const user = ((await lookup.json()) as { id: string }[])[0];
  if (!user) {
    return false;
  }
  const credentialDate = await getPasswordCredentialDate(user.id, headers);
  const initialCredentialDate = preCreatedCredentialDates.get(email);
  return initialCredentialDate !== undefined
    ? credentialDate !== null && credentialDate !== initialCredentialDate
    : credentialDate !== null;
}

export type BirraPointRole = 'ORGANIZER' | 'JUDGE' | 'BREWER';

const BIRRAPOINT_ROLES: readonly string[] = ['ORGANIZER', 'JUDGE', 'BREWER'];

async function findUserId(email: string, headers: HeadersInit): Promise<string | null> {
  const response = await fetch(
    `${KEYCLOAK_URL}/admin/realms/${REALM}/users?email=${encodeURIComponent(email)}&exact=true`,
    { headers },
  );
  if (!response.ok) {
    throw new Error(
      `Keycloak user lookup by email failed: ${response.status} ${await response.text()}`,
    );
  }
  return ((await response.json()) as { id: string }[])[0]?.id ?? null;
}

/**
 * The BirraPoint roles the account effectively holds, sorted. Effective, not only assigned: a role
 * inherited from the realm default role would be invisible in the assigned mappings (FR-195).
 */
export async function getBirraPointRoles(email: string): Promise<string[]> {
  const headers = { Authorization: `Bearer ${await getAdminToken()}` };
  const id = await findUserId(email, headers);
  if (!id) {
    throw new Error(`No Keycloak user found with email ${email}`);
  }
  const response = await fetch(
    `${KEYCLOAK_URL}/admin/realms/${REALM}/users/${id}/role-mappings/realm/composite`,
    { headers },
  );
  if (!response.ok) {
    throw new Error(
      `Keycloak effective role lookup failed: ${response.status} ${await response.text()}`,
    );
  }
  return ((await response.json()) as KeycloakRole[])
    .map((role) => role.name)
    .filter((name) => BIRRAPOINT_ROLES.includes(name))
    .sort((a, b) => a.localeCompare(b));
}

/** Assigns one BirraPoint realm role to an account that does not hold it yet. */
export async function grantRealmRole(userId: string, roleName: BirraPointRole): Promise<void> {
  const headers = { Authorization: `Bearer ${await getAdminToken()}` };
  const mappings = `${KEYCLOAK_URL}/admin/realms/${REALM}/users/${userId}/role-mappings/realm`;

  // Same "available roles" lookup as createJudgeUser, for the same permission reason.
  const available = await fetch(`${mappings}/available`, { headers });
  if (!available.ok) {
    throw new Error(
      `Keycloak available-roles lookup failed: ${available.status} ${await available.text()}`,
    );
  }
  const role = ((await available.json()) as KeycloakRole[]).find((r) => r.name === roleName);
  if (!role) {
    throw new Error(`${roleName} realm role not found among roles available to the user`);
  }

  const assigned = await fetch(mappings, {
    method: 'POST',
    headers: { ...headers, 'Content-Type': 'application/json' },
    body: JSON.stringify([role]),
  });
  if (!assigned.ok) {
    throw new Error(
      `Keycloak ${roleName} role assignment failed: ${assigned.status} ${await assigned.text()}`,
    );
  }
}

/** Creates an account with a permanent password and no BirraPoint role. */
export async function createUserWithoutRole(
  email: string,
): Promise<{ id: string; email: string; password: string }> {
  const headers = { Authorization: `Bearer ${await getAdminToken()}` };
  const password = `User-${crypto.randomUUID()}`;
  const response = await fetch(`${KEYCLOAK_URL}/admin/realms/${REALM}/users`, {
    method: 'POST',
    headers: { ...headers, 'Content-Type': 'application/json' },
    body: JSON.stringify({
      username: email,
      email,
      firstName: 'Test',
      lastName: 'User',
      enabled: true,
      emailVerified: true,
      credentials: [{ type: 'password', value: password, temporary: false }],
    }),
  });
  if (!response.ok) {
    throw new Error(`Keycloak user creation failed: ${response.status} ${await response.text()}`);
  }
  const location = response.headers.get('Location');
  if (!location) {
    throw new Error('Keycloak user creation response is missing the Location header');
  }
  return { id: location.substring(location.lastIndexOf('/') + 1), email, password };
}

/** Deletes the account with that email, if there is one. For accounts created through the UI. */
export async function deleteUserByEmail(email: string): Promise<void> {
  const id = await findUserId(email, { Authorization: `Bearer ${await getAdminToken()}` });
  if (id) {
    await deleteUser(id);
  }
}

export async function deleteUser(id: string): Promise<void> {
  const token = await getAdminToken();
  const response = await fetch(`${KEYCLOAK_URL}/admin/realms/${REALM}/users/${id}`, {
    method: 'DELETE',
    headers: { Authorization: `Bearer ${token}` },
  });
  if (!response.ok && response.status !== 404) {
    throw new Error(`Keycloak user deletion failed: ${response.status} ${await response.text()}`);
  }
}
