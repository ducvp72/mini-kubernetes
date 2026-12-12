(function (root, factory) {
  var exported = factory();
  if (typeof module === 'object' && module.exports) {
    module.exports = exported;
  }
  if (typeof root.angular !== 'undefined') {
    root.angular
      .module('orderAdminApp', [])
      .controller('OrderAdminController', ['$http', '$window', exported.OrderAdminController]);
  }
})(typeof globalThis !== 'undefined' ? globalThis : window, function () {
  'use strict';

  var PAGE_SIZE_OPTIONS = [5, 10, 20, 50];
  var STATUS_OPTIONS = ['PENDING', 'CONFIRMED', 'FAILED'];

  function cloneValue(value) {
    if (value === null || value === undefined) {
      return value;
    }
    return JSON.parse(JSON.stringify(value));
  }

  function hasInvoice(order) {
    return Boolean(order && order.invoice !== null && order.invoice !== undefined);
  }

  function buildOrdersListUrl(params) {
    var opts = params || {};
    var query = [];
    var pageSize = Number(opts.pageSize) || 10;
    query.push('pageSize=' + encodeURIComponent(String(pageSize)));

    if (opts.customerId && String(opts.customerId).trim() !== '') {
      query.push('customerId=' + encodeURIComponent(String(opts.customerId).trim()));
    }

    if (opts.nextCursor) {
      query.push('nextCursor=' + encodeURIComponent(String(opts.nextCursor)));
    } else if (opts.prevCursor) {
      query.push('prevCursor=' + encodeURIComponent(String(opts.prevCursor)));
    }

    return 'api/v1/orders?' + query.join('&');
  }

  function buildOrderDetailUrl(orderCode) {
    return 'api/v1/orders/' + encodeURIComponent(String(orderCode || ''));
  }

  function buildInvoiceUrl(orderCode, download) {
    var base = buildOrderDetailUrl(orderCode) + '/invoice';
    return download ? base + '?download=true' : base;
  }

  function buildEditForm(order) {
    if (!order) {
      return null;
    }
    return {
      sku: order.sku || '',
      quantity: Number(order.quantity) || 1,
      unitPrice: Number(order.unitPrice) || 0,
      callbackUrl: order.callbackUrl || '',
      status: order.status || 'PENDING'
    };
  }

  function buildUpdatePayload(form) {
    var src = form || {};
    var trimmedCallback = src.callbackUrl ? String(src.callbackUrl).trim() : '';
    return {
      sku: src.sku ? String(src.sku).trim() : '',
      quantity: Number(src.quantity),
      unitPrice: Number(src.unitPrice),
      callbackUrl: trimmedCallback === '' ? null : trimmedCallback,
      status: src.status || 'PENDING'
    };
  }

  function syncOrderInList(orders, updatedOrder) {
    if (!Array.isArray(orders) || !updatedOrder || !updatedOrder.orderCode) {
      return Array.isArray(orders) ? orders.slice() : [];
    }
    return orders.map(function (item) {
      if (item && item.orderCode === updatedOrder.orderCode) {
        return cloneValue(updatedOrder);
      }
      return item;
    });
  }

  function extractProblemMessage(errorResponse, fallbackMessage) {
    var fallback = fallbackMessage || 'Request failed.';
    if (!errorResponse) {
      return fallback;
    }
    var data = errorResponse.data;
    if (typeof data === 'string' && data.trim() !== '') {
      return data.trim();
    }
    if (data && typeof data === 'object') {
      var parts = [];
      if (data.title) {
        parts.push(String(data.title));
      }
      if (data.detail && data.detail !== data.title) {
        parts.push(String(data.detail));
      }
      if (data.errors && typeof data.errors === 'object') {
        var fieldKeys = Object.keys(data.errors);
        fieldKeys.forEach(function (key) {
          var messages = data.errors[key];
          if (Array.isArray(messages) && messages.length > 0) {
            parts.push(key + ': ' + messages.join(', '));
          }
        });
      }
      if (parts.length > 0) {
        return parts.join(' - ');
      }
    }
    if (errorResponse.status) {
      return fallback + ' (HTTP ' + errorResponse.status + ')';
    }
    return fallback;
  }

  function OrderAdminController($http, $window) {
    var vm = this;
    var initial = ($window && $window.__INITIAL_STATE__) || {};

    vm.hydrated = true;
    vm.pageSizeOptions = PAGE_SIZE_OPTIONS.slice();
    vm.statusOptions = STATUS_OPTIONS.slice();

    vm.orders = Array.isArray(initial.items) ? cloneValue(initial.items) : [];
    vm.nextCursor = initial.nextCursor || null;
    vm.prevCursor = initial.prevCursor || null;
    vm.hasNext = Boolean(initial.hasNext);
    vm.hasPrev = Boolean(initial.hasPrev);
    vm.filters = {
      customerId: initial.customerId || '',
      pageSize: Number(initial.pageSize) || 10
    };
    vm.activeCursorParams = {};

    vm.warningMessage = initial.warning || '';
    vm.listError = '';
    vm.detailError = '';
    vm.updateError = '';
    vm.updateSuccess = '';

    vm.loading = false;
    vm.detailLoading = false;
    vm.saving = false;

    vm.selectedOrder = null;
    vm.editForm = null;

    vm.hasInvoice = hasInvoice;
    vm.getInvoiceUrl = buildInvoiceUrl;

    vm.fetchOrders = function (cursorParams) {
      var cursor = cursorParams || {};
      vm.loading = true;
      vm.listError = '';
      vm.activeCursorParams = {};
      if (cursor.nextCursor) {
        vm.activeCursorParams.nextCursor = cursor.nextCursor;
      } else if (cursor.prevCursor) {
        vm.activeCursorParams.prevCursor = cursor.prevCursor;
      }

      var url = buildOrdersListUrl({
        customerId: vm.filters.customerId,
        pageSize: vm.filters.pageSize,
        nextCursor: vm.activeCursorParams.nextCursor,
        prevCursor: vm.activeCursorParams.prevCursor
      });

      return $http
        .get(url)
        .then(function (response) {
          var page = (response && response.data) || {};
          vm.orders = Array.isArray(page.items) ? page.items : [];
          vm.nextCursor = page.nextCursor || null;
          vm.prevCursor = page.prevCursor || null;
          vm.hasNext = Boolean(page.hasNext);
          vm.hasPrev = Boolean(page.hasPrev);
          vm.warningMessage = '';

          if (vm.selectedOrder) {
            var match = vm.orders.find(function (item) {
              return item && item.orderCode === vm.selectedOrder.orderCode;
            });
            if (match) {
              vm.selectedOrder = cloneValue(match);
            }
          }
          return page;
        })
        .catch(function (err) {
          vm.listError = extractProblemMessage(err, 'Failed to load orders.');
          return null;
        })
        .finally(function () {
          vm.loading = false;
        });
    };

    vm.applyFilters = function () {
      return vm.fetchOrders({});
    };

    vm.resetFilters = function () {
      vm.filters.customerId = '';
      vm.filters.pageSize = 10;
      return vm.fetchOrders({});
    };

    vm.refreshList = function () {
      return vm.fetchOrders(vm.activeCursorParams);
    };

    vm.loadNextPage = function () {
      if (!vm.hasNext || !vm.nextCursor || vm.loading) {
        return null;
      }
      return vm.fetchOrders({ nextCursor: vm.nextCursor });
    };

    vm.loadPrevPage = function () {
      if (!vm.hasPrev || !vm.prevCursor || vm.loading) {
        return null;
      }
      return vm.fetchOrders({ prevCursor: vm.prevCursor });
    };

    vm.selectOrder = function (order) {
      vm.selectedOrder = cloneValue(order);
      vm.editForm = buildEditForm(vm.selectedOrder);
      vm.detailError = '';
      vm.updateError = '';
      vm.updateSuccess = '';
    };

    vm.refreshDetail = function () {
      if (!vm.selectedOrder || !vm.selectedOrder.orderCode || vm.detailLoading) {
        return null;
      }
      vm.detailLoading = true;
      vm.detailError = '';
      var url = buildOrderDetailUrl(vm.selectedOrder.orderCode);

      return $http
        .get(url)
        .then(function (response) {
          var updated = response && response.data;
          if (updated) {
            vm.selectedOrder = cloneValue(updated);
            vm.editForm = buildEditForm(vm.selectedOrder);
            vm.orders = syncOrderInList(vm.orders, updated);
          }
          return updated;
        })
        .catch(function (err) {
          vm.detailError = extractProblemMessage(err, 'Failed to refresh order detail.');
          return null;
        })
        .finally(function () {
          vm.detailLoading = false;
        });
    };

    vm.submitUpdate = function () {
      if (!vm.selectedOrder || !vm.selectedOrder.orderCode || !vm.editForm || vm.saving) {
        return null;
      }
      vm.saving = true;
      vm.updateError = '';
      vm.updateSuccess = '';

      var url = buildOrderDetailUrl(vm.selectedOrder.orderCode);
      var payload = buildUpdatePayload(vm.editForm);

      return $http
        .put(url, payload)
        .then(function (response) {
          var updated = response && response.data;
          if (updated) {
            vm.selectedOrder = cloneValue(updated);
            vm.editForm = buildEditForm(vm.selectedOrder);
            vm.orders = syncOrderInList(vm.orders, updated);
          }
          vm.updateSuccess = 'Order updated. Click Refresh Detail to check for regenerated invoice version.';
          return updated;
        })
        .catch(function (err) {
          vm.updateError = extractProblemMessage(err, 'Failed to update order.');
          return null;
        })
        .finally(function () {
          vm.saving = false;
        });
    };
  }

  return {
    OrderAdminController: OrderAdminController,
    PAGE_SIZE_OPTIONS: PAGE_SIZE_OPTIONS,
    STATUS_OPTIONS: STATUS_OPTIONS,
    buildEditForm: buildEditForm,
    buildInvoiceUrl: buildInvoiceUrl,
    buildOrderDetailUrl: buildOrderDetailUrl,
    buildOrdersListUrl: buildOrdersListUrl,
    buildUpdatePayload: buildUpdatePayload,
    cloneValue: cloneValue,
    extractProblemMessage: extractProblemMessage,
    hasInvoice: hasInvoice,
    syncOrderInList: syncOrderInList
  };
});
