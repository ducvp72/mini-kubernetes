import { useCallback, useEffect, useRef, useState } from 'react';
import { createOrder } from '../api/client.js';
import { getApiBase } from '../api/config.js';

export function validateCreateOrderInput(values, idempotencyKey) {
  const errors = {};
  const trimmedKey = String(idempotencyKey || '').trim();
  const customerId = String(values.customerId || '').trim();
  const sku = String(values.sku || '').trim();
  const quantity = Number(values.quantity);
  const unitPrice = Number(values.unitPrice);
  const simulateWorkMs = Number(values.simulateWorkMs ?? 0);
  const callbackUrl = String(values.callbackUrl || '').trim();

  if (!trimmedKey) {
    errors.idempotencyKey = 'Idempotency-Key is required.';
  } else if (trimmedKey.length > 128) {
    errors.idempotencyKey = 'Idempotency-Key must be at most 128 characters.';
  }

  if (!customerId) {
    errors.customerId = 'Customer ID is required.';
  } else if (customerId.length > 64) {
    errors.customerId = 'Customer ID must be at most 64 characters.';
  }

  if (!sku) {
    errors.sku = 'SKU is required.';
  } else if (sku.length > 64) {
    errors.sku = 'SKU must be at most 64 characters.';
  }

  if (!Number.isInteger(quantity) || quantity <= 0) {
    errors.quantity = 'Quantity must be a whole number greater than 0.';
  }

  if (!Number.isFinite(unitPrice) || unitPrice < 0) {
    errors.unitPrice = 'Unit price must be 0 or greater.';
  }

  if (!Number.isInteger(simulateWorkMs) || simulateWorkMs < 0 || simulateWorkMs > 5000) {
    errors.simulateWorkMs = 'Simulate work (ms) must be an integer between 0 and 5000.';
  }

  if (callbackUrl) {
    if (callbackUrl.length > 512) {
      errors.callbackUrl = 'Callback URL must be at most 512 characters.';
    } else {
      try {
        const parsed = new URL(callbackUrl);
        if (parsed.protocol !== 'http:' && parsed.protocol !== 'https:') {
          errors.callbackUrl = 'Callback URL must use http:// or https://.';
        }
      } catch {
        errors.callbackUrl = 'Callback URL must be a valid http:// or https:// URL.';
      }
    }
  }

  return errors;
}

export function useCreateOrder({ apiBase = getApiBase() } = {}) {
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState('');
  const [fieldErrors, setFieldErrors] = useState({});
  const [createdOrder, setCreatedOrder] = useState(null);
  const abortRef = useRef(null);

  useEffect(() => {
    return () => {
      abortRef.current?.abort();
    };
  }, []);

  const reset = useCallback(() => {
    setError('');
    setFieldErrors({});
    setCreatedOrder(null);
  }, []);

  const submitOrder = useCallback(
    async (values, idempotencyKey) => {
      const validationErrors = validateCreateOrderInput(values, idempotencyKey);
      if (Object.keys(validationErrors).length > 0) {
        setFieldErrors(validationErrors);
        setError('Please fix the highlighted validation errors.');
        return null;
      }

      abortRef.current?.abort();
      const controller = new AbortController();
      abortRef.current = controller;

      setSubmitting(true);
      setError('');
      setFieldErrors({});

      const payload = {
        customerId: String(values.customerId).trim(),
        sku: String(values.sku).trim(),
        quantity: Number(values.quantity),
        unitPrice: Number(values.unitPrice),
        callbackUrl: String(values.callbackUrl || '').trim() || null,
        simulateWorkMs: Number(values.simulateWorkMs ?? 0),
      };

      try {
        const response = await createOrder(payload, String(idempotencyKey).trim(), {
          apiBase,
          signal: controller.signal,
        });
        setCreatedOrder(response);
        return response;
      } catch (err) {
        if (err?.name === 'AbortError') {
          return null;
        }
        setError(err?.message || 'Failed to create order.');
        if (err?.fieldErrors && Object.keys(err.fieldErrors).length > 0) {
          setFieldErrors(err.fieldErrors);
        }
        return null;
      } finally {
        if (abortRef.current === controller) {
          setSubmitting(false);
        }
      }
    },
    [apiBase],
  );

  return {
    submitting,
    error,
    fieldErrors,
    createdOrder,
    submitOrder,
    reset,
  };
}
