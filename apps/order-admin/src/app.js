'use strict';

const path = require('path');
const express = require('express');
const {
  fetchInitialOrders,
  normalizeBasePath,
  renderAdminHtml
} = require('./ssr');

const ALLOWED_PROXY_METHODS = new Set(['GET', 'POST', 'PUT', 'DELETE']);
const FORWARDED_REQUEST_HEADERS = [
  'accept',
  'content-type',
  'idempotency-key',
  'x-request-id',
  'x-correlation-id'
];
const FORWARDED_RESPONSE_HEADERS = [
  'content-type',
  'content-disposition',
  'cache-control',
  'location',
  'retry-after',
  'x-correlation-id',
  'etag'
];

function resolveAngularVendorDir() {
  return path.dirname(require.resolve('angular/package.json'));
}

function parseSsrPageSize(rawPageSize) {
  const parsed = Number.parseInt(String(rawPageSize || ''), 10);
  if (Number.isInteger(parsed) && parsed >= 1 && parsed <= 100) {
    return parsed;
  }
  return 10;
}

function createApiProxyMiddleware({ openApiUrl, proxyTimeoutMs = 15000, fetchImpl = fetch }) {
  const normalizedApiUrl = String(openApiUrl || 'http://open-api:8080').replace(/\/+$/, '');
  const rawParser = express.raw({ type: '*/*', limit: '2mb' });

  return [
    rawParser,
    async (req, res) => {
      const method = req.method.toUpperCase();
      if (!ALLOWED_PROXY_METHODS.has(method)) {
        res.status(405).json({
          type: 'https://tools.ietf.org/html/rfc9110#section-15.5.6',
          title: 'Method Not Allowed',
          status: 405,
          detail: `Method ${method} is not supported by the order-admin API proxy.`
        });
        return;
      }

      const forwardPath = req.url && req.url.startsWith('/') ? req.url : `/${req.url || ''}`;
      const targetUrl = `${normalizedApiUrl}/api${forwardPath}`;

      const headers = {};
      for (const name of FORWARDED_REQUEST_HEADERS) {
        const value = req.get(name);
        if (value !== undefined) {
          headers[name] = value;
        }
      }

      const fetchOptions = {
        method,
        headers,
        signal: AbortSignal.timeout(proxyTimeoutMs)
      };

      if (method !== 'GET' && Buffer.isBuffer(req.body) && req.body.length > 0) {
        fetchOptions.body = req.body;
      }

      try {
        const upstreamRes = await fetchImpl(targetUrl, fetchOptions);

        for (const headerName of FORWARDED_RESPONSE_HEADERS) {
          const headerValue = upstreamRes.headers.get(headerName);
          if (headerValue !== null) {
            res.setHeader(headerName, headerValue);
          }
        }

        const buffer = Buffer.from(await upstreamRes.arrayBuffer());
        res.status(upstreamRes.status);
        if (buffer.length === 0) {
          res.end();
          return;
        }
        res.send(buffer);
      } catch (err) {
        const isTimeout = err && err.name === 'TimeoutError';
        const status = isTimeout ? 504 : 502;
        res.status(status).type('application/problem+json').json({
          type: `https://httpstatuses.com/${status}`,
          title: isTimeout ? 'Gateway Timeout' : 'Bad Gateway',
          status,
          detail: isTimeout
            ? 'Upstream open-api request timed out.'
            : 'Unable to reach upstream open-api service.'
        });
      }
    }
  ];
}

function createApp(options = {}) {
  const openApiUrl = String(options.openApiUrl || process.env.OPEN_API_URL || 'http://open-api:8080').replace(/\/+$/, '');
  const basePath = normalizeBasePath(options.basePath ?? process.env.BASE_PATH ?? '/admin');
  const ssrTimeoutMs = Number(options.ssrTimeoutMs ?? process.env.SSR_TIMEOUT_MS) || 2000;
  const proxyTimeoutMs = Number(options.proxyTimeoutMs ?? process.env.PROXY_TIMEOUT_MS) || 15000;
  const fetchImpl = options.fetchImpl || fetch;
  const isDraining = options.isDraining || (() => false);

  const assetPrefix = basePath === '/' ? '' : basePath;
  const publicDir = options.publicDir || path.join(__dirname, '..', 'public');
  const vendorDir = options.vendorDir || resolveAngularVendorDir();

  const app = express();
  app.disable('x-powered-by');

  const sendHealth = (_req, res) => {
    res.status(200).json({ status: 'alive' });
  };

  const sendReady = (_req, res) => {
    if (isDraining()) {
      res.status(503).json({ status: 'draining' });
      return;
    }
    res.status(200).json({ status: 'ready' });
  };

  app.get('/healthz', sendHealth);
  app.get('/readyz', sendReady);

  if (basePath !== '/') {
    app.get(`${basePath}/healthz`, sendHealth);
    app.get(`${basePath}/readyz`, sendReady);
    app.get('/', (_req, res) => {
      res.redirect(302, `${basePath}/`);
    });
  }

  app.use(`${assetPrefix}/vendor`, express.static(vendorDir, { fallthrough: false }));
  app.use(`${assetPrefix}/public`, express.static(publicDir, { fallthrough: false }));

  const proxyHandlers = createApiProxyMiddleware({
    openApiUrl,
    proxyTimeoutMs,
    fetchImpl
  });

  if (basePath !== '/') {
    app.use(`${basePath}/api`, ...proxyHandlers);
  }
  app.use('/api', ...proxyHandlers);

  const handleSsrPage = async (req, res) => {
    const pageSize = parseSsrPageSize(req.query.pageSize);
    const customerId = typeof req.query.customerId === 'string' ? req.query.customerId.trim() : '';

    const { data, warning } = await fetchInitialOrders({
      openApiUrl,
      pageSize,
      customerId,
      timeoutMs: ssrTimeoutMs,
      fetchImpl
    });

    const initialState = {
      items: data.items,
      nextCursor: data.nextCursor,
      prevCursor: data.prevCursor,
      hasNext: data.hasNext,
      hasPrev: data.hasPrev,
      customerId,
      pageSize,
      warning
    };

    const html = renderAdminHtml({ basePath, initialState });
    res
      .status(200)
      .set('Content-Type', 'text/html; charset=utf-8')
      .set('Cache-Control', 'no-store')
      .send(html);
  };

  if (basePath === '/') {
    app.get('/', handleSsrPage);
  } else {
    app.get(basePath, handleSsrPage);
    app.get(`${basePath}/`, handleSsrPage);
  }

  return app;
}

module.exports = {
  createApiProxyMiddleware,
  createApp,
  parseSsrPageSize,
  resolveAngularVendorDir
};
