'use strict';

const EMPTY_PAGE = Object.freeze({
  items: [],
  nextCursor: null,
  prevCursor: null,
  hasNext: false,
  hasPrev: false
});

function normalizeBasePath(rawBasePath) {
  if (!rawBasePath || typeof rawBasePath !== 'string') {
    return '/admin';
  }
  const trimmed = rawBasePath.trim();
  if (trimmed === '' || trimmed === '/') {
    return '/';
  }
  const withLeadingSlash = trimmed.startsWith('/') ? trimmed : `/${trimmed}`;
  return withLeadingSlash.replace(/\/+$/, '') || '/';
}

function escapeHtml(value) {
  if (value === null || value === undefined) {
    return '';
  }
  return String(value)
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;');
}

function serializeInitialState(state) {
  return JSON.stringify(state)
    .replace(/</g, '\\u003c')
    .replace(/>/g, '\\u003e')
    .replace(/&/g, '\\u0026')
    .replace(/\u2028/g, '\\u2028')
    .replace(/\u2029/g, '\\u2029');
}

function normalizeOrdersPage(payload) {
  if (!payload || typeof payload !== 'object') {
    return { ...EMPTY_PAGE, items: [] };
  }
  return {
    items: Array.isArray(payload.items) ? payload.items : [],
    nextCursor: payload.nextCursor ?? null,
    prevCursor: payload.prevCursor ?? null,
    hasNext: Boolean(payload.hasNext),
    hasPrev: Boolean(payload.hasPrev)
  };
}

async function fetchInitialOrders({
  openApiUrl,
  pageSize = 10,
  customerId = '',
  timeoutMs = 2000,
  fetchImpl = fetch
}) {
  const base = String(openApiUrl || 'http://open-api:8080').replace(/\/+$/, '');
  const query = new URLSearchParams();
  query.set('pageSize', String(pageSize));
  if (customerId && String(customerId).trim() !== '') {
    query.set('customerId', String(customerId).trim());
  }

  const targetUrl = `${base}/api/v1/orders?${query.toString()}`;

  try {
    const response = await fetchImpl(targetUrl, {
      method: 'GET',
      headers: { Accept: 'application/json' },
      signal: AbortSignal.timeout(timeoutMs)
    });

    if (!response.ok) {
      return {
        data: { ...EMPTY_PAGE, items: [] },
        warning: `Upstream open-api returned HTTP ${response.status} during SSR; showing empty order list.`
      };
    }

    const payload = await response.json();
    return {
      data: normalizeOrdersPage(payload),
      warning: ''
    };
  } catch (err) {
    const reason = err && err.name === 'TimeoutError' ? 'timed out' : 'is unreachable';
    return {
      data: { ...EMPTY_PAGE, items: [] },
      warning: `Upstream open-api ${reason} during SSR; showing empty order list.`
    };
  }
}

function renderSsrInvoiceCell(order) {
  if (order && order.invoice !== null && order.invoice !== undefined) {
    const encodedCode = encodeURIComponent(order.orderCode || '');
    const version = escapeHtml(order.invoice.version);
    return [
      `<a class="invoice-link" href="api/v1/orders/${encodedCode}/invoice" target="_blank" rel="noopener noreferrer">View Invoice PDF (v${version})</a>`,
      `<a class="invoice-download" href="api/v1/orders/${encodedCode}/invoice?download=true">Download</a>`
    ].join(' ');
  }
  return '<span class="muted">No invoice (storage disabled / pending)</span>';
}

function renderSsrOrderRows(items) {
  if (!Array.isArray(items) || items.length === 0) {
    return '<tr><td colspan="7" class="empty-cell">No orders found.</td></tr>';
  }

  return items
    .map((order) => {
      const status = String(order.status || 'PENDING').toUpperCase();
      const statusClass = `status-badge status-${escapeHtml(status.toLowerCase())}`;
      return [
        `<tr data-order-code="${escapeHtml(order.orderCode)}">`,
        `<td class="mono">${escapeHtml(order.orderCode)}</td>`,
        `<td>${escapeHtml(order.customerId)}</td>`,
        `<td>${escapeHtml(order.sku)}</td>`,
        `<td class="num">${escapeHtml(order.quantity)}</td>`,
        `<td class="num">${escapeHtml(order.totalAmount)}</td>`,
        `<td><span class="${statusClass}">${escapeHtml(status)}</span></td>`,
        `<td class="invoice-cell">${renderSsrInvoiceCell(order)}</td>`,
        '</tr>'
      ].join('');
    })
    .join('\n          ');
}

