import { act, renderHook } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { setStoredSecret } from '../api/config.js';
import { useCreateOrder } from './useCreateOrder.js';

describe('useCreateOrder', () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('submits a valid order and returns 202 response', async () => {
    const mockResponse = {
      orderCode: '11111111-1111-1111-1111-111111111111',
      status: 'PENDING',
      deduplicated: false,
      createdAtUtc: '2026-12-12T10:00:00Z',
    };
    const fetchMock = vi.fn().mockResolvedValue({
      ok: true,
      status: 202,
      json: async () => mockResponse,
    });
    vi.stubGlobal('fetch', fetchMock);
    setStoredSecret('edge-secret-123');

    const { result } = renderHook(() => useCreateOrder({ apiBase: '/web-api' }));

    let returned;
    await act(async () => {
      returned = await result.current.submitOrder(
        {
          customerId: 'cust-1001',
          sku: 'SKU-01',
          quantity: 2,
          unitPrice: 19.5,
          callbackUrl: 'https://example.com/cb',
          simulateWorkMs: 250,
        },
        'idem-key-1',
      );
    });

    expect(returned).toEqual(mockResponse);
    expect(result.current.createdOrder).toEqual(mockResponse);
    expect(result.current.error).toBe('');
    expect(fetchMock).toHaveBeenCalledTimes(1);

    const [url, init] = fetchMock.mock.calls[0];
    expect(url).toBe('/web-api/v1/orders');
    expect(init.method).toBe('POST');
    expect(init.headers['Idempotency-Key']).toBe('idem-key-1');
    expect(init.headers['X-Secret']).toBe('edge-secret-123');
    expect(JSON.parse(init.body)).toEqual({
      customerId: 'cust-1001',
      sku: 'SKU-01',
      quantity: 2,
      unitPrice: 19.5,
      callbackUrl: 'https://example.com/cb',
      simulateWorkMs: 250,
    });
  });

  it('surfaces deduplicated=true when re-submitting with the same Idempotency-Key', async () => {
    const fetchMock = vi.fn().mockResolvedValue({
      ok: true,
      status: 202,
      json: async () => ({
        orderCode: '22222222-2222-2222-2222-222222222222',
        status: 'PENDING',
        deduplicated: true,
        createdAtUtc: '2026-12-12T10:00:05Z',
      }),
    });
    vi.stubGlobal('fetch', fetchMock);

    const { result } = renderHook(() => useCreateOrder({ apiBase: '/web-api' }));

    await act(async () => {
      await result.current.submitOrder(
        {
          customerId: 'cust-1001',
          sku: 'SKU-01',
          quantity: 1,
          unitPrice: 10,
          callbackUrl: '',
          simulateWorkMs: 0,
        },
        'same-key-abc',
      );
    });

    expect(result.current.createdOrder.deduplicated).toBe(true);
    expect(fetchMock.mock.calls[0][1].headers['X-Secret']).toBeUndefined();
  });

  it('blocks invalid client input before calling fetch', async () => {
    const fetchMock = vi.fn();
    vi.stubGlobal('fetch', fetchMock);

    const { result } = renderHook(() => useCreateOrder({ apiBase: '/web-api' }));

    let returned;
    await act(async () => {
      returned = await result.current.submitOrder(
        {
          customerId: '',
          sku: 'SKU-01',
          quantity: 0,
          unitPrice: -5,
          callbackUrl: 'ftp://invalid.local/hook',
          simulateWorkMs: 9000,
        },
        '',
      );
    });

    expect(returned).toBeNull();
    expect(fetchMock).not.toHaveBeenCalled();
    expect(result.current.error).toMatch(/validation errors/i);
    expect(result.current.fieldErrors.customerId).toBeTruthy();
    expect(result.current.fieldErrors.quantity).toBeTruthy();
    expect(result.current.fieldErrors.unitPrice).toBeTruthy();
    expect(result.current.fieldErrors.callbackUrl).toBeTruthy();
    expect(result.current.fieldErrors.simulateWorkMs).toBeTruthy();
    expect(result.current.fieldErrors.idempotencyKey).toBeTruthy();
  });

  it('surfaces backend ProblemDetails and rate-limit errors', async () => {
    const fetchMock = vi.fn().mockResolvedValue({
      ok: false,
      status: 429,
      headers: { get: () => 'application/problem+json' },
      json: async () => ({
        title: 'Too Many Requests',
        detail: 'Rate limit exceeded. Retry later.',
      }),
    });
    vi.stubGlobal('fetch', fetchMock);

    const { result } = renderHook(() => useCreateOrder({ apiBase: '/web-api' }));

    await act(async () => {
      await result.current.submitOrder(
        {
          customerId: 'cust-1',
          sku: 'SKU-1',
          quantity: 1,
          unitPrice: 10,
          callbackUrl: '',
          simulateWorkMs: 0,
        },
        'idem-429',
      );
    });

    expect(result.current.error).toBe('Rate limit exceeded. Retry later.');
    expect(result.current.createdOrder).toBeNull();
  });
});
