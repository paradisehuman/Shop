#!/usr/bin/env bash
# Buys through the running Docker stack and checks prices, stock, orders, errors and events.
# It stops RabbitMQ for a moment to check that no event is lost.
# Start the stack first: docker compose up --build -d
set -euo pipefail
cd "$(dirname "$0")/.."

base="http://localhost:${SHOP_PORT:-8080}"
tag="smoke-$(date +%s)-$$"
unknown="11111111-1111-1111-1111-111111111111"

call() { curl -fsS -m 20 "$@"; }
send() { call -X "$1" -H 'Content-Type: application/json' -d "$3" "$base$2"; }
new_id() { send POST "$1" "$2" | sed -E 's/.*"id":"([^"]+)".*/\1/'; }
status() { curl -s -m 20 -o /dev/null -w '%{http_code}' "$@"; }
post_status() { status -X POST -H 'Content-Type: application/json' -d "$2" "$base$1"; }

# There is no read endpoint for stock, so check it in SQL Server.
query() {
  docker compose exec -T sqlserver bash -c \
    '/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U SA -P "$MSSQL_SA_PASSWORD" -d ShopDb -h -1 -W -Q "SET NOCOUNT ON; $1"' \
    _ "$1" | tr -d '\r\n '
}

expect() {
  [ $# -eq 3 ] || { echo "FAILED: expect needs 3 arguments, got $#" >&2; exit 1; }
  if awk -v a="$2" -v b="$3" 'BEGIN { exit !(a != "" && a + 0 == b + 0) }'; then
    echo "ok: $1 = $2"
  else
    echo "FAILED: $1 was '$2', expected $3" >&2
    exit 1
  fi
}

buy() {
  basket=$(new_id /api/Basket "{\"customerId\":\"$customer\"}")
  send PUT /api/Basket "{\"basketId\":\"$basket\",\"productId\":\"$product\",\"quantity\":1}"
  send POST /checkout "{\"basketId\":\"$basket\",\"customerId\":\"$customer\"}" >/dev/null
  total=$(call "$base/api/Basket/get-basket-total-price?basketId=$basket")
}

# Arguments: name, path, JSON body, expected status.
# Passing the body as its own argument matters: bash 3.2 on macOS splits JSON inside "$(...)".
expect_post_status() { expect "$1" "$(post_status "$2" "$3")" "$4"; }

# The consumer logs this line, so it proves the event went through RabbitMQ and back.
expect_event() {
  local line="Basket $basket for customer $customer has been completed"
  for _ in $(seq "$2"); do
    # No grep -q: closing the pipe early would fail the command under pipefail.
    if docker compose logs api | grep -F "$line" >/dev/null; then
      echo "ok: $1"
      return
    fi
    sleep 1
  done
  echo "FAILED: $1" >&2
  exit 1
}

for _ in $(seq 60); do
  curl -fs -m 2 -o /dev/null "$base/swagger/index.html" && break
  sleep 1
done
call -o /dev/null "$base/swagger/v1/swagger.json"

product=$(new_id /api/Product "{\"picture\":\"p\",\"title\":\"$tag\",\"description\":\"d\",\"price\":100,\"stock\":10}")
customer=$(new_id /api/Customer "{\"firstName\":\"$tag\"}")

buy; expect "first purchase total" "$total" 100
buy; expect "second purchase total (5% off)" "$total" 95
expect "remaining stock" "$(query "SELECT Stock FROM Products WHERE Id='$product'")" 8
expect "saved orders" "$(call "$base/api/Order?customerId=$customer" | grep -o '"totalPrice"' | wc -l | tr -d ' ')" 2

expect_post_status "status for unknown basket" /checkout "{\"basketId\":\"$unknown\",\"customerId\":\"$customer\"}" 404
expect "status for unknown order" "$(status "$base/api/Order/$unknown")" 404
expect_post_status "status for basket of unknown customer" /api/Basket "{\"customerId\":\"$unknown\"}" 404
expect_post_status "status for buying a basket twice" /checkout "{\"basketId\":\"$basket\",\"customerId\":\"$customer\"}" 400
expect_post_status "status for negative price" /api/Product '{"picture":"p","title":"t","description":"d","price":-1,"stock":1}' 400
expect_post_status "status for missing price" /api/Product '{"picture":"p","title":"t","description":"d","stock":1}' 400
expect_event "event was consumed" 15

trap 'docker compose start rabbitmq >/dev/null 2>&1' EXIT
docker compose stop rabbitmq >/dev/null 2>&1
buy; expect "purchase total while RabbitMQ is down" "$total" 95
docker compose start rabbitmq >/dev/null 2>&1
expect_event "event was consumed after RabbitMQ came back" 90