function renderAdminHtml({ basePath, initialState }) {
  const normalizedBase = normalizeBasePath(basePath);
  const baseHref = normalizedBase === '/' ? '/' : `${normalizedBase}/`;
  const assetPrefix = normalizedBase === '/' ? '' : normalizedBase;
  const items = Array.isArray(initialState.items) ? initialState.items : [];
  const warningHtml = initialState.warning
    ? `<div id="ssr-warning" class="alert alert-warning" ng-if="!vm.hydrated">${escapeHtml(initialState.warning)}</div>`
    : '';

  return `<!DOCTYPE html>
<html lang="en" ng-app="orderAdminApp">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <base href="${escapeHtml(baseHref)}">
  <title>Mini-K8s Order Admin</title>
  <link rel="stylesheet" href="${escapeHtml(assetPrefix)}/public/styles.css">
</head>
<body ng-controller="OrderAdminController as vm">
  <div class="page-shell">
    <header class="topbar">
      <div>
        <h1>Order Admin Portal</h1>
        <p class="subtitle">Express SSR + AngularJS 1.x Order &amp; Invoice Management</p>
      </div>
      <div class="topbar-actions">
        <span class="badge">SSR Hydrated</span>
        <button type="button" class="btn btn-secondary" ng-click="vm.refreshList()" ng-disabled="vm.loading">Refresh List</button>
      </div>
    </header>

    ${warningHtml}
    <div class="alert alert-warning" ng-if="vm.hydrated && vm.warningMessage" ng-cloak>{{vm.warningMessage}}</div>
    <div class="alert alert-error" ng-if="vm.listError" ng-cloak>{{vm.listError}}</div>

    <section class="panel filters-panel">
      <form class="filters-form" ng-submit="vm.applyFilters()">
        <label class="field">
          <span>Customer ID</span>
          <input type="text" ng-model="vm.filters.customerId" placeholder="e.g. cust-1001">
        </label>
        <label class="field">
          <span>Page Size</span>
          <select ng-model="vm.filters.pageSize" ng-options="size for size in vm.pageSizeOptions" ng-change="vm.applyFilters()"></select>
        </label>
        <div class="filter-buttons">
          <button type="submit" class="btn btn-primary" ng-disabled="vm.loading">Apply</button>
          <button type="button" class="btn btn-secondary" ng-click="vm.resetFilters()" ng-disabled="vm.loading">Reset</button>
        </div>
      </form>
    </section>

    <main class="workspace-grid">
      <section class="panel orders-panel">
        <div class="panel-header">
          <h2>Orders</h2>
          <span id="ssr-summary" class="muted" ng-if="!vm.hydrated">Showing ${items.length} order(s) (SSR)</span>
          <span class="muted" ng-if="vm.hydrated" ng-cloak>Showing {{vm.orders.length}} order(s)</span>
        </div>

        <div class="table-wrap">
          <table class="orders-table">
            <thead>
              <tr>
                <th>Order Code</th>
                <th>Customer</th>
                <th>SKU</th>
                <th class="num">Qty</th>
                <th class="num">Total</th>
                <th>Status</th>
                <th>Invoice</th>
              </tr>
            </thead>
            <tbody id="ssr-orders-body" ng-if="!vm.hydrated">
          ${renderSsrOrderRows(items)}
            </tbody>
            <tbody ng-if="vm.hydrated" ng-cloak>
              <tr ng-if="vm.orders.length === 0">
                <td colspan="7" class="empty-cell">No orders found.</td>
              </tr>
              <tr ng-repeat="order in vm.orders track by order.orderCode"
                  ng-click="vm.selectOrder(order)"
                  ng-class="{'row-selected': vm.selectedOrder && vm.selectedOrder.orderCode === order.orderCode}"
                  class="clickable-row">
                <td class="mono">{{order.orderCode}}</td>
                <td>{{order.customerId}}</td>
                <td>{{order.sku}}</td>
                <td class="num">{{order.quantity}}</td>
                <td class="num">{{order.totalAmount}}</td>
                <td><span class="status-badge" ng-class="'status-' + (order.status || 'pending').toLowerCase()">{{order.status}}</span></td>
                <td class="invoice-cell" ng-click="$event.stopPropagation()">
                  <span ng-if="order.invoice !== null && order.invoice !== undefined">
                    <a class="invoice-link"
                       ng-href="api/v1/orders/{{order.orderCode}}/invoice"
                       target="_blank"
                       rel="noopener noreferrer">View Invoice PDF (v{{order.invoice.version}})</a>
                    <a class="invoice-download"
                       ng-href="api/v1/orders/{{order.orderCode}}/invoice?download=true">Download</a>
                  </span>
                  <span class="muted" ng-if="order.invoice === null || order.invoice === undefined">No invoice (storage disabled / pending)</span>
                </td>
              </tr>
            </tbody>
          </table>
        </div>

        <div class="pagination-bar" ng-cloak>
          <button type="button" class="btn btn-secondary" ng-click="vm.loadPrevPage()" ng-disabled="!vm.hasPrev || vm.loading">Prev</button>
          <span class="muted">Cursor Navigation</span>
          <button type="button" class="btn btn-secondary" ng-click="vm.loadNextPage()" ng-disabled="!vm.hasNext || vm.loading">Next</button>
        </div>
      </section>

      <aside class="panel detail-panel" ng-cloak>
        <div class="panel-header">
          <h2>Order Detail &amp; Edit</h2>
          <button type="button"
                  class="btn btn-secondary"
                  ng-if="vm.selectedOrder"
                  ng-click="vm.refreshDetail()"
                  ng-disabled="vm.detailLoading || vm.saving">Refresh Detail</button>
        </div>

        <p class="muted" ng-if="!vm.selectedOrder">Select an order row to inspect all fields, edit order details, or view its invoice.</p>

        <div ng-if="vm.selectedOrder">
          <div class="alert alert-error" ng-if="vm.detailError">{{vm.detailError}}</div>

          <dl class="detail-list">
            <div class="detail-item"><dt>orderCode</dt><dd class="mono">{{vm.selectedOrder.orderCode}}</dd></div>
            <div class="detail-item"><dt>customerId</dt><dd>{{vm.selectedOrder.customerId}}</dd></div>
            <div class="detail-item"><dt>sku</dt><dd>{{vm.selectedOrder.sku}}</dd></div>
            <div class="detail-item"><dt>quantity</dt><dd>{{vm.selectedOrder.quantity}}</dd></div>
            <div class="detail-item"><dt>unitPrice</dt><dd>{{vm.selectedOrder.unitPrice}}</dd></div>
            <div class="detail-item"><dt>totalAmount</dt><dd>{{vm.selectedOrder.totalAmount}}</dd></div>
            <div class="detail-item"><dt>status</dt><dd>{{vm.selectedOrder.status}}</dd></div>
            <div class="detail-item"><dt>callbackUrl</dt><dd class="mono">{{vm.selectedOrder.callbackUrl || '—'}}</dd></div>
            <div class="detail-item"><dt>createdAtUtc</dt><dd class="mono">{{vm.selectedOrder.createdAtUtc}}</dd></div>
            <div class="detail-item"><dt>updatedAtUtc</dt><dd class="mono">{{vm.selectedOrder.updatedAtUtc}}</dd></div>
            <div class="detail-item detail-invoice">
              <dt>invoice</dt>
              <dd>
                <div ng-if="vm.selectedOrder.invoice !== null && vm.selectedOrder.invoice !== undefined" class="invoice-meta">
                  <div><strong>blobName:</strong> <span class="mono">{{vm.selectedOrder.invoice.blobName}}</span></div>
                  <div><strong>version:</strong> v{{vm.selectedOrder.invoice.version}}</div>
                  <div><strong>generatedAtUtc:</strong> <span class="mono">{{vm.selectedOrder.invoice.generatedAtUtc}}</span></div>
                  <div><strong>contentType:</strong> {{vm.selectedOrder.invoice.contentType}}</div>
                  <div><strong>downloadPath:</strong> <span class="mono">{{vm.selectedOrder.invoice.downloadPath}}</span></div>
                  <div class="invoice-actions">
                    <a class="btn btn-primary btn-sm"
                       ng-href="api/v1/orders/{{vm.selectedOrder.orderCode}}/invoice"
                       target="_blank"
                       rel="noopener noreferrer">View Invoice PDF (v{{vm.selectedOrder.invoice.version}})</a>
                    <a class="btn btn-secondary btn-sm"
                       ng-href="api/v1/orders/{{vm.selectedOrder.orderCode}}/invoice?download=true">Download</a>
                  </div>
                </div>
                <span class="muted" ng-if="vm.selectedOrder.invoice === null || vm.selectedOrder.invoice === undefined">No invoice (storage disabled / pending)</span>
              </dd>
            </div>
          </dl>

          <hr class="divider">

          <h3>Update Order</h3>
          <div class="alert alert-success" ng-if="vm.updateSuccess">{{vm.updateSuccess}}</div>
          <div class="alert alert-error" ng-if="vm.updateError">{{vm.updateError}}</div>

          <form class="edit-form" ng-submit="vm.submitUpdate()">
            <label class="field">
              <span>SKU</span>
              <input type="text" ng-model="vm.editForm.sku" required>
            </label>
            <div class="form-row">
              <label class="field">
                <span>Quantity</span>
                <input type="number" min="1" step="1" ng-model="vm.editForm.quantity" required>
              </label>
              <label class="field">
                <span>Unit Price</span>
                <input type="number" min="0" step="0.01" ng-model="vm.editForm.unitPrice" required>
              </label>
            </div>
            <label class="field">
              <span>Status</span>
              <select ng-model="vm.editForm.status" ng-options="status for status in vm.statusOptions" required></select>
            </label>
            <label class="field">
              <span>Callback URL</span>
              <input type="url" ng-model="vm.editForm.callbackUrl" placeholder="https://example.com/webhook">
            </label>
            <div class="form-actions">
              <button type="submit" class="btn btn-primary" ng-disabled="vm.saving">
                {{vm.saving ? 'Saving...' : 'Save Changes'}}
              </button>
            </div>
          </form>
        </div>
      </aside>
    </main>
  </div>

  <script>window.__INITIAL_STATE__ = ${serializeInitialState(initialState)};</script>
  <script src="${escapeHtml(assetPrefix)}/vendor/angular.min.js"></script>
  <script src="${escapeHtml(assetPrefix)}/public/app.js"></script>
</body>
</html>`;
}

module.exports = {
  EMPTY_PAGE,
  escapeHtml,
  fetchInitialOrders,
  normalizeBasePath,
  normalizeOrdersPage,
  renderAdminHtml,
  renderSsrOrderRows,
  serializeInitialState
};
