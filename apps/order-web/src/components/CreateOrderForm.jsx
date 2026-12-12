import { useCallback, useMemo, useState } from 'react';
import { generateIdempotencyKey } from '../api/config.js';
import { useCreateOrder } from '../hooks/useCreateOrder.js';

const INITIAL_VALUES = {
  customerId: 'cust-1001',
  sku: 'SKU-K8S-01',
  quantity: '1',
  unitPrice: '49.99',
  callbackUrl: '',
  simulateWorkMs: '0',
};

export function CreateOrderForm({ apiBase, onOrderCreated }) {
  const [values, setValues] = useState(INITIAL_VALUES);
  const [idempotencyKey, setIdempotencyKey] = useState(() => generateIdempotencyKey());
  const { submitting, error, fieldErrors, createdOrder, submitOrder } = useCreateOrder({
    apiBase,
  });

  const estimatedTotal = useMemo(() => {
    const qty = Number(values.quantity);
    const price = Number(values.unitPrice);
    if (!Number.isFinite(qty) || !Number.isFinite(price) || qty < 0 || price < 0) {
      return '0.00';
    }
    return (qty * price).toFixed(2);
  }, [values.quantity, values.unitPrice]);

  const handleFieldChange = useCallback((event) => {
    const { name, value } = event.target;
    setValues((prev) => ({ ...prev, [name]: value }));
  }, []);

  const handleRegenerateKey = useCallback(() => {
    setIdempotencyKey(generateIdempotencyKey());
  }, []);

  const runSubmission = useCallback(
    async (keyToUse) => {
      const response = await submitOrder(values, keyToUse);
      if (response && typeof onOrderCreated === 'function') {
        onOrderCreated(response);
      }
      return response;
    },
    [onOrderCreated, submitOrder, values],
  );

  const handleSubmit = useCallback(
    async (event) => {
      event.preventDefault();
      await runSubmission(idempotencyKey);
    },
    [idempotencyKey, runSubmission],
  );

  const handleResubmitSameKey = useCallback(async () => {
    await runSubmission(idempotencyKey);
  }, [idempotencyKey, runSubmission]);

  return (
    <section className="card" aria-labelledby="create-order-heading">
      <div className="card-header">
        <div>
          <h2 id="create-order-heading">Create Order</h2>
          <p className="card-subtitle">
            Submits asynchronously to <code>POST {apiBase}/v1/orders</code>
          </p>
        </div>
        <span className="pill pill-muted">Est. Total: ${estimatedTotal}</span>
      </div>

      <form onSubmit={handleSubmit} noValidate className="order-form">
        <div className="form-grid">
          <div className="field">
            <label htmlFor="customerId">Customer ID</label>
            <input
              id="customerId"
              name="customerId"
              type="text"
              maxLength={64}
              value={values.customerId}
              onChange={handleFieldChange}
              placeholder="cust-1001"
              required
            />
            {fieldErrors.customerId && (
              <span className="field-error" role="alert">
                {fieldErrors.customerId}
              </span>
            )}
          </div>

          <div className="field">
            <label htmlFor="sku">SKU</label>
            <input
              id="sku"
              name="sku"
              type="text"
              maxLength={64}
              value={values.sku}
              onChange={handleFieldChange}
              placeholder="SKU-K8S-01"
              required
            />
            {fieldErrors.sku && (
              <span className="field-error" role="alert">
                {fieldErrors.sku}
              </span>
            )}
          </div>

          <div className="field">
            <label htmlFor="quantity">Quantity</label>
            <input
              id="quantity"
              name="quantity"
              type="number"
              min={1}
              step={1}
              value={values.quantity}
              onChange={handleFieldChange}
              required
            />
            {fieldErrors.quantity && (
              <span className="field-error" role="alert">
                {fieldErrors.quantity}
              </span>
            )}
          </div>

          <div className="field">
            <label htmlFor="unitPrice">Unit Price ($)</label>
            <input
              id="unitPrice"
              name="unitPrice"
              type="number"
              min={0}
              step="0.01"
              value={values.unitPrice}
              onChange={handleFieldChange}
              required
            />
            {fieldErrors.unitPrice && (
              <span className="field-error" role="alert">
                {fieldErrors.unitPrice}
              </span>
            )}
          </div>

          <div className="field field-wide">
            <label htmlFor="callbackUrl">Callback URL (optional)</label>
            <input
              id="callbackUrl"
              name="callbackUrl"
              type="url"
              maxLength={512}
              value={values.callbackUrl}
              onChange={handleFieldChange}
              placeholder="https://example.com/webhook"
            />
            {fieldErrors.callbackUrl && (
              <span className="field-error" role="alert">
                {fieldErrors.callbackUrl}
              </span>
            )}
          </div>

          <div className="field">
            <label htmlFor="simulateWorkMs">Simulate Work (ms)</label>
            <input
              id="simulateWorkMs"
              name="simulateWorkMs"
              type="number"
              min={0}
              max={5000}
              step={100}
              value={values.simulateWorkMs}
              onChange={handleFieldChange}
            />
            {fieldErrors.simulateWorkMs && (
              <span className="field-error" role="alert">
                {fieldErrors.simulateWorkMs}
              </span>
            )}
          </div>

          <div className="field field-wide">
            <label htmlFor="idempotencyKey">Idempotency-Key Header</label>
            <div className="input-with-action">
              <input
                id="idempotencyKey"
                name="idempotencyKey"
                type="text"
                maxLength={128}
                value={idempotencyKey}
                onChange={(event) => setIdempotencyKey(event.target.value)}
                required
              />
              <button
                type="button"
                className="btn btn-secondary"
                onClick={handleRegenerateKey}
                disabled={submitting}
              >
                Regenerate Key
              </button>
            </div>
            {fieldErrors.idempotencyKey && (
              <span className="field-error" role="alert">
                {fieldErrors.idempotencyKey}
              </span>
            )}
          </div>
        </div>

        {error && (
          <div className="alert alert-error" role="alert">
            {error}
          </div>
        )}

        <div className="form-actions">
          <button type="submit" className="btn btn-primary" disabled={submitting}>
            {submitting ? 'Submitting...' : 'Create Order'}
          </button>
          <button
            type="button"
            className="btn btn-outline"
            onClick={handleResubmitSameKey}
            disabled={submitting}
          >
            Re-submit Same Key (Test Idempotency)
          </button>
        </div>
      </form>

      {createdOrder && (
        <div className="result-box" role="status" aria-live="polite">
          <div className="result-header">
            <strong>202 Accepted</strong>
            <span
              className={`pill ${
                createdOrder.deduplicated ? 'pill-warning' : 'pill-success'
              }`}
            >
              {createdOrder.deduplicated ? 'Deduplicated: true' : 'Deduplicated: false'}
            </span>
          </div>
          <dl className="kv-list">
            <div>
              <dt>Order Code</dt>
              <dd className="mono">{createdOrder.orderCode}</dd>
            </div>
            <div>
              <dt>Status</dt>
              <dd>{createdOrder.status}</dd>
            </div>
            <div>
              <dt>Created At (UTC)</dt>
              <dd>{createdOrder.createdAtUtc}</dd>
            </div>
          </dl>
        </div>
      )}
    </section>
  );
}
