import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App } from './App.jsx';

describe('App', () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('validates invalid form input without calling the API', async () => {
    const fetchMock = vi.fn();
    vi.stubGlobal('fetch', fetchMock);

    const user = userEvent.setup();
    render(<App />);

    const qtyInput = screen.getByLabelText(/quantity/i);
    await user.clear(qtyInput);
    await user.type(qtyInput, '0');

    await user.click(screen.getByRole('button', { name: /^create order$/i }));

    expect(fetchMock).not.toHaveBeenCalled();
    expect(screen.getByText(/quantity must be a whole number greater than 0/i)).toBeInTheDocument();
  });

  it('creates an order, supports re-submitting same Idempotency-Key, and renders new-tab invoice links', async () => {
    const orderCode = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa';
    const fetchMock = vi
      .fn()
      // 1st POST /web-api/v1/orders
      .mockResolvedValueOnce({
        ok: true,
        status: 202,
        json: async () => ({
          orderCode,
          status: 'PENDING',
          deduplicated: false,
          createdAtUtc: '2026-12-12T10:15:00Z',
        }),
      })
      // GET /web-api/v1/orders/{orderCode}
      .mockResolvedValueOnce({
        ok: true,
        status: 200,
        json: async () => ({
          orderCode,
          customerId: 'cust-1001',
          sku: 'SKU-K8S-01',
          quantity: 1,
          unitPrice: 49.99,
          totalAmount: 49.99,
          status: 'CONFIRMED',
          callbackUrl: null,
          createdAtUtc: '2026-12-12T10:15:00Z',
          updatedAtUtc: '2026-12-12T10:15:02Z',
          invoice: {
            blobName: `orders/2026/12/${orderCode}/invoice-v1.pdf`,
            version: 1,
            generatedAtUtc: '2026-12-12T10:15:02Z',
            contentType: 'application/pdf',
            downloadPath: `/api/v1/orders/${orderCode}/invoice`,
          },
        }),
      })
      // 2nd POST (Re-submit Same Key)
      .mockResolvedValueOnce({
        ok: true,
        status: 202,
        json: async () => ({
          orderCode,
          status: 'PENDING',
          deduplicated: true,
          createdAtUtc: '2026-12-12T10:15:00Z',
        }),
      });
    vi.stubGlobal('fetch', fetchMock);

    const user = userEvent.setup();
    render(<App />);

    const keyInput = screen.getByLabelText(/idempotency-key header/i);
    const initialKey = keyInput.value;
    expect(initialKey).toBeTruthy();

    await user.click(screen.getByRole('button', { name: /^create order$/i }));

    await waitFor(() => {
      expect(screen.getByText('Deduplicated: false')).toBeInTheDocument();
    });

    const viewInvoiceLink = await screen.findByRole('link', {
      name: /view invoice pdf \(v1\)/i,
    });
    expect(viewInvoiceLink).toHaveAttribute(
      'href',
      `/web-api/v1/orders/${orderCode}/invoice`,
    );
    expect(viewInvoiceLink).toHaveAttribute('target', '_blank');
    expect(viewInvoiceLink).toHaveAttribute('rel', 'noopener noreferrer');

    const downloadLink = screen.getByRole('link', { name: /download pdf/i });
    expect(downloadLink).toHaveAttribute(
      'href',
      `/web-api/v1/orders/${orderCode}/invoice?download=true`,
    );
    expect(downloadLink).toHaveAttribute('download');

    await user.click(
      screen.getByRole('button', { name: /re-submit same key \(test idempotency\)/i }),
    );

    await waitFor(() => {
      expect(screen.getByText('Deduplicated: true')).toBeInTheDocument();
    });

    expect(fetchMock.mock.calls[0][1].headers['Idempotency-Key']).toBe(initialKey);
    expect(fetchMock.mock.calls[2][1].headers['Idempotency-Key']).toBe(initialKey);

    await user.click(screen.getByRole('button', { name: /regenerate key/i }));
    expect(keyInput.value).not.toBe(initialKey);
  });

  it('renders disabled/pending invoice message when order.invoice is null and supports manual lookup', async () => {
    const orderCode = 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb';
    const fetchMock = vi.fn().mockResolvedValueOnce({
      ok: true,
      status: 200,
      json: async () => ({
        orderCode,
        customerId: 'cust-2002',
        sku: 'SKU-NO-BLOB',
        quantity: 3,
        unitPrice: 10,
        totalAmount: 30,
        status: 'CONFIRMED',
        callbackUrl: null,
        createdAtUtc: '2026-12-12T11:00:00Z',
        updatedAtUtc: '2026-12-12T11:00:01Z',
        invoice: null,
      }),
    });
    vi.stubGlobal('fetch', fetchMock);

    const user = userEvent.setup();
    render(<App />);

    await user.type(screen.getByPlaceholderText(/enter ordercode uuid/i), orderCode);
    await user.click(screen.getByRole('button', { name: /lookup order/i }));

    expect(
      await screen.findByText(/no invoice generated \(storage disabled or pending\)/i),
    ).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /view invoice pdf/i })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /download pdf/i })).not.toBeInTheDocument();
  });
});
