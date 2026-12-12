#!/usr/bin/env bash
set -euo pipefail

BASE_URL="${OPEN_API_URL:-http://127.0.0.1:8080}"
ORDER_HEALTH_URL="${ORDER_HEALTH_URL:-http://127.0.0.1:8081}"
WEBHOOK_HEALTH_URL="${WEBHOOK_HEALTH_URL:-http://127.0.0.1:8082}"
ORDER_WEB_URL="${ORDER_WEB_URL:-http://127.0.0.1:3000}"
ORDER_ADMIN_URL="${ORDER_ADMIN_URL:-http://127.0.0.1:3002}"
CALLBACK_URL="${CALLBACK_URL:-http://mock-webhook:8090/callback}"
KAFKA_UI_URL="${KAFKA_UI_URL:-http://127.0.0.1:8085}"
EXPECT_INVOICE="${EXPECT_INVOICE:-true}"

echo "==> 1. Checking health & readiness probes across backend, frontends, Kafka UI & Squid"
curl -fsS "${BASE_URL}/healthz" >/dev/null
curl -fsS "${BASE_URL}/readyz" >/dev/null
curl -fsS "${ORDER_HEALTH_URL}/healthz" >/dev/null
curl -fsS "${ORDER_HEALTH_URL}/readyz" >/dev/null
curl -fsS "${WEBHOOK_HEALTH_URL}/healthz" >/dev/null
curl -fsS "${WEBHOOK_HEALTH_URL}/readyz" >/dev/null
curl -fsS "${ORDER_WEB_URL}/healthz" >/dev/null
curl -fsS "${ORDER_WEB_URL}/readyz" >/dev/null
curl -fsS "${ORDER_ADMIN_URL}/healthz" >/dev/null
curl -fsS "${ORDER_ADMIN_URL}/readyz" >/dev/null

KAFKA_UI_HTTP=$(curl -sS -o /dev/null -w "%{http_code}" "${KAFKA_UI_URL}")
if [ "${KAFKA_UI_HTTP}" != "200" ]; then
  echo "FAIL: Kafka UI at ${KAFKA_UI_URL} returned HTTP ${KAFKA_UI_HTTP} (expected 200)"
  exit 1
fi

docker exec mini-k8s-squid-proxy nc -z 127.0.0.1 3128
echo "OK: All services, frontends, Kafka UI, and Squid proxy (:3128) are healthy & ready."

echo "==> 2. Verifying React Hooks SPA & Express SSR + AngularJS admin HTML"
WEB_HTML=$(curl -fsS "${ORDER_WEB_URL}/")
echo "${WEB_HTML}" | grep -q '<div id="root"></div>'
ADMIN_HTML=$(curl -fsS "${ORDER_ADMIN_URL}/admin")
echo "${ADMIN_HTML}" | grep -q '<base href="/admin/">'
echo "OK: order-web (/) and order-admin SSR (/admin) served valid HTML."

IDEM_KEY="smoke-$(date +%s)-$$"
CUSTOMER_ID="cust-smoke-$$"

echo "==> 3. Creating order via POST /api/v1/orders (expect 202 Accepted)"
CREATE_HTTP=$(curl -sS -o /tmp/smoke_create.json -w "%{http_code}" \
  -X POST "${BASE_URL}/api/v1/orders" \
  -H "Content-Type: application/json" \
  -H "Idempotency-Key: ${IDEM_KEY}" \
  -d "{\"customerId\":\"${CUSTOMER_ID}\",\"sku\":\"PROMO-FLASH-01\",\"quantity\":2,\"unitPrice\":49.99,\"callbackUrl\":\"${CALLBACK_URL}\",\"simulateWorkMs\":10}")

if [ "${CREATE_HTTP}" != "202" ]; then
  echo "FAIL: expected 202, got ${CREATE_HTTP}: $(cat /tmp/smoke_create.json)"
  exit 1
fi

