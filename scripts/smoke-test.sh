#!/usr/bin/env bash
# Buys twice through the running Docker stack and checks the 5% discount.
# Start the stack first: docker compose up --build -d
set -euo pipefail
cd "$(dirname "$0")/.."

base="http://localhost:${SHOP_PORT:-8080}"
tag="smoke-$(date +%s)-$$"

call() { curl -fsS -m 20 "$@"; }

new_id() { call -X POST "$1" | sed -E 's/.*"id":"([^"]+)".*/\1/'; }

# There is no read endpoint for stock, so check it in SQL Server.
query() {
  docker compose exec -T sqlserver bash -c \
    '/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U SA -P "$MSSQL_SA_PASSWORD" -d ShopDb -h -1 -W -Q "SET NOCOUNT ON; $1"' \
    _ "$1" | tr -d '\r\n '
}

for _ in $(seq 60); do
  curl -fs -m 2 -o /dev/null "$base/swagger/index.html" && break
  sleep 1
done
call -o /dev/null "$base/swagger/v1/swagger.json"

product=$(new_id "$base/api/Product?picture=p&title=$tag&description=d&price=100&stock=10")
customer=$(new_id "$base/api/Customer?firstName=$tag")

buy() {
  basket=$(new_id "$base/api/Basket?customerId=$customer")
  call -X PUT "$base/api/Basket?basketId=$basket&productId=$product&quantity=1"
  call -o /dev/null -X POST "$base/checkout?basketId=$basket&customerId=$customer"
  total=$(call "$base/api/Basket/get-basket-total-price?basketId=$basket")
}

expect() {
  if awk -v a="$2" -v b="$3" 'BEGIN { exit !(a != "" && a + 0 == b + 0) }'; then
    echo "ok: $1 = $2"
  else
    echo "FAILED: $1 was '$2', expected $3" >&2
    exit 1
  fi
}

buy; expect "first purchase total" "$total" 100
buy; expect "second purchase total (5% off)" "$total" 95
expect "remaining stock" "$(query "SELECT Stock FROM Products WHERE Id='$product'")" 8
expect "saved orders" "$(call "$base/api/Order?customerId=$customer" | grep -o '"totalPrice"' | wc -l | tr -d ' ')" 2

status() { curl -s -m 20 -o /dev/null -w '%{http_code}' "$@"; }
unknown="11111111-1111-1111-1111-111111111111"
expect "status for unknown basket" "$(status -X POST "$base/checkout?basketId=$unknown&customerId=$customer")" 404
expect "status for unknown order" "$(status "$base/api/Order/$unknown")" 404
expect "status for basket of unknown customer" "$(status -X POST "$base/api/Basket?customerId=$unknown")" 404
expect "status for buying a basket twice" "$(status -X POST "$base/checkout?basketId=$basket&customerId=$customer")" 400
expect "status for negative price" "$(status -X POST "$base/api/Product?picture=p&title=t&description=d&price=-1&stock=1")" 400

# The consumer logs this line, so it proves the event went through RabbitMQ and back.
event="Basket $basket for customer $customer has been completed"
for _ in $(seq 15); do
  # No grep -q: closing the pipe early would fail the command under pipefail.
  if docker compose logs api | grep -F "$event" >/dev/null; then
    echo "ok: basket completed event was consumed"
    exit 0
  fi
  sleep 1
done
echo "FAILED: basket completed event was not consumed" >&2
exit 1
