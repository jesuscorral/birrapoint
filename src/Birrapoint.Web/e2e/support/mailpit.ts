// Mailpit helpers shared by every spec that reads delivered mail (FR-151). Invitation and result
// delivery is asynchronous (background messages), so a message is awaited with `expect.poll`, never
// with a fixed sleep. Assertions use `messages.length` of the search response: Mailpit's `total`
// field is the whole mailbox count, not the number of matches.

import { expect, type APIRequestContext } from '@playwright/test';
import { MAILPIT_ORIGIN } from './env';

export interface MailpitMessageSummary {
  ID: string;
  To: { Address: string; Name: string }[];
  Subject: string;
}

export interface MailpitAttachment {
  FileName: string;
  ContentType: string;
}

export interface MailpitMessageDetail {
  Text: string;
  Attachments: MailpitAttachment[];
}

interface MailpitSearchResponse {
  messages: MailpitMessageSummary[];
}

export const DEFAULT_MAILPIT_TIMEOUT_MS = 10_000;

/** Messages addressed to `email`, exact recipient match (case-insensitive). */
export async function searchMailpitMessagesTo(
  request: APIRequestContext,
  email: string,
): Promise<MailpitMessageSummary[]> {
  const response = await request.get(
    `${MAILPIT_ORIGIN}/api/v1/search?query=${encodeURIComponent(`to:${email}`)}`,
  );
  if (!response.ok()) {
    throw new Error(`Mailpit search failed for ${email}: ${response.status()}`);
  }
  const body = (await response.json()) as MailpitSearchResponse;
  return body.messages.filter((message) =>
    message.To.some((to) => to.Address.toLowerCase() === email.toLowerCase()),
  );
}

export async function countMailpitMessagesTo(
  request: APIRequestContext,
  email: string,
): Promise<number> {
  return (await searchMailpitMessagesTo(request, email)).length;
}

/** Waits until a message addressed to `email` exists and returns it. */
export async function waitForMailpitMessageTo(
  request: APIRequestContext,
  email: string,
  timeout = DEFAULT_MAILPIT_TIMEOUT_MS,
): Promise<MailpitMessageSummary> {
  await expect
    .poll(async () => countMailpitMessagesTo(request, email), {
      message: `Timed out waiting for a Mailpit message addressed to ${email}`,
      timeout,
      intervals: [250, 500, 1000],
    })
    .toBeGreaterThan(0);
  return (await searchMailpitMessagesTo(request, email))[0];
}

export async function fetchMailpitMessageDetail(
  request: APIRequestContext,
  messageId: string,
): Promise<MailpitMessageDetail> {
  const response = await request.get(`${MAILPIT_ORIGIN}/api/v1/message/${messageId}`);
  if (!response.ok()) {
    throw new Error(`Failed to fetch Mailpit message ${messageId}: ${response.status()}`);
  }
  return (await response.json()) as MailpitMessageDetail;
}

/**
 * Asserts that no message beyond `baselineCount` was delivered to `email`. Absence cannot be
 * observed on its own, so callers first wait for a state that proves the asynchronous work that
 * could send it has run (for instance the judge account existing in Keycloak, FR-014).
 */
export async function expectNoNewMailpitMessageTo(
  request: APIRequestContext,
  email: string,
  message: string,
  baselineCount = 0,
): Promise<void> {
  expect(await countMailpitMessagesTo(request, email), message).toBe(baselineCount);
}
