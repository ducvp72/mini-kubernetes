import { act, renderHook } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { useOrderTracker } from './useOrderTracker.js';

describe('useOrderTracker', () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  it('polls PENDING orders until status becomes CONFIRMED and then stops', async () => {
    const orderCode = '33333333-3333-3333-3333-333333333333';
    const pendingOrder = {
      orderCode,
      customerId: 'cust-1',
      sku: 'SKU-1',
      quantity: 2,
      unitPrice: 25,
      totalAmount: 50,
      status: 'PENDING',
      callbackUrl: null,
      createdAtUtc: '2026-12-12T10:00:00Z',
      updatedAtUtc: '2026-12-12T10:00:00Z',
      invoice: null,
    };
    const confirmedOrder = {
      ...pendingOrder,
      status: 'CONFIRMED',
      updatedAtUtc: '2026-12-12T10:00:02Z',
      invoice: {
        blobName: `orders/2026/12/${orderCode}/invoice-v1.pdf`,
        version: 1,
        generatedAtUtc: '2026-12-12T10:00:02Z',
        contentType: 'application/pdf',
        downloadPath: `/api/v1/orders/${orderCode}/invoice`,
      },
    };

    const fetchMock = vi
      .fn()
      .mockResolvedValueOnce({ ok: true, status: 200, json: async () => pendingOrder })
      .mockResolvedValueOnce({ ok: true, status: 200, json: async () => confirmedOrder });
    vi.stubGlobal('fetch', fetchMock);

    const { result } = renderHook(() =>
      useOrderTracker(orderCode, { apiBase: '/web-api', pollIntervalMs: 1000 }),
    );

    await act(async () => {
      await Promise.resolve();
    });

    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(result.current.order.status).toBe('PENDING');
    expect(result.current.isPolling).toBe(true);

    await act(async () => {
      await vi.advanceTimersByTimeAsync(1000);
    });

    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(result.current.order.status).toBe('CONFIRMED');
    expect(result.current.isPolling).toBe(false);

    // Advance time further: no additional polls should fire after terminal state.
    await act(async () => {
      await vi.advanceTimersByTimeAsync(5000);
    });
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it('cleans up pending timers on unmount', async () => {
    const orderCode = '44444444-4444-4444-4444-444444444444';
    const fetchMock = vi.fn().mockResolvedValue({
      ok: true,
      status: 200,
      json: async () => ({
        orderCode,
        customerId: 'cust-2',
        sku: 'SKU-2',
        quantity: 1,
        unitPrice: 15,
        totalAmount: 15,
        status: 'PENDING',
        callbackUrl: null,
        createdAtUtc: '2026-12-12T10:00:00Z',
        updatedAtUtc: '2026-12-12T10:00:00Z',
        invoice: null,
      }),
    });
    vi.stubGlobal('fetch', fetchMock);

    const { unmount } = renderHook(() =>
      useOrderTracker(orderCode, { apiBase: '/web-api', pollIntervalMs: 1000 }),
    );

    await act(async () => {
      await Promise.resolve();
    });
    expect(fetchMock).toHaveBeenCalledTimes(1);

    unmount();

    await act(async () => {
      await vi.advanceTimersByTimeAsync(3000);
    });
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it('stops polling and surfaces error on 404 lookup', async () => {
    const orderCode = '55555555-5555-5555-5555-555555555555';
    const fetchMock = vi.fn().mockResolvedValue({
      ok: false,
      status: 404,
      headers: { get: () => 'application/problem+json' },
      json: async () => ({
        title: 'Not Found',
        detail: `Order '${orderCode}' was not found.`,
      }),
    });
    vi.stubGlobal('fetch', fetchMock);

    const { result } = renderHook(() =>
      useOrderTracker(orderCode, { apiBase: '/web-api', pollIntervalMs: 1000 }),
    );

    await act(async () => {
      await Promise.resolve();
    });

    expect(result.current.error).toBe(`Order '${orderCode}' was not found.`);
    expect(result.current.isPolling).toBe(false);

    await act(async () => {
      await vi.advanceTimersByTimeAsync(3000);
    });
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });
});
