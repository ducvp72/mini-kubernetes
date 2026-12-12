'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const http = require('node:http');
const request = require('supertest');
const { createApp } = require('../src/app');
const { normalizeBasePath, serializeInitialState } = require('../src/ssr');

function startMockOpenApi(handler) {
  return new Promise((resolve) => {
    const server = http.createServer(handler);
    server.listen(0, '127.0.0.1', () => {
      const address = server.address();
      resolve({
        server,
        url: `http://127.0.0.1:${address.port}`,
        close: () => new Promise((done) => server.close(done))
      });
    });
  });
}

function readRequestBody(req) {
  return new Promise((resolve) => {
    const chunks = [];
    req.on('data', (chunk) => chunks.push(chunk));
    req.on('end', () => resolve(Buffer.concat(chunks).toString('utf8')));
  });
}

const SAMPLE_ORDERS_PAGE = {
  items: [
    {
      orderCode: '11111111-1111-1111-1111-111111111111',
      customerId: 'cust-1001',
      sku: 'SKU-WIDGET-<script>alert(1)</script>',
      quantity: 2,
      unitPrice: 19.5,
      totalAmount: 39.0,
      status: 'CONFIRMED',
      callbackUrl: 'https://example.com/hook?a=1&b=2',
      createdAtUtc: '2026-12-12T10:00:00Z',
      updatedAtUtc: '2026-12-12T10:01:00Z',
      invoice: {
        blobName: 'orders/2026/12/11111111-1111-1111-1111-111111111111/invoice-v2.pdf',
        version: 2,
        generatedAtUtc: '2026-12-12T10:01:00Z',
        contentType: 'application/pdf',
        downloadPath: '/api/v1/orders/11111111-1111-1111-1111-111111111111/invoice'
      }
    },
    {
      orderCode: '22222222-2222-2222-2222-222222222222',
      customerId: 'cust-1002',
      sku: 'SKU-NO-INVOICE',
      quantity: 1,
      unitPrice: 12.0,
      totalAmount: 12.0,
      status: 'PENDING',
      callbackUrl: null,
      createdAtUtc: '2026-12-12T10:02:00Z',
      updatedAtUtc: '2026-12-12T10:02:00Z',
      invoice: null
    }
  ],
  nextCursor: 'cursor-next-1',
  prevCursor: null,
  hasNext: true,
  hasPrev: false
};

test('health probes, root redirect, and static assets return expected responses', async () => {
  let draining = false;
  const app = createApp({
    openApiUrl: 'http://127.0.0.1:59999',
    basePath: '/admin',
    isDraining: () => draining
  });

  const healthRes = await request(app).get('/healthz');
  assert.equal(healthRes.status, 200);
  assert.deepEqual(healthRes.body, { status: 'alive' });

  const adminHealthRes = await request(app).get('/admin/healthz');
  assert.equal(adminHealthRes.status, 200);
  assert.deepEqual(adminHealthRes.body, { status: 'alive' });

  const readyRes = await request(app).get('/readyz');
  assert.equal(readyRes.status, 200);
  assert.deepEqual(readyRes.body, { status: 'ready' });

  const adminReadyRes = await request(app).get('/admin/readyz');
  assert.equal(adminReadyRes.status, 200);
  assert.deepEqual(adminReadyRes.body, { status: 'ready' });

  draining = true;
  const drainingRes = await request(app).get('/readyz');
  assert.equal(drainingRes.status, 503);
  assert.deepEqual(drainingRes.body, { status: 'draining' });

  const redirectRes = await request(app).get('/');
  assert.equal(redirectRes.status, 302);
  assert.equal(redirectRes.headers.location, '/admin/');

  const angularRes = await request(app).get('/admin/vendor/angular.min.js');
  assert.equal(angularRes.status, 200);
  assert.match(angularRes.headers['content-type'], /javascript/);

  const appJsRes = await request(app).get('/admin/public/app.js');
  assert.equal(appJsRes.status, 200);

  const stylesRes = await request(app).get('/admin/public/styles.css');
  assert.equal(stylesRes.status, 200);
});

