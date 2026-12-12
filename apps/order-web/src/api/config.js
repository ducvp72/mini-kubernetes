const X_SECRET_STORAGE_KEY = 'orderWeb.xSecret';

export function getApiBase() {
  const runtimeBase =
    typeof window !== 'undefined' ? window.__APP_CONFIG__?.apiBasePath : undefined;
  const envBase = import.meta.env?.VITE_API_BASE;
  const raw = runtimeBase || envBase || '/web-api';
  const normalized = String(raw).trim().replace(/\/+$/, '');
  return normalized || '/web-api';
}

export function getStoredSecret() {
  try {
    if (typeof window === 'undefined' || !window.sessionStorage) {
      return '';
    }
    return window.sessionStorage.getItem(X_SECRET_STORAGE_KEY) || '';
  } catch {
    return '';
  }
}

export function setStoredSecret(secret) {
  try {
    if (typeof window === 'undefined' || !window.sessionStorage) {
      return;
    }
    const trimmed = String(secret || '').trim();
    if (trimmed) {
      window.sessionStorage.setItem(X_SECRET_STORAGE_KEY, trimmed);
    } else {
      window.sessionStorage.removeItem(X_SECRET_STORAGE_KEY);
    }
  } catch {
    // Ignore storage errors in restricted browser contexts.
  }
}

export function generateIdempotencyKey() {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID();
  }
  const randomPart = Math.random().toString(36).slice(2, 10);
  return `idem-${Date.now()}-${randomPart}`;
}
