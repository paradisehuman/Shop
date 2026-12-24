#!/usr/bin/env bash
# Buys twice through the running Docker stack and checks the 5% discount.
# Start the stack first: docker compose up --build -d
set -euo pipefail
cd "$(dirname "$0")/.."

base="http://localhost:${SHOP_PORT:-8080}"
tag="smoke-$(date +%s)-$$"

call() { curl -fsS -m 20 "$@"; }

# The API does not return ids from its POST endpoints, so read them from SQL Server.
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

call -X POST "$base/api/Product?picture=p&title=$tag&description=d&price=100&stock=10"
call -X POST "$base/api/Customer?firstName=$tag"
product=$(query "SELECT Id FROM Products WHERE Title='$tag'")
customer=$(query "SELECT Id FROM Customers WHERE FirstName='$tag'")

buy() {
  call -X POST "$base/api/Basket?customerId=$customer"
  basket=$(query "SELECT Id FROM Baskets WHERE CustomerId='$customer' AND Status='Active'")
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