test('GET /admin renders full SSR HTML with preloaded orders, base href, XSS-safe state, and new-tab invoice links', async () => {
  const capturedUrls = [];
  const mock = await startMockOpenApi((req, res) => {
    capturedUrls.push(req.url);
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify(SAMPLE_ORDERS_PAGE));
  });

  try {
    const app = createApp({
      openApiUrl: mock.url,
      basePath: '/admin'
    });

    const res = await request(app).get('/admin');
    assert.equal(res.status, 200);
    assert.match(res.headers['content-type'], /text\/html/);
    assert.equal(capturedUrls[0], '/api/v1/orders?pageSize=10');

    const html = res.text;
    assert.match(html, /<base href="\/admin\/">/);
    assert.match(html, /src="\/admin\/vendor\/angular\.min\.js"/);
    assert.match(html, /src="\/admin\/public\/app\.js"/);
    assert.match(html, /href="\/admin\/public\/styles\.css"/);
    assert.match(html, /11111111-1111-1111-1111-111111111111/);
    assert.match(html, /SKU-WIDGET-&lt;script&gt;alert\(1\)&lt;\/script&gt;/);
    assert.match(
      html,
      /<a class="invoice-link" href="api\/v1\/orders\/11111111-1111-1111-1111-111111111111\/invoice" target="_blank" rel="noopener noreferrer">View Invoice PDF \(v2\)<\/a>/
    );
    assert.match(html, /No invoice \(storage disabled \/ pending\)/);

    const stateMatch = html.match(/window\.__INITIAL_STATE__ = (\{.*?\});<\/script>/);
    assert.ok(stateMatch, 'window.__INITIAL_STATE__ script must be present');
    assert.equal(stateMatch[1].includes('<script>'), false);
    assert.equal(stateMatch[1].includes('</script>'), false);
    assert.match(stateMatch[1], /\\u003cscript\\u003e/);
  } finally {
    await mock.close();
  }
});

test('serializeInitialState escapes XSS characters including line and paragraph separators', () => {
  const serialized = serializeInitialState({
    text: '<script>alert("&")\u2028\u2029</script>'
  });
  assert.equal(serialized.includes('<'), false);
  assert.equal(serialized.includes('>'), false);
  assert.equal(serialized.includes('&'), false);
  assert.equal(serialized.includes('\u2028'), false);
  assert.equal(serialized.includes('\u2029'), false);
  assert.match(serialized, /\\u003cscript\\u003e/);
  assert.match(serialized, /\\u0026/);
  assert.match(serialized, /\\u2028\\u2029/);
});

test('GET /admin gracefully falls back to 200 SSR HTML when upstream is unreachable', async () => {
  const app = createApp({
    openApiUrl: 'http://127.0.0.1:59998',
    basePath: '/admin',
    ssrTimeoutMs: 500
  });

  const res = await request(app).get('/admin/');
  assert.equal(res.status, 200);
  assert.match(res.text, /No orders found\./);
  assert.match(res.text, /Upstream open-api/);
  assert.match(res.text, /"items":\[\]/);
});

test('API proxy forwards invoice binary PDF and headers untouched', async () => {
  const pdfBytes = Buffer.from('%PDF-1.4\n1 0 obj\n<< /Type /Catalog >>\nendobj\n%%EOF\n', 'utf8');
  const seenRequests = [];

  const mock = await startMockOpenApi((req, res) => {
    seenRequests.push({ method: req.method, url: req.url });
    if (req.url === '/api/v1/orders/1111/invoice') {
      res.writeHead(200, {
        'Content-Type': 'application/pdf',
        'Content-Disposition': 'inline; filename="invoice-1111-v1.pdf"',
        'Cache-Control': 'private, no-store'
      });
      res.end(pdfBytes);
      return;
    }
    if (req.url === '/api/v1/orders/1111/invoice?download=true') {
      res.writeHead(200, {
        'Content-Type': 'application/pdf',
        'Content-Disposition': 'attachment; filename="invoice-1111-v1.pdf"',
        'Cache-Control': 'private, no-store'
      });
      res.end(pdfBytes);
      return;
    }
    res.writeHead(404, { 'Content-Type': 'application/problem+json' });
    res.end(JSON.stringify({ title: 'Not Found', status: 404 }));
  });

  try {
    const app = createApp({ openApiUrl: mock.url, basePath: '/admin' });

    const inlineRes = await request(app)
      .get('/admin/api/v1/orders/1111/invoice')
      .buffer(true)
      .parse((res, callback) => {
        const chunks = [];
        res.on('data', (chunk) => chunks.push(chunk));
        res.on('end', () => callback(null, Buffer.concat(chunks)));
      });

    assert.equal(inlineRes.status, 200);
    assert.equal(inlineRes.headers['content-type'], 'application/pdf');
    assert.equal(inlineRes.headers['content-disposition'], 'inline; filename="invoice-1111-v1.pdf"');
    assert.equal(inlineRes.headers['cache-control'], 'private, no-store');
    assert.deepEqual(inlineRes.body, pdfBytes);

    const downloadRes = await request(app).get('/admin/api/v1/orders/1111/invoice?download=true');
    assert.equal(downloadRes.status, 200);
    assert.equal(downloadRes.headers['content-disposition'], 'attachment; filename="invoice-1111-v1.pdf"');

    assert.deepEqual(seenRequests, [
      { method: 'GET', url: '/api/v1/orders/1111/invoice' },
      { method: 'GET', url: '/api/v1/orders/1111/invoice?download=true' }
    ]);
  } finally {
    await mock.close();
  }
});

