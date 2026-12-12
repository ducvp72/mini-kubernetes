import { useCallback, useEffect, useState } from 'react';
import { buildInvoiceUrl } from '../api/client.js';
import { useOrderTracker } from '../hooks/useOrderTracker.js';

function getStatusBadgeClass(status) {
  const normalized = String(status || '').toUpperCase();
  if (normalized === 'CONFIRMED') return 'pill-success';
  if (normalized === 'FAILED') return 'pill-danger';
  return 'pill-pending';
}

function formatMoney(value) {
  const num = Number(value);
  return Number.isFinite(num) ? `$${num.toFixed(2)}` : String(value ?? '-');
}

export function OrderTrackerPanel({ apiBase, activeOrderCode, onLookupOrderCode }) {
  const [lookupInput, setLookupInput] = useState(activeOrderCode || '');
  const { order, loading, error, isPolling, refresh } = useOrderTracker(activeOrderCode, {
    apiBase,
  });

  useEffect(() => {
    setLookupInput(activeOrderCode || '');
  }, [activeOrderCode]);

  const handleLookupSubmit = useCallback(
    (event) => {
      event.preventDefault();
      const trimmed = lookupInput.trim();
      if (trimmed && typeof onLookupOrderCode === 'function') {
        onLookupOrderCode(trimmed);
      }
    },
    [lookupInput, onLookupOrderCode],
  );

  const inlineInvoiceUrl = order?.invoice
    ? buildInvoiceUrl(order.orderCode, { apiBase, download: false })
    : '';
  const downloadInvoiceUrl = order?.invoice
    ? buildInvoiceUrl(order.orderCode, { apiBase, download: true })
    : '';

  return (
    <section className="card" aria-labelledby="tracker-heading">
      <div className="card-header">
        <div>
          <h2 id="tracker-heading">Order Lookup &amp; Live Status Tracker</h2>
          <p className="card-subtitle">
            Polls <code>GET {apiBase}/v1/orders/{'{orderCode}'}</code> while status is{' '}
            <code>PENDING</code>
          </p>
        </div>
        {isPolling && (
          <span className="pill pill-pending" role="status">
            Polling live updates...
          </span>
        )}
      </div>

      <form onSubmit={handleLookupSubmit} className="lookup-form">
        <label htmlFor="lookupOrderCode" className="sr-only">
          Order Code
        </label>
        <input
          id="lookupOrderCode"
          name="lookupOrderCode"
          type="text"
          value={lookupInput}
          onChange={(event) => setLookupInput(event.target.value)}
          placeholder="Enter orderCode UUID to inspect..."
        />
        <button type="submit" className="btn btn-secondary">
          Lookup Order
        </button>
        {activeOrderCode && (
          <button
            type="button"
            className="btn btn-outline"
            onClick={refresh}
            disabled={loading}
          >
            Refresh
          </button>
        )}
      </form>

      {loading && !order && (
        <p className="muted-state" role="status">
          Loading order details...
        </p>
      )}

      {error && (
        <div className="alert alert-error" role="alert">
          {error}
        </div>
      )}

      {!activeOrderCode && !loading && !error && (
        <div className="empty-state">
          Submit an order or enter an existing <code>orderCode</code> to track status and
          view its invoice.
        </div>
      )}

      {order && (
        <div className="order-details">
          <div className="order-details-top">
            <div>
              <span className="detail-label">Order Code</span>
              <div className="mono detail-code">{order.orderCode}</div>
            </div>
            <span className={`pill ${getStatusBadgeClass(order.status)}`}>
              {order.status}
            </span>
          </div>

          <dl className="kv-grid">
            <div>
              <dt>Customer ID</dt>
              <dd>{order.customerId}</dd>
            </div>
            <div>
              <dt>SKU</dt>
              <dd>{order.sku}</dd>
            </div>
            <div>
              <dt>Quantity</dt>
              <dd>{order.quantity}</dd>
            </div>
            <div>
              <dt>Unit Price</dt>
              <dd>{formatMoney(order.unitPrice)}</dd>
            </div>
            <div>
              <dt>Total Amount</dt>
              <dd>
                <strong>{formatMoney(order.totalAmount)}</strong>
              </dd>
            </div>
            <div>
              <dt>Callback URL</dt>
              <dd className="break-all">{order.callbackUrl || 'None'}</dd>
            </div>
            <div>
              <dt>Created At (UTC)</dt>
              <dd>{order.createdAtUtc}</dd>
            </div>
            <div>
              <dt>Updated At (UTC)</dt>
              <dd>{order.updatedAtUtc}</dd>
            </div>
          </dl>

          <div className="invoice-section" aria-labelledby="invoice-heading">
            <h3 id="invoice-heading">Invoice PDF</h3>
            {order.invoice ? (
              <div className="invoice-card">
                <dl className="kv-list">
                  <div>
                    <dt>Version</dt>
                    <dd>v{order.invoice.version}</dd>
                  </div>
                  <div>
                    <dt>Blob Name</dt>
                    <dd className="mono break-all">{order.invoice.blobName}</dd>
                  </div>
                  <div>
                    <dt>Content Type</dt>
                    <dd>{order.invoice.contentType}</dd>
                  </div>
                  <div>
                    <dt>Generated At (UTC)</dt>
                    <dd>{order.invoice.generatedAtUtc}</dd>
                  </div>
                </dl>
                <div className="invoice-actions">
                  <a
                    href={inlineInvoiceUrl}
                    target="_blank"
                    rel="noopener noreferrer"
                    className="btn btn-primary"
                  >
                    View Invoice PDF (v{order.invoice.version})
                  </a>
                  <a
                    href={downloadInvoiceUrl}
                    download
                    className="btn btn-secondary"
                  >
                    Download PDF
                  </a>
                </div>
              </div>
            ) : (
              <p className="muted-state">
                No invoice generated (storage disabled or pending)
              </p>
            )}
          </div>
        </div>
      )}
    </section>
  );
}
