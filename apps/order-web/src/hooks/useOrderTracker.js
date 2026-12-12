import { useCallback, useEffect, useRef, useState } from 'react';
import { getOrder } from '../api/client.js';
import { getApiBase } from '../api/config.js';

const TERMINAL_STATUSES = new Set(['CONFIRMED', 'FAILED']);

export function useOrderTracker(
  orderCode,
  { apiBase = getApiBase(), pollIntervalMs = 1500 } = {},
) {
  const [order, setOrder] = useState(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');
  const [isPolling, setIsPolling] = useState(false);
  const timerRef = useRef(null);
  const abortRef = useRef(null);
  const activeCodeRef = useRef('');

  const clearScheduledPoll = useCallback(() => {
    if (timerRef.current !== null) {
      clearTimeout(timerRef.current);
      timerRef.current = null;
    }
  }, []);

  const fetchOrderState = useCallback(
    async (targetCode, { silent = false } = {}) => {
      const normalizedCode = String(targetCode || '').trim();
      if (!normalizedCode) {
        return;
      }

      clearScheduledPoll();
      abortRef.current?.abort();
      const controller = new AbortController();
      abortRef.current = controller;

      if (!silent) {
        setLoading(true);
      }
      setError('');

      try {
        const data = await getOrder(normalizedCode, {
          apiBase,
          signal: controller.signal,
        });

        if (activeCodeRef.current !== normalizedCode) {
          return;
        }

        setOrder(data);

        const normalizedStatus = String(data?.status || '').toUpperCase();
        if (normalizedStatus === 'PENDING' && !TERMINAL_STATUSES.has(normalizedStatus)) {
          setIsPolling(true);
          timerRef.current = setTimeout(() => {
            fetchOrderState(normalizedCode, { silent: true });
          }, pollIntervalMs);
        } else {
          setIsPolling(false);
        }
      } catch (err) {
        if (err?.name === 'AbortError' || activeCodeRef.current !== normalizedCode) {
          return;
        }
        setError(err?.message || 'Failed to load order status.');
        setIsPolling(false);
      } finally {
        if (activeCodeRef.current === normalizedCode) {
          setLoading(false);
        }
      }
    },
    [apiBase, clearScheduledPoll, pollIntervalMs],
  );

  useEffect(() => {
    const normalizedCode = String(orderCode || '').trim();
    activeCodeRef.current = normalizedCode;
    clearScheduledPoll();
    abortRef.current?.abort();

    if (!normalizedCode) {
      setOrder(null);
      setError('');
      setLoading(false);
      setIsPolling(false);
      return undefined;
    }

    fetchOrderState(normalizedCode);

    return () => {
      activeCodeRef.current = '';
      clearScheduledPoll();
      abortRef.current?.abort();
    };
  }, [orderCode, fetchOrderState, clearScheduledPoll]);

  const refresh = useCallback(() => {
    const normalizedCode = String(orderCode || '').trim();
    if (normalizedCode) {
      return fetchOrderState(normalizedCode);
    }
    return Promise.resolve();
  }, [orderCode, fetchOrderState]);

  return {
    order,
    loading,
    error,
    isPolling,
    refresh,
  };
}
