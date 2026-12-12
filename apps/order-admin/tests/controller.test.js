'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const {
  OrderAdminController,
  buildInvoiceUrl,
  buildOrderDetailUrl,
  buildOrdersListUrl,
  buildUpdatePayload,
  extractProblemMessage,
  hasInvoice,
  syncOrderInList
} = require('../public/app');

function makeOrder(overrides = {}) {
  return {
    orderCode: 'ord-001',
    customerId: 'cust-1',
    sku: 'SKU-ALPHA',
    quantity: 2,
    unitPrice: 25.5,
    totalAmount: 51.0,
    status: 'PENDING',
    callbackUrl: 'https://example.com/hook',
    createdAtUtc: '2026-12-12T10:00:00Z',
    updatedAtUtc: '2026-12-12T10:00:00Z',
    invoice: null,
    ...overrides
  };
}

function createFakeHttp(routes) {
  const calls = [];
  return {
    calls,
    get(url) {
      calls.push({ method: 'GET', url });
      const handler = routes.GET && routes.GET[url];
      if (!handler) {
        return Promise.reject({ status: 404, data: { title: 'Not Found', status: 404 } });
      }
      return handler();
    },
    put(url, body) {
      calls.push({ method: 'PUT', url, body });
      const handler = routes.PUT && routes.PUT[url];
      if (!handler) {
        return Promise.reject({ status: 404, data: { title: 'Not Found', status: 404 } });
      }
      return handler(body);
    }
  };
}

test('OrderAdminController hydrates initial state and drives bidirectional cursor pagination', async () => {
  const order1 = makeOrder({ orderCode: 'ord-001' });
  const order2 = makeOrder({
    orderCode: 'ord-002',
    invoice: {
      blobName: 'orders/2026/12/ord-002/invoice-v1.pdf',
      version: 1,
      generatedAtUtc: '2026-12-12T10:01:00Z',
      contentType: 'application/pdf',
      downloadPath: '/api/v1/orders/ord-002/invoice'
    }
  });

  const http = createFakeHttp({
    GET: {
      'api/v1/orders?pageSize=10&nextCursor=next-1': () =>
        Promise.resolve({
          data: {
            items: [order2],
            nextCursor: null,
            prevCursor: 'prev-1',
            hasNext: false,
            hasPrev: true
          }
        }),
      'api/v1/orders?pageSize=10&prevCursor=prev-1': () =>
        Promise.resolve({
          data: {
            items: [order1],
            nextCursor: 'next-1',
            prevCursor: null,
            hasNext: true,
            hasPrev: false
          }
        }),
      'api/v1/orders?pageSize=20&customerId=cust-9': () =>
        Promise.resolve({
          data: {
            items: [],
            nextCursor: null,
            prevCursor: null,
            hasNext: false,
            hasPrev: false
          }
        })
    }
  });

  const vm = new OrderAdminController(http, {
    __INITIAL_STATE__: {
      items: [order1],
      nextCursor: 'next-1',
      prevCursor: null,
      hasNext: true,
      hasPrev: false,
      customerId: '',
      pageSize: 10,
      warning: ''
    }
  });

  assert.equal(vm.hydrated, true);
  assert.equal(vm.orders.length, 1);
  assert.equal(vm.hasNext, true);
  assert.equal(vm.hasPrev, false);

  // Disabled Prev guard should not issue a request
  assert.equal(vm.loadPrevPage(), null);
  assert.equal(http.calls.length, 0);

  await vm.loadNextPage();
  assert.equal(vm.orders[0].orderCode, 'ord-002');
  assert.equal(vm.hasNext, false);
  assert.equal(vm.hasPrev, true);

  // Disabled Next guard should not issue a request
  assert.equal(vm.loadNextPage(), null);

  await vm.loadPrevPage();
  assert.equal(vm.orders[0].orderCode, 'ord-001');
  assert.equal(vm.hasNext, true);
  assert.equal(vm.hasPrev, false);

  vm.filters.customerId = ' cust-9 ';
  vm.filters.pageSize = 20;
  await vm.applyFilters();
  assert.equal(vm.orders.length, 0);
  assert.equal(http.calls[2].url, 'api/v1/orders?pageSize=20&customerId=cust-9');
});