ORDER_CODE=$(python3 -c 'import json; d=json.load(open("/tmp/smoke_create.json")); print(d["orderCode"])')
echo "OK: Created orderCode=${ORDER_CODE}"

echo "==> 4. Testing idempotency duplicate submission"
DUP_HTTP=$(curl -sS -o /tmp/smoke_dup.json -w "%{http_code}" \
  -X POST "${BASE_URL}/api/v1/orders" \
  -H "Content-Type: application/json" \
  -H "Idempotency-Key: ${IDEM_KEY}" \
  -d "{\"customerId\":\"${CUSTOMER_ID}\",\"sku\":\"PROMO-FLASH-01\",\"quantity\":2,\"unitPrice\":49.99,\"callbackUrl\":\"${CALLBACK_URL}\",\"simulateWorkMs\":10}")

if [ "${DUP_HTTP}" != "202" ]; then
  echo "FAIL: duplicate request returned ${DUP_HTTP}"
  exit 1
fi

python3 - "${ORDER_CODE}" <<'PY'
import json, sys
expected = sys.argv[1]
data = json.load(open("/tmp/smoke_dup.json"))
assert data["orderCode"] == expected, f"Expected {expected}, got {data}"
assert data["deduplicated"] is True, f"Expected deduplicated=True, got {data}"
print("OK: Idempotency verified (same orderCode, deduplicated=true).")
PY

echo "==> 5. Polling GET /api/v1/orders/${ORDER_CODE} until CONFIRMED (and invoice v1 when EXPECT_INVOICE=${EXPECT_INVOICE})"
READY=0
for i in $(seq 1 30); do
  curl -fsS "${BASE_URL}/api/v1/orders/${ORDER_CODE}" -o /tmp/smoke_get.json
  DONE=$(python3 - "${EXPECT_INVOICE}" <<'PY'
import json, sys
d = json.load(open("/tmp/smoke_get.json"))
expect_inv = sys.argv[1].lower() == "true"
if d["status"] == "CONFIRMED":
    if not expect_inv or (d.get("invoice") and d["invoice"]["version"] >= 1):
        print("1")
        sys.exit(0)
print("0")
PY
)
  if [ "${DONE}" = "1" ]; then
    READY=1
    echo "OK: Order ${ORDER_CODE} reached CONFIRMED (expect_invoice=${EXPECT_INVOICE}) on attempt ${i}."
    break
  fi
  sleep 1
done

if [ "${READY}" -ne 1 ]; then
  echo "FAIL: Order did not reach expected state in time: $(cat /tmp/smoke_get.json)"
  exit 1
fi

echo "==> 6. Verifying list vs detail 1-to-1 unified schema parity & invoice contract (${EXPECT_INVOICE})"
curl -fsS "${BASE_URL}/api/v1/orders?customerId=${CUSTOMER_ID}&pageSize=10" -o /tmp/smoke_list_one.json
python3 - "${ORDER_CODE}" "${EXPECT_INVOICE}" <<'PY'
import json, sys
code = sys.argv[1]
expect_inv = sys.argv[2].lower() == "true"
detail = json.load(open("/tmp/smoke_get.json"))
items = json.load(open("/tmp/smoke_list_one.json"))["items"]
matched = [x for x in items if x["orderCode"] == code]
assert len(matched) == 1, f"Order {code} missing from list: {items}"
list_item = matched[0]
assert list_item == detail, f"List item drifted from detail!\nList:   {list_item}\nDetail: {detail}"
if expect_inv:
    assert detail["invoice"] is not None and detail["invoice"]["version"] == 1, detail
else:
    assert detail["invoice"] is None, f"Expected invoice=null when disabled, got {detail['invoice']}"
print("OK: List and detail items match 1-to-1 and invoice field matches toggle state.")
PY

