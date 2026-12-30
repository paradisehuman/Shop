#!/usr/bin/env bash
# Buys through the running Docker stack and checks sign-in, the admin, prices, price changes, quantities, stock, payments, orders, shipping, returns, errors, emails, products that are back, request limits, simultaneous requests, events and the monitoring.
# It stops RabbitMQ for a moment, and restarts the API meanwhile, to check that the shop goes on and no event is lost.
# It also stops the test payment provider for a moment. No real money moves.
# Start the stack first: docker compose up --build -d
# If you changed the admin's password or the dashboard's token, set ADMIN_PASSWORD or DASHBOARD_TOKEN here too.
# For the stack in infra/, set the prefix of its containers: CONTAINER_PREFIX=shop-tf- ./scripts/smoke-test.sh
set -euo pipefail
cd "$(dirname "$0")/.."

base="http://localhost:${SHOP_PORT:-8080}"
web="http://localhost:${WEB_PORT:-3000}"
dashboard="http://localhost:${DASHBOARD_PORT:-18888}"
mail="http://localhost:${MAIL_PORT:-8025}"
tag="smoke-$(date +%s)-$$"
unknown="11111111-1111-1111-1111-111111111111"
password=$(openssl rand -hex 16)
admin_password="${ADMIN_PASSWORD:-AdminPass@word}"
# Where to send an order, as a part of the JSON for the checkout.
to='"address":{"name":"Sara Miller","street":"12 Lake Road","postalCode":"K1A 0B1","city":"Ottawa","country":"Canada"}'

# Prints the container of a service, for the docker commands below.
container() {
  if [ -n "${CONTAINER_PREFIX:-}" ]; then echo "$CONTAINER_PREFIX$1"; else docker compose ps -aq "$1"; fi
}
api_logs() { docker logs "$(container api)" 2>&1; }

# One cookie file per account. $who is the one who sends the requests, and a visitor has no cookie.
cookies=$(mktemp -d)
trap 'rm -r "$cookies"' EXIT
touch "$cookies/visitor"
who=visitor

call() { curl -fsS -m 20 -b "$cookies/$who" "$@"; }
send() { call -X "$1" -H 'Content-Type: application/json' -d "$3" "$base$2"; }
new_id() { send POST "$1" "$2" | sed -E 's/.*"id":"([^"]+)".*/\1/'; }
status() { curl -s -m 20 -b "$cookies/$who" -o /dev/null -w '%{http_code}' "$@"; }
# Arguments: the customer's name here, path, JSON body. Prints the answer and keeps the cookie.
account() { call -c "$cookies/$1" -X POST -H 'Content-Type: application/json' -d "$3" "$base/api/Account/$2"; }
register() {
  account "$1" register "{\"firstName\":\"$1\",\"email\":\"$1-$tag@example.com\",\"password\":\"$password\"}" |
    sed -E 's/.*"id":"([^"]+)".*/\1/'
}
post_status() { status -X POST -H 'Content-Type: application/json' -d "$2" "$base$1"; }