test('API proxy forwards PUT JSON bodies, query strings, and upstream 409 error responses', async () => {
  const mock = await startMockOpenApi(async (req, res) => {
    const bodyText = await readRequestBody(req);
    if (req.method === 'PUT' && req.url === '/api/v1/orders/ord-200') {
      const parsed = JSON.parse(bodyText);
      res.writeHead(200, { 'Content-Type': 'application/json' });
      res.end(
        JSON.stringify({
          orderCode: 'ord-200',
          customerId: 'cust-1',
          sku: parsed.sku,
          quantity: parsed.quantity,
          unitPrice: parsed.unitPrice,
          totalAmount: parsed.quantity * parsed.unitPrice,
          status: parsed.status,
          callbackUrl: parsed.callbackUrl,
          createdAtUtc: '2026-12-12T10:00:00Z',
          updatedAtUtc: '2026-12-12T10:05:00Z',
          invoice: null
        })
      );
      return;
    }

    if (req.method === 'PUT' && req.url === '/api/v1/orders/ord-409') {
      res.writeHead(409, { 'Content-Type': 'application/problem+json' });
      res.end(
        JSON.stringify({
          type: 'https://httpstatuses.com/409',
          title: 'Conflict',
          status: 409,
          detail: 'Order was modified concurrently.'
        })
      );
      return;
    }

    if (req.method === 'GET' && req.url.startsWith('/api/v1/orders?')) {
      res.writeHead(200, { 'Content-Type': 'application/json' });
      res.end(JSON.stringify({ requestedUrl: req.url, items: [], hasNext: false, hasPrev: false }));
      return;
    }

    res.writeHead(404);
    res.end();
  });

  try {
    const app = createApp({ openApiUrl: mock.url, basePath: '/admin' });

    const putRes = await request(app)
      .put('/admin/api/v1/orders/ord-200')
      .send({
        sku: 'SKU-NEW',
        quantity: 3,
        unitPrice: 15,
        callbackUrl: 'https://example.com/cb',
        status: 'CONFIRMED'
      });

    assert.equal(putRes.status, 200);
    assert.equal(putRes.body.sku, 'SKU-NEW');
    assert.equal(putRes.body.totalAmount, 45);

    const conflictRes = await request(app)
      .put('/admin/api/v1/orders/ord-409')
      .send({ sku: 'SKU-STALE', quantity: 1, unitPrice: 10, status: 'PENDING' });

    assert.equal(conflictRes.status, 409);
    assert.equal(conflictRes.body.detail, 'Order was modified concurrently.');

    const queryRes = await request(app).get('/admin/api/v1/orders?customerId=c1&pageSize=5&nextCursor=cur1');
    assert.equal(queryRes.status, 200);
    assert.equal(queryRes.body.requestedUrl, '/api/v1/orders?customerId=c1&pageSize=5&nextCursor=cur1');

    const methodNotAllowed = await request(app).patch('/admin/api/v1/orders/ord-200').send({});
    assert.equal(methodNotAllowed.status, 405);
  } finally {
    await mock.close();
  }
});

test('API proxy returns 502 ProblemDetails when upstream is down and normalizeBasePath handles edge cases', async () => {
  assert.equal(normalizeBasePath(undefined), '/admin');
  assert.equal(normalizeBasePath('/admin/'), '/admin');
  assert.equal(normalizeBasePath('admin/'), '/admin');
  assert.equal(normalizeBasePath('/'), '/');

  const app = createApp({ openApiUrl: 'http://127.0.0.1:59997', basePath: '/' });
  const ssrAtRoot = await request(app).get('/');
  assert.equal(ssrAtRoot.status, 200);
  assert.match(ssrAtRoot.text, /<base href="\/">/);

  const proxyErr = await request(app).get('/api/v1/orders');
  assert.equal(proxyErr.status, 502);
  assert.equal(proxyErr.body.status, 502);
});