if [ "${EXPECT_INVOICE}" = "true" ]; then
  echo "==> 6a. Verifying inline PDF invoice (v1) via open-api, order-web proxy, and order-admin proxy"
  curl -fsS -D /tmp/smoke_inv_headers.txt "${BASE_URL}/api/v1/orders/${ORDER_CODE}/invoice" -o /tmp/smoke_inv_v1.pdf
  grep -iq '^content-type:.*application/pdf' /tmp/smoke_inv_headers.txt
  grep -iq '^content-disposition:.*inline;' /tmp/smoke_inv_headers.txt
  python3 -c 'data=open("/tmp/smoke_inv_v1.pdf","rb").read(); assert data.startswith(b"%PDF-1.4") and b"%%EOF" in data, f"Invalid PDF: {data[:40]}"'

  curl -fsS -D /tmp/smoke_dl_headers.txt "${BASE_URL}/api/v1/orders/${ORDER_CODE}/invoice?download=true" -o /dev/null
  grep -iq '^content-disposition:.*attachment;' /tmp/smoke_dl_headers.txt

  # Also verify UI reverse proxies preserve PDF bytes and inline headers
  curl -fsS "${ORDER_WEB_URL}/web-api/v1/orders/${ORDER_CODE}/invoice" -o /tmp/smoke_inv_web.pdf
  cmp -s /tmp/smoke_inv_v1.pdf /tmp/smoke_inv_web.pdf
  curl -fsS "${ORDER_ADMIN_URL}/admin/api/v1/orders/${ORDER_CODE}/invoice" -o /tmp/smoke_inv_admin.pdf
  cmp -s /tmp/smoke_inv_v1.pdf /tmp/smoke_inv_admin.pdf
  echo "OK: PDF v1 verified (%PDF-1.4, inline default, ?download=true attachment, web & admin proxy parity)."

  echo "==> 7. Testing PUT /api/v1/orders/${ORDER_CODE} update & async PDF v2 regeneration"
  PUT_HTTP=$(curl -sS -o /tmp/smoke_put.json -w "%{http_code}" \
    -X PUT "${BASE_URL}/api/v1/orders/${ORDER_CODE}" \
    -H "Content-Type: application/json" \
    -d "{\"sku\":\"PROMO-UPDATED-02\",\"quantity\":4,\"unitPrice\":55.00,\"callbackUrl\":\"${CALLBACK_URL}\",\"status\":\"CONFIRMED\"}")
  if [ "${PUT_HTTP}" != "200" ]; then
    echo "FAIL: expected 200 on PUT, got ${PUT_HTTP}: $(cat /tmp/smoke_put.json)"
    exit 1
  fi
  python3 -c 'import json; d=json.load(open("/tmp/smoke_put.json")); assert d["sku"]=="PROMO-UPDATED-02" and d["quantity"]==4 and d["totalAmount"]==220.0, d'

  V2_READY=0
  for i in $(seq 1 30); do
    curl -fsS "${BASE_URL}/api/v1/orders/${ORDER_CODE}" -o /tmp/smoke_get_v2.json
    VER=$(python3 -c 'import json; d=json.load(open("/tmp/smoke_get_v2.json")); print((d.get("invoice") or {}).get("version", 0))')
    if [ "${VER}" -ge 2 ]; then
      V2_READY=1
      echo "OK: Async invoice regenerated to v${VER} on attempt ${i}."
      break
    fi
    sleep 1
  done
  if [ "${V2_READY}" -ne 1 ]; then
    echo "FAIL: Invoice v2 was not regenerated in time: $(cat /tmp/smoke_get_v2.json)"
    exit 1
  fi
else
  echo "==> 6b. Verifying GET /invoice returns 404 when InvoiceStorage:Enabled=false"
  INV_404=$(curl -sS -o /dev/null -w "%{http_code}" "${BASE_URL}/api/v1/orders/${ORDER_CODE}/invoice")
  if [ "${INV_404}" != "404" ]; then
    echo "FAIL: expected 404 when InvoiceStorage is disabled, got ${INV_404}"
    exit 1
  fi
  echo "OK: GET /invoice returned 404 cleanly when disabled."
fi

