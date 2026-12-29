// Test-only helper around Keycloak's Admin REST API, used to create/clean up accounts and to
// read or grant their realm roles. Deliberately NOT editing infra/keycloak/birrapoint-realm.json: Keycloak only
// imports that file once at container start, so a fixed account there would be shared by every run.
// Values below mirror src/Birrapoint.Web/public/config.json and the
// `birrapoint-api-admin` service-account client in infra/keycloak/birrapoint-realm.json — the
// client secret is the same committed LOCAL-DEV placeholder already used by Program.cs/AppHost.cs
// (FR-046; production injects a real one and never runs this suite against it).

import { KEYCLOAK_ORIGIN as KEYCLOAK_URL } from './env';

const REALM = 'birrapoint';
const ADMIN_CLIENT_ID = 'birrapoint-api-admin';
const ADMIN_CLIENT_SECRET = 'dev-only-secret-change-me';

interface Account {
  id: string;
  email: string;
  password: string;
}

export type ProvisionedOrganizer = Account;

export interface ProvisionedJudge extends Account {
  /** Name in Keycloak, which is the one the application shows. */
  name: string;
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

  // Looked up via the user-scoped "available roles" endpoint rather than the realm-scoped
  // /admin/realms/{realm}/roles/{name}: the latter requires the realm-management `view-realm`
  // permission, which the birrapoint-api-admin service account (manage-users/view-users only,
  // per infra/keycloak/birrapoint-realm.json) doesn't have.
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

// firstName/lastName keep Keycloak's user profile from asking for them at the first sign-in.
async function createUser(email: string, lastName: string): Promise<Account> {
  const headers = { Authorization: `Bearer ${await getAdminToken()}` };
  const password = `User-${crypto.randomUUID()}`;
  const response = await fetch(`${KEYCLOAK_URL}/admin/realms/${REALM}/users`, {
    method: 'POST',
    headers: { ...headers, 'Content-Type': 'application/json' },
    body: JSON.stringify({
      username: email,
      email,
      firstName: 'Test',
      lastName,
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

/** Creates an account with a permanent password and no BirraPoint role. */
export async function createUserWithoutRole(email: string): Promise<Account> {
  return createUser(email, 'User');
}

/**
 * Creates the account of somebody who is going to judge. It holds no BirraPoint role: applying
 * grants JUDGE, like for a real judge (see support/judges.ts). Judges of the same table need
 * different last names, because the board finds them by name.
 */
export async function createJudgeUser(
  email: string,
  lastName = 'Judge',
): Promise<ProvisionedJudge> {
  return { ...(await createUser(email, lastName)), name: `Test ${lastName}` };
}

/**
 * Creates a second organizer, for specs that need two distinct ones (ownership isolation, FR-050).
 * The realm default role carries no BirraPoint role (FR-195), so ORGANIZER is assigned explicitly.
 */
export async function createOrganizerUser(email: string): Promise<ProvisionedOrganizer> {
  const account = await createUser(email, 'Organizer');
  await grantRealmRole(account.id, 'ORGANIZER');
  return account;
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
