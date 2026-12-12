import { getApiBase, getStoredSecret } from './config.js';

export class ApiError extends Error {
  constructor(message, { status = 0, fieldErrors = {}, details = null } = {}) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.fieldErrors = fieldErrors;
    this.details = details;
  }
}

function buildHeaders(extraHeaders = {}) {
  const headers = {
    Accept: 'application/json',
    ...extraHeaders,
  };
  const secret = getStoredSecret();
  if (secret) {
    headers['X-Secret'] = secret;
  }
  return headers;
}

async function parseErrorResponse(response) {
  let payload = null;
  try {
    const contentType = response.headers?.get?.('content-type') || '';
    if (contentType.includes('json') || typeof response.json === 'function') {
      payload = await response.json();
    }
  } catch {
    payload = null;
  }

  const fieldErrors = {};
  if (payload?.errors && typeof payload.errors === 'object') {
    for (const [key, messages] of Object.entries(payload.errors)) {
      const normalizedKey = key.charAt(0).toLowerCase() + key.slice(1);
      if (Array.isArray(messages) && messages.length > 0) {
        fieldErrors[normalizedKey] = messages.join(' ');
      }
    }
  }

  let message =
    payload?.detail ||
    payload?.title ||
    payload?.message ||
    `Request failed with HTTP ${response.status}`;

  if (response.status === 429 && !payload?.detail) {
    message = 'Rate limit exceeded (HTTP 429). Please wait and retry.';
  } else if (response.status === 503 && !payload?.detail) {
    message = 'Order service temporarily unavailable (HTTP 503).';
  }

  return new ApiError(message, {
    status: response.status,
    fieldErrors,
    details: payload,
  });
}

export async function createOrder(
  requestBody,
  idempotencyKey,
  { apiBase = getApiBase(), signal } = {},
) {
  const response = await fetch(`${apiBase}/v1/orders`, {
    method: 'POST',
    signal,
    headers: buildHeaders({
      'Content-Type': 'application/json',
      'Idempotency-Key': idempotencyKey,
    }),
    body: JSON.stringify(requestBody),
  });

  if (!response.ok) {
    throw await parseErrorResponse(response);
  }

  return response.json();
}

export async function getOrder(orderCode, { apiBase = getApiBase(), signal } = {}) {
  const encodedCode = encodeURIComponent(orderCode.trim());
  const response = await fetch(`${apiBase}/v1/orders/${encodedCode}`, {
    method: 'GET',
    signal,
    headers: buildHeaders(),
  });

  if (!response.ok) {
    throw await parseErrorResponse(response);
  }

  return response.json();
}

export function buildInvoiceUrl(orderCode, { apiBase = getApiBase(), download = false } = {}) {
  const encodedCode = encodeURIComponent(String(orderCode || '').trim());
  const suffix = download ? '?download=true' : '';
  return `${apiBase}/v1/orders/${encodedCode}/invoice${suffix}`;
}