echo "==> 8. Creating extra orders and testing bidirectional cursor pagination (next & prev)"
for n in 1 2 3; do
  curl -fsS -X POST "${BASE_URL}/api/v1/orders" \
    -H "Content-Type: application/json" \
    -H "Idempotency-Key: ${IDEM_KEY}-extra-${n}" \
    -d "{\"customerId\":\"${CUSTOMER_ID}\",\"sku\":\"PROMO-FLASH-0${n}\",\"quantity\":${n},\"unitPrice\":19.50,\"callbackUrl\":\"${CALLBACK_URL}\"}" >/dev/null
done

curl -fsS "${BASE_URL}/api/v1/orders?customerId=${CUSTOMER_ID}&pageSize=2" -o /tmp/smoke_page1.json
NEXT_CURSOR=$(python3 -c 'import json; d=json.load(open("/tmp/smoke_page1.json")); assert len(d["items"])==2 and d["hasNext"] is True; print(d["nextCursor"])')

curl -fsS "${BASE_URL}/api/v1/orders?customerId=${CUSTOMER_ID}&pageSize=2&nextCursor=${NEXT_CURSOR}" -o /tmp/smoke_page2.json
PREV_CURSOR=$(python3 -c 'import json; d=json.load(open("/tmp/smoke_page2.json")); assert len(d["items"])==2 and d["hasPrev"] is True; print(d["prevCursor"])')

curl -fsS "${BASE_URL}/api/v1/orders?customerId=${CUSTOMER_ID}&pageSize=2&prevCursor=${PREV_CURSOR}" -o /tmp/smoke_page1_back.json
python3 <<'PY'
import json
p1 = [x["orderCode"] for x in json.load(open("/tmp/smoke_page1.json"))["items"]]
p2 = [x["orderCode"] for x in json.load(open("/tmp/smoke_page2.json"))["items"]]
p1_back = [x["orderCode"] for x in json.load(open("/tmp/smoke_page1_back.json"))["items"]]
assert set(p1).isdisjoint(set(p2)), f"Overlap between page 1 {p1} and page 2 {p2}"
assert p1 == p1_back, f"Backward cursor mismatch: expected {p1}, got {p1_back}"
print("OK: Bidirectional cursor pagination verified (page1 -> nextCursor -> page2 -> prevCursor -> exact page1).")
PY

echo "==> 9. Verifying webhook-service routed callback via squid-proxy & SSRF protection"
MOCK_LOGS=$(docker logs --tail 200 mini-k8s-mock-webhook 2>&1)
if [[ "${MOCK_LOGS}" == *"${ORDER_CODE}"* ]]; then
  echo "OK: mock-webhook received callback for ${ORDER_CODE}."
else
  echo "FAIL: mock-webhook log did not contain ${ORDER_CODE}"
  docker logs --tail 20 mini-k8s-webhook-service
  exit 1
fi

SQUID_LOGS=$(docker logs --tail 200 mini-k8s-squid-proxy 2>&1)
if [[ "${SQUID_LOGS}" == *"mock-webhook:8090/callback"* ]]; then
  echo "OK: squid-proxy logged outbound callback traffic to mock-webhook:8090."
else
  echo "FAIL: squid-proxy logs did not show callback routing"
  docker logs --tail 20 mini-k8s-squid-proxy
  exit 1
fi

SSRF_STATUS=$(curl -sS -o /dev/null -w "%{http_code}" --proxy "http://127.0.0.1:${SQUID_PROXY_PORT:-3128}" "http://169.254.169.254/latest/meta-data/" || true)
if [ "${SSRF_STATUS}" != "403" ]; then
  echo "FAIL: Expected Squid to block Azure IMDS 169.254.169.254 with 403, got ${SSRF_STATUS}"
  exit 1
fi
echo "OK: Squid blocked Azure IMDS SSRF probe (HTTP 403)."

echo "=== ALL PHASE 5 E2E SMOKE CHECKS PASSED (EXPECT_INVOICE=${EXPECT_INVOICE}) ==="
