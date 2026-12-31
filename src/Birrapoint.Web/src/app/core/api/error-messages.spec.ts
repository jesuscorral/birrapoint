import { ApiError, toApiError } from './api-error';
import { errorMessage, fieldMessages, GENERIC_MESSAGE } from './error-messages';
import { BIRRAPOINT_ERROR_URNS } from './problem-details.model';

const API_TEXT = 'English text of the API';

function apiError(status: number, type?: string, errors?: Record<string, string[]>): ApiError {
  return toApiError(status, { type, title: API_TEXT, detail: API_TEXT, errors });
}

describe('errorMessage', () => {
  it.each(BIRRAPOINT_ERROR_URNS)('has its own message for %s (FR-373)', (urn) => {
    const message = errorMessage(apiError(409, urn));

    expect(message).not.toBe(GENERIC_MESSAGE);
    expect(message).not.toContain(API_TEXT);
  });

  it('is generic for an unknown type or none (FR-374)', () => {
    expect(errorMessage(apiError(409, 'urn:birrapoint:added-later'))).toBe(GENERIC_MESSAGE);
    expect(errorMessage(apiError(404))).toBe(GENERIC_MESSAGE);
  });

  it('says to check the connection only when the API was not reached (FR-374)', () => {
    expect(errorMessage(toApiError(0, null))).toContain('conexión');
    expect(errorMessage(new TypeError('x is undefined'))).toBe(GENERIC_MESSAGE);
  });

  it('says to try later after a failure of the server, unless its type says more (FR-374)', () => {
    expect(errorMessage(apiError(500))).toContain('más tarde');
    expect(errorMessage(apiError(503, 'urn:birrapoint:payments-unavailable'))).toContain('Stripe');
  });

  it('says to wait after too many requests', () => {
    expect(errorMessage(apiError(429, 'urn:birrapoint:rate-limited'))).toContain('Espera');
    expect(errorMessage(apiError(429))).toContain('Espera');
  });
});

describe('fieldMessages (FR-378)', () => {
  const messages = { name: 'Revisa el nombre.', categories: 'Revisa las categorías.' };

  it('gives the message of each rejected field', () => {
    const error = apiError(400, 'urn:birrapoint:validation', { name: [API_TEXT] });

    expect(fieldMessages(error, messages)).toEqual({
      fields: { name: 'Revisa el nombre.' },
      other: false,
    });
  });

  it('matches a name without case, and an item of a list with its list', () => {
    const error = apiError(400, 'urn:birrapoint:validation', {
      Name: [API_TEXT],
      'categories[1].name': [API_TEXT],
    });

    expect(fieldMessages(error, messages).fields).toEqual(messages);
  });

  it('says when a field without a message was rejected', () => {
    const error = apiError(400, 'urn:birrapoint:validation', { venue: [API_TEXT], '': [API_TEXT] });

    expect(fieldMessages(error, messages)).toEqual({ fields: {}, other: true });
  });

  it('has nothing to say about other errors', () => {
    expect(fieldMessages(null, messages)).toEqual({ fields: {}, other: false });
    expect(fieldMessages(apiError(500), messages)).toEqual({ fields: {}, other: false });
  });
});