# Arguments: the customer's name here, a page of the UI. Waits for the email with a link to that page, and prints what the
# link carries as the start of a JSON object.
emailed_link() {
  local link
  for _ in $(seq 30); do
    link=$(curl -s -m 10 "$mail/view/latest.txt?query=to:$1-$tag@example.com" | grep -oE "$web/$2#account=[^&]+&token=[^[:space:]]+" || true)
    if [ -n "$link" ]; then
      link=${link#*#account=}
      printf '{"accountId":"%s","token":"%b"' "${link%%&*}" "$(printf %s "${link#*&token=}" | sed 's/%/\\x/g')"
      return
    fi
    sleep 1
  done
}

# Reads SQL Server directly, to check what is stored and not what the API says about it.
query() {
  docker exec "$(container sqlserver)" bash -c \
    '/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U SA -P "$MSSQL_SA_PASSWORD" -d ShopDb -h -1 -W -Q "SET NOCOUNT ON; $1"' \
    _ "$1" | tr -d '\r\n '
}

graphql_product_stock() {
  local body="{\"query\":\"{ product(id: \\\"$1\\\") { stock } }\"}"
  send POST /graphql "$body" | sed -E 's/.*"stock":([0-9]+).*/\1/'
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

# Argument: a basket, and optionally the total that the customer expects. Prints the address of the payment page.
start_paying() {
  send POST /checkout "{\"basketId\":\"$1\",${2:+\"expectedTotal\":$2,}$to}" | sed -E 's/.*"paymentUrl":"([^"]+)".*/\1/'
}
# Clicks "Pay" on that page. It has no sign-in and gets none of the shop's cookies.
click_pay() { curl -fsS -m 20 -o /dev/null -d action=pay "$1"; }
# Goes to the payment page, pays, and comes back to the shop.
pay() {
  local url; url=$(start_paying "$1")
  click_pay "$url"
  send POST "/api/Payment/${url##*/}/check" '' | grep -F '"completed"' >/dev/null
}
paid_orders() { query "SELECT COUNT(*) FROM Orders o JOIN Payments p ON o.PaymentId=p.Id WHERE p.BasketId='$1' AND p.Status='Completed'"; }

buy() {
  basket=$(new_id /api/Basket '')
  send PUT /api/Basket "{\"basketId\":\"$basket\",\"productId\":\"$product\",\"quantity\":1}"
  pay "$basket"
  total=$(call "$base/api/Basket/get-basket-total-price?basketId=$basket")
}

# Arguments: name, path, JSON body, expected status.
# Passing the body as its own argument matters: bash 3.2 on macOS splits JSON inside "$(...)".
expect_post_status() { expect "$1" "$(post_status "$2" "$3")" "$4"; }

# Arguments: name, basket, seconds to wait.
# The consumer logs this line, so it proves the event went through RabbitMQ and back.
expect_event() {
  local line="Basket $2 for customer $customer has been completed"
  for _ in $(seq "$3"); do
    # No grep -q: closing the pipe early would fail the command under pipefail.
    if api_logs | grep -F "$line" >/dev/null; then
      echo "ok: $1"
      return
    fi
    sleep 1
  done
  echo "FAILED: $1" >&2
  exit 1
}

# Argument: an address that answers once its service is ready.
wait_for() {
  for _ in $(seq 60); do
    curl -fs -m 5 -o /dev/null "$1" && return
    sleep 1
  done
}

wait_for "$base/health"
wait_for "$web/" # it starts after the API, and Docker doesn't wait until it answers
expect "status of the health check" "$(status "$base/health")" 200
call -o /dev/null "$base/swagger/v1/swagger.json"
expect "status for a page of the UI" "$(status "$web/basket")" 200
expect "status for the API through the UI" "$(status "$web/backend/graphql?sdl")" 200

account admin login "{\"email\":\"admin@example.com\",\"password\":\"$admin_password\"}"
discounts="$base/api/Basket/get-all-discounted-prices"
new_product='{"picture":"p","title":"t","description":"d","price":1,"stock":1}'
expect_post_status "status for adding a product without a sign-in" /api/Product "$new_product" 401
expect "status for the discount total without a sign-in" "$(status "$discounts")" 401
who=admin
expect "status for the discount total as the admin" "$(status "$discounts")" 200
product=$(new_id /api/Product "{\"picture\":\"p\",\"title\":\"$tag\",\"description\":\"d\",\"price\":100,\"stock\":10}")
who=visitor
expect_post_status "status for a basket without a sign-in" /api/Basket '' 401
expect "status for orders without a sign-in" "$(status "$base/api/Order")" 401

customer=$(register shopper)
who=shopper
expect_post_status "status for adding a product as a customer" /api/Product "$new_product" 403
expect "status for the discount total as a customer" "$(status "$discounts")" 403

buy; expect "first purchase total" "$total" 100
buy; expect "second purchase total (5% off)" "$total" 95
expect "remaining stock" "$(query "SELECT Stock FROM Products WHERE Id='$product'")" 8
expect "stock shown by GraphQL" "$(graphql_product_stock "$product")" 8
expect "saved orders" "$(call "$base/api/Order" | grep -o '"totalPrice"' | wc -l | tr -d ' ')" 2

order=$(call "$base/api/Order" | sed -E 's/^\[\{"id":"([^"]+)".*/\1/')
expect "status for the customer's own order" "$(status "$base/api/Order/$order")" 200
racer=$(register racer)
who=racer
expect "status for someone else's order" "$(status "$base/api/Order/$order")" 404
expect_post_status "status for buying someone else's basket" /checkout "{\"basketId\":\"$basket\",$to}" 404

account phone login "{\"email\":\"shopper-$tag@example.com\",\"password\":\"$password\"}"
who=phone
expect "status for the order after signing in on another device" "$(status "$base/api/Order/$order")" 200
expect_post_status "status for a wrong password" /api/Account/login "{\"email\":\"shopper-$tag@example.com\",\"password\":\"wrong\"}" 400
who=shopper

# With the links from the emails that really arrive.
expect_post_status "status for confirming an email" /api/Account/confirm-email "$(emailed_link shopper confirm-email)}" 200
expect "customers with a confirmed email" "$(query "SELECT COUNT(*) FROM AspNetUsers WHERE EmailConfirmed=1 AND CustomerId='$customer'")" 1
register forgetful >/dev/null
emailed_link forgetful confirm-email >/dev/null # the newest email is the one for the password after this
forgetful="{\"email\":\"forgetful-$tag@example.com\""
expect_post_status "status for forgetting a password" /api/Account/forgot-password "$forgetful}" 200
link=$(emailed_link forgetful reset-password)
expect_post_status "status for choosing a new password" /api/Account/reset-password "$link,\"password\":\"new-$password\"}" 200
expect_post_status "status for using the link again" /api/Account/reset-password "$link,\"password\":\"again-$password\"}" 400
expect_post_status "status for the old password" /api/Account/login "$forgetful,\"password\":\"$password\"}" 400
expect_post_status "status for the new password" /api/Account/login "$forgetful,\"password\":\"new-$password\"}" 200

expect_post_status "status for unknown basket" /checkout "{\"basketId\":\"$unknown\",$to}" 404
expect "status for unknown order" "$(status "$base/api/Order/$unknown")" 404
expect_post_status "status for a checkout without an address" /checkout "{\"basketId\":\"$basket\"}" 400
expect_post_status "status for buying a basket twice" /checkout "{\"basketId\":\"$basket\",$to}" 400
who=admin
expect_post_status "status for negative price" /api/Product '{"picture":"p","title":"t","description":"d","price":-1,"stock":1}' 400
expect_post_status "status for missing price" /api/Product '{"picture":"p","title":"t","description":"d","stock":1}' 400
who=shopper
expect_event "event was consumed" "$basket" 15

# A reserved item keeps its price and can be bought after the product goes off sale. Only taking more of it is refused then.
who=admin
changed=$(new_id /api/Product "{\"picture\":\"p\",\"title\":\"changed-$tag\",\"description\":\"d\",\"price\":10,\"stock\":1}")
send POST "/api/Product/$changed/change-stock" '{"change":4}'
who=racer
held=$(new_id /api/Basket '')
send PUT /api/Basket "{\"basketId\":\"$held\",\"productId\":\"$changed\",\"quantity\":3}"
who=admin
send PUT "/api/Product/$changed" "{\"picture\":\"p\",\"title\":\"changed-$tag\",\"description\":\"d\",\"price\":15}"
send PUT "/api/Product/$changed/on-sale" '{"isOnSale":false}'
who=racer
quantity_status() { status -X PUT -H 'Content-Type: application/json' -d "{\"quantity\":$1}" "$base/api/Basket/$held/items/$changed"; }
expect "status for taking more of an item that went off sale" "$(quantity_status 4)" 400
expect "status for taking fewer of it" "$(quantity_status 2)" 200
expect "stock after taking fewer" "$(query "SELECT Stock FROM Products WHERE Id='$changed'")" 3
held_total() { call "$base/api/Basket/get-basket-total-price?basketId=$held"; }
expect "total of a reserved item after a price change" "$(held_total)" 20
expect_post_status "status for a checkout with another total" /checkout "{\"basketId\":\"$held\",\"expectedTotal\":30,$to}" 400
url=$(start_paying "$held" 20) # a reserved item can be bought although it went off sale
expect "status for changing a basket while paying for it" "$(quantity_status 1)" 400
expect "orders before the payment" "$(paid_orders "$held")" 0
click_pay "$url"
# This customer never comes back to the shop, so only the provider's message can create the order.
for _ in $(seq 30); do
  [ "$(paid_orders "$held")" = 1 ] && break
  sleep 1
done
expect "orders after the message about the payment" "$(paid_orders "$held")" 1
expect "stock after restocking and that purchase" "$(query "SELECT Stock FROM Products WHERE Id='$changed'")" 3

# Sends the same kind of request for every basket at once and counts how many succeed.
count_parallel_successes() {
  local dir; dir=$(mktemp -d)
  local method=$1 path=$2 i=0 body
  shift 2
  for body in "$@"; do
    i=$((i + 1))
    status -X "$method" -H 'Content-Type: application/json' -d "$body" "$base$path" >"$dir/$i" &
  done
  wait
  cat "$dir"/* | grep -o 200 | wc -l | tr -d ' '
  rm -r "$dir"
}

who=admin
last=$(new_id /api/Product "{\"picture\":\"p\",\"title\":\"last-$tag\",\"description\":\"d\",\"price\":100,\"stock\":1}")
who=racer
adds=()
for _ in $(seq 15); do
  basket=$(new_id /api/Basket '')
  adds+=("{\"basketId\":\"$basket\",\"productId\":\"$last\",\"quantity\":1}")
done
winners=$(count_parallel_successes PUT /api/Basket "${adds[@]}")
expect "baskets that got the last item, of 15 at once" "$winners" 1
expect "stock of the last item" "$(query "SELECT Stock FROM Products WHERE Id='$last'")" 0

basket=$(query "SELECT BasketId FROM BasketItem WHERE ProductId='$last'")
checkouts=()
for _ in $(seq 15); do checkouts+=("{\"basketId\":\"$basket\",$to}"); done
count_parallel_successes POST /checkout "${checkouts[@]}" >/dev/null # several can succeed, all with the same payment
expect "payments from 15 checkouts of one basket at once" "$(query "SELECT COUNT(*) FROM Payments WHERE BasketId='$basket'")" 1
url=$(start_paying "$basket")
click_pay "$url"
checks=()
for _ in $(seq 15); do checks+=(''); done
count_parallel_successes POST "/api/Payment/${url##*/}/check" "${checks[@]}" >/dev/null
expect "orders from those checkouts" "$(query "SELECT COUNT(*) FROM OrderItem i WHERE i.ProductId='$last'")" 1

# Without the payment provider, nothing can be bought, and the basket stays as it was.
trap 'rm -r "$cookies"; docker start "$(container rabbitmq)" "$(container payments)" >/dev/null 2>&1' EXIT
basket=$(new_id /api/Basket '')
send PUT /api/Basket "{\"basketId\":\"$basket\",\"productId\":\"$product\",\"quantity\":1}"
docker stop "$(container payments)" >/dev/null
expect_post_status "status for a checkout without the payment provider" /checkout "{\"basketId\":\"$basket\",$to}" 503
expect "status of the health check then" "$(status "$base/health")" 200
expect "status for changing the basket after that" "$(status -X PUT -H 'Content-Type: application/json' -d '{"quantity":2}' "$base/api/Basket/$basket/items/$product")" 200
docker start "$(container payments)" >/dev/null
for _ in $(seq 30); do
  call "$base/health" | grep -F '"payment":"Healthy"' >/dev/null && break
  sleep 1
done
pay "$basket"
expect "orders after the payment provider came back" "$(paid_orders "$basket")" 1

who=shopper
remind() { status -X PUT "$base/api/Product/$last/reminder"; }
expect "status for asking for an email about a sold-out product" "$(remind)" 200
docker stop "$(container rabbitmq)" >/dev/null
who=admin
send POST "/api/Product/$last/change-stock" '{"change":1}'
who=shopper
expect "status for asking when it is back" "$(remind)" 400
buy; expect "purchase total while RabbitMQ is down" "$total" 95
earlier=$basket
docker restart "$(container api)" >/dev/null
wait_for "$base/health"
buy; expect "purchase total after the API started without RabbitMQ" "$total" 95
# Copy the waiting events, so each one is really delivered twice.
query "INSERT INTO OutboxMessages (Type, Payload, OccurredOn) SELECT Type, Payload, OccurredOn FROM OutboxMessages"
docker start "$(container rabbitmq)" >/dev/null
expect_event "event was consumed after RabbitMQ came back" "$basket" 90
expect_event "event from before the restart was consumed too" "$earlier" 30

for _ in $(seq 30); do
  [ "$(query "SELECT COUNT(*) FROM OutboxMessages")" = 0 ] && break
  sleep 1
done
sleep 3 # let the consumers finish
handled=$(api_logs | grep -cF "Basket $basket for customer $customer has been completed")
expect "times the event was handled after arriving twice" "$handled" 1

# The customer confirmed their email before this purchase. The page with the orders shows the same short number.
find_newest_order() {
  order=$(query "SELECT TOP 1 LOWER(CONVERT(varchar(36), Id)) FROM Orders WHERE CustomerId='$customer' ORDER BY CreatedAt DESC")
  order_email="query=to:shopper-$tag@example.com%20subject:${order%%-*}"
}
find_newest_order
# Arguments: a search, and how many emails to wait for. Prints how many there are.
count_emails() {
  local emails=0
  for _ in $(seq 30); do
    emails=$(curl -s -m 10 "$mail/api/v1/search?$1" | grep -oE '"messages_count":[0-9]+' | cut -d: -f2 || true)
    [ "${emails:-0}" -ge "$2" ] && break
    sleep 1
  done
  echo "$emails"
}
order_emails() { count_emails "$order_email" "$1"; }
expect "emails about an order whose event arrived twice" "$(order_emails 1)" 1
expect "total in that email" "$(curl -s -m 10 "$mail/view/latest.txt?$order_email" | sed -nE 's/.*Total: .([0-9.]+).*/\1/p')" 95
expect "emails about a product that is back, whose event arrived twice" "$(count_emails "query=to:shopper-$tag@example.com%20subject:wanted" 1)" 1

expect_post_status "status for shipping an order as a customer" "/api/Order/$order/ship" '' 403
who=admin
send POST /graphql '{"query":"{ ordersToShip { nodes { address { street } } } }"}' | grep -F '12 Lake Road' >/dev/null
expect_post_status "status for shipping an order as the admin" "/api/Order/$order/ship" '' 200
expect_post_status "status for shipping it again" "/api/Order/$order/ship" '' 400
who=shopper
expect "emails after the order was shipped" "$(order_emails 2)" 2
expect_post_status "status for cancelling a shipped order" "/api/Order/$order/cancel" '' 400

# Arguments: how many. Prints the JSON for returning that many of the product.
items() { echo "[{\"productId\":\"$product\",\"quantity\":$1}]"; }
one="{\"items\":$(items 1)}"
two="{\"items\":$(items 2)}"
sellable="{\"sellable\":$(items 1)}"
who=racer
expect_post_status "status for returning someone else's order" "/api/Order/$order/returns" "$one" 404
who=shopper
expect_post_status "status for returning more than was bought" "/api/Order/$order/returns" "$two" 400
return=$(new_id "/api/Order/$order/returns" "$one")
expect "emails after a return was registered" "$(order_emails 3)" 3
expect_post_status "status for receiving a return as a customer" "/api/Order/$order/returns/$return/arrive" "$sellable" 403
stock=$(query "SELECT Stock FROM Products WHERE Id='$product'")
who=admin
expect_post_status "status for receiving a return as the admin" "/api/Order/$order/returns/$return/arrive" "$sellable" 200
expect_post_status "status for receiving it again" "/api/Order/$order/returns/$return/arrive" "$sellable" 400
who=shopper
expect "stock after a return" "$(query "SELECT Stock FROM Products WHERE Id='$product'")" "$((stock + 1))"
for _ in $(seq 30); do
  refunded=$(query "SELECT Amount FROM OrderReturns WHERE Id='$return' AND Status='Refunded'")
  [ -n "$refunded" ] && break
  sleep 1
done
expect "money that a return gave" "$refunded" 95
expect "emails after the return has arrived" "$(order_emails 4)" 4
expect "waiting discounts after returning an order that used one" "$(query "SELECT COUNT(*) FROM Discounts WHERE CustomerId='$customer' AND Status='Active'")" 1

stock=$(query "SELECT Stock FROM Products WHERE Id='$product'")
buy; expect "purchase total of an order to cancel" "$total" 95
find_newest_order
expect "emails about that order" "$(order_emails 1)" 1
who=racer
expect_post_status "status for cancelling someone else's order" "/api/Order/$order/cancel" '' 404
who=shopper
expect_post_status "status for cancelling an order" "/api/Order/$order/cancel" '' 200
expect_post_status "status for cancelling it again" "/api/Order/$order/cancel" '' 400
expect "stock after cancelling" "$(query "SELECT Stock FROM Products WHERE Id='$product'")" "$stock"
expect "waiting discounts after cancelling an order that used one" "$(query "SELECT COUNT(*) FROM Discounts WHERE CustomerId='$customer' AND Status='Active'")" 1
expect "emails after the order was cancelled" "$(order_emails 2)" 2
expect "amount in that email" "$(curl -s -m 10 "$mail/view/latest.txt?$order_email" | sed -nE 's/.*You paid .([0-9.]+[0-9]).*/\1/p')" 95
for _ in $(seq 30); do
  refunded=$(query "SELECT COUNT(*) FROM Orders o JOIN Payments p ON o.PaymentId=p.Id WHERE o.Id='$order' AND p.Status='Returned'")
  [ "$refunded" = 1 ] && break
  sleep 1
done
expect "refunds of the cancelled order" "$refunded" 1

# From a made-up address, like the ones that nginx passes on, so that nobody else is refused afterwards.
who=visitor
address="203.0.113.$((RANDOM % 254 + 1))"
for _ in $(seq 21); do
  last_status=$(status -X POST -H "X-Forwarded-For: $address" -H 'Content-Type: application/json' -d '{"email":"nobody@example.com","password":"wrong"}' "$base/api/Account/login")
done
expect "status for the 21st sign-in from one address in a minute" "$last_status" 429

# The API reports every few seconds.
call -o /dev/null -X POST -H 'Content-Type: application/json' -d '{"query":"query SmokeTest { products { nodes { id } } }"}' "$web/backend/graphql"
for _ in $(seq 20); do
  spans=$(curl -s -m 10 -H "x-api-key: ${DASHBOARD_TOKEN:-local-dashboard}" "$dashboard/api/telemetry/spans" | grep -cF 'POST /graphql SmokeTest' || true)
  [ "$spans" = 1 ] && break
  sleep 1
done
expect "the dashboard shows a request" "$spans" 1