test('OrderAdminController preserves unified detail-list parity and refreshes regenerated invoice version', async () => {
  const initialOrder = makeOrder({
    orderCode: 'ord-100',
    invoice: {
      blobName: 'orders/2026/12/ord-100/invoice-v1.pdf',
      version: 1,
      generatedAtUtc: '2026-12-12T10:01:00Z',
      contentType: 'application/pdf',
      downloadPath: '/api/v1/orders/ord-100/invoice'
    }
  });

  const refreshedOrder = makeOrder({
    orderCode: 'ord-100',
    sku: 'SKU-BETA',
    quantity: 4,
    unitPrice: 20.0,
    totalAmount: 80.0,
    status: 'CONFIRMED',
    updatedAtUtc: '2026-12-12T10:05:00Z',
    invoice: {
      blobName: 'orders/2026/12/ord-100/invoice-v2.pdf',
      version: 2,
      generatedAtUtc: '2026-12-12T10:05:01Z',
      contentType: 'application/pdf',
      downloadPath: '/api/v1/orders/ord-100/invoice'
    }
  });

  const http = createFakeHttp({
    GET: {
      'api/v1/orders/ord-100': () => Promise.resolve({ data: refreshedOrder })
    }
  });

  const vm = new OrderAdminController(http, {
    __INITIAL_STATE__: {
      items: [initialOrder],
      hasNext: false,
      hasPrev: false
    }
  });

  vm.selectOrder(vm.orders[0]);
  assert.deepEqual(Object.keys(vm.selectedOrder).sort(), Object.keys(vm.orders[0]).sort());
  assert.equal(vm.selectedOrder.invoice.version, 1);

  await vm.refreshDetail();
  assert.equal(vm.selectedOrder.invoice.version, 2);
  assert.equal(vm.orders[0].invoice.version, 2);
  assert.equal(vm.orders[0].totalAmount, 80.0);
});

test('OrderAdminController submitUpdate sends PUT payload, syncs list/detail, and surfaces ProblemDetails errors', async () => {
  const order = makeOrder({ orderCode: 'ord-300' });
  const updated = makeOrder({
    orderCode: 'ord-300',
    sku: 'SKU-UPDATED',
    quantity: 5,
    unitPrice: 10,
    totalAmount: 50,
    status: 'CONFIRMED',
    callbackUrl: null
  });

  let failNextPut = false;
  const http = createFakeHttp({
    PUT: {
      'api/v1/orders/ord-300': () => {
        if (failNextPut) {
          return Promise.reject({
            status: 409,
            data: {
              title: 'Conflict',
              detail: 'Concurrent update detected.',
              errors: { rowVersion: ['Stale order state'] }
            }
          });
        }
        return Promise.resolve({ data: updated });
      }
    }
  });

  const vm = new OrderAdminController(http, {
    __INITIAL_STATE__: { items: [order], hasNext: false, hasPrev: false }
  });

  vm.selectOrder(order);
  vm.editForm.sku = ' SKU-UPDATED ';
  vm.editForm.quantity = 5;
  vm.editForm.unitPrice = 10;
  vm.editForm.callbackUrl = '   ';
  vm.editForm.status = 'CONFIRMED';

  await vm.submitUpdate();
  assert.deepEqual(http.calls[0].body, {
    sku: 'SKU-UPDATED',
    quantity: 5,
    unitPrice: 10,
    callbackUrl: null,
    status: 'CONFIRMED'
  });
  assert.equal(vm.selectedOrder.totalAmount, 50);
  assert.equal(vm.orders[0].sku, 'SKU-UPDATED');
  assert.match(vm.updateSuccess, /Order updated/);
  assert.equal(vm.updateError, '');

  failNextPut = true;
  await vm.submitUpdate();
  assert.equal(vm.updateSuccess, '');
  assert.match(vm.updateError, /Conflict - Concurrent update detected\. - rowVersion: Stale order state/);
});

test('Helper functions handle invoice URLs, null states, list sync, and URL builders accurately', () => {
  assert.equal(hasInvoice(null), false);
  assert.equal(hasInvoice({ orderCode: 'a', invoice: null }), false);
  assert.equal(hasInvoice({ orderCode: 'a', invoice: { version: 1 } }), true);

  assert.equal(buildInvoiceUrl('ord/1', false), 'api/v1/orders/ord%2F1/invoice');
  assert.equal(buildInvoiceUrl('ord/1', true), 'api/v1/orders/ord%2F1/invoice?download=true');
  assert.equal(buildOrderDetailUrl('ord-9'), 'api/v1/orders/ord-9');
  assert.equal(
    buildOrdersListUrl({ pageSize: 5, customerId: 'c1', nextCursor: 'n1', prevCursor: 'p1' }),
    'api/v1/orders?pageSize=5&customerId=c1&nextCursor=n1'
  );
  assert.deepEqual(
    buildUpdatePayload({ sku: 'S1', quantity: '3', unitPrice: '4.5', callbackUrl: '', status: 'FAILED' }),
    { sku: 'S1', quantity: 3, unitPrice: 4.5, callbackUrl: null, status: 'FAILED' }
  );

  const synced = syncOrderInList([makeOrder({ orderCode: 'a', sku: 'OLD' })], makeOrder({ orderCode: 'a', sku: 'NEW' }));
  assert.equal(synced[0].sku, 'NEW');
  assert.equal(extractProblemMessage({ status: 400 }, 'Bad request'), 'Bad request (HTTP 400)');
});
