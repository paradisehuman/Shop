# Payment

Direction approved on 2026-12-29: orders created after payment, our own fake provider, and the rules under "What customers can rely on". The full design was approved the same day. Lines marked **(my call)** were not part of the direction, but were approved with it. Lines marked **(added with the plan)** came after that.

## Why

Checkout gives goods away and says that it is a demo. Payment is the largest part of a real shop that is missing. It is also the first time that the shop depends on another system that can be slow, down, or right when the shop is wrong. This is a project to learn from and to show, so nobody should need an account to run it, and no real money may move.

**It has worked if** someone can start the stack, pay, close the browser at any moment, and always end up with either an order or their money.

**It has failed if** someone can pay and get neither, pay twice for one basket, or if a real card number can be typed anywhere.

## What customers see

```text
Checkout            Test payment page            Back in the shop

[address]           This is a test.              Paid        → Orders, "Purchase complete."
You pay $95.00      No real money moves.         Not paid    → Checkout, "Nothing was bought."
[ Pay $95.00 ]  →   Shop            $95.00   →   Not sure yet → "We're checking your payment…"
                    [ Pay ]  [ Decline ]         Money back  → "Your order couldn't be created.
                    Back to the shop                            Your $95.00 is on its way back."
```

- **Decline** says that the payment was declined and stays on the page, so the customer can try again there.
- **Back to the shop** ends the payment. The checkout form still has the address, also for a first purchase. **(my call)**
- **An open payment** shows on the basket page: "You're paying for this basket", with "Continue paying" and "Stop paying". The basket can't be changed until then. **(my call)**
- **Orders** bought with a payment say "Paid" next to "Preparing" or "Shipped". A cancelled one says "Refund on its way" and then "Refunded $95.00". The email about an order says that it is paid.

## What customers can rely on

1. **Declined or going back:** nothing is bought. The basket and the discount stay.
2. **Browser closed after paying:** the order is still created, because the provider tells the shop directly.
3. **Time limit:** the payment page works for 15 minutes. The basket keeps its stock and prices until the shop knows from the provider how the payment ended. If the provider doesn't answer, the shop keeps the items and asks again.
4. **Paid, but the order can't be created:** the money goes back automatically. The customer sees why when they come back, and also on the Orders page, for someone who closed the browser. They get an email too if their address is confirmed.
5. **Paid twice, or told twice:** one payment, one order.
6. **Cancelling an order** refunds the full amount. If the provider is down, the shop keeps trying.
7. **Provider down at checkout:** the shop says so. Nothing is bought, and the basket can be changed again.
8. **Orders from before** were never paid. They say nothing about payment, and cancelling them refunds nothing.

## How it works

### The payment

A `Payment` belongs to a customer and a basket. It holds the amount, the address for the order, when it ends, and later the order.

| Status | Meaning | Next |
| --- | --- | --- |
| `Open` | The customer may be paying | `Completed`, `NotPaid` or `Returning` |
| `NotPaid` | Left, stopped, out of time, or the provider had no page | `Returning`, if the provider reports it as paid after all **(added with the plan)** |
| `Completed` | Paid, and the order exists | `Returning`, when the order is cancelled |
| `Returning` | The money has to go back | `Returned` |
| `Returned` | The provider has confirmed that | – |

### Starting

1. `POST /checkout` checks everything it checks today, takes the stock again if it was released, locks the basket and saves an open payment. That is one save.
2. The shop then asks the provider for a payment page, and answers with its address. The browser goes there.
3. If the provider doesn't answer for a new payment, it becomes `NotPaid`, the basket is unlocked, and the answer is `503`: "Payment is not available right now. Nothing was bought."

- The payment's own ID goes to the provider, and asking twice with it gives the same page. So checking out again with a locked basket continues the same payment, with the address that was sent last. If the provider doesn't answer then, the payment stays open, because the customer may be paying in another tab. **(added with the plan)**
- A customer has at most one open payment, and can't check out another basket meanwhile. The database enforces it. **(my call)**
- A total of $0.00 needs no payment. The order is created at once, as today. **(my call)**

### Finishing

Three things can finish a payment: the provider's message, the customer coming back, and a background job for payments whose time is over. All three do the same: ask the provider for the state, and act on that answer.

- **The provider's message is only a hint.** It carries the payment's ID, and the shop believes only what it then reads from the provider. So a made-up message can't create an order.
- **Paid:** one save creates the order at the amount that was paid, completes the basket, settles the discount and completes the payment. If two of the three arrive together, `RowVersion` lets one win, and the other finds the work done.
- **Closed without paying:** one save ends the payment and unlocks the basket. Its 30 minutes count from the checkout, not from now, or someone could hold stock for ever.
- **Paid, but a rule refuses the order**, such as an amount that doesn't match: the payment becomes `Returning`. An ordinary failure, such as a database that is down, is tried again and never sends money back.
- **The provider doesn't know the payment:** the shop stopped between saving it and asking for the page, so there is no page to pay on. It counts as closed once its time is over. Until then, "Continue paying" asks for the page again, and "Stop paying" ends it at once. **(added with the plan)**
- **"Stop paying"** asks the provider to close the page. The provider decides: if the customer has just paid, the order is created.

### Discounts

- Starting a payment doesn't use the discount up. The amount includes it, and it is used when the order is created.
- While paying, a customer could cancel the earlier order that gave them this discount. Cancelling then takes the discount back as it does today. The open payment keeps its price, and its order gives no new discount. This ends exactly like buying first and cancelling afterwards. **(my call)**

### Sending money back

- Cancelling an order and marking its payment as `Returning` is one save. Nothing calls the provider during that request.
- Orders that were paid and cancelled between the two pull requests get their money back with the upgrade. **(added with the refunds)**
- A background job asks the provider to refund, and waits longer after each failure, like the emails. It never gives up. The provider refunds a payment only once, however often it is asked.

### The fake provider

A small ASP.NET Core app in its own container, in the folder `fake-payments`. It shares no code with the shop.

| Request | What it does |
| --- | --- |
| `POST /payments` | Creates a payment and returns the address of its page. The same ID gives the same payment |
| `GET /payments/{id}` | `open`, `paid` or `closed`, the amount, and whether it is refunded |
| `POST /payments/{id}/close` | Closes it, unless it is paid, and returns the state |
| `POST /payments/{id}/refund` | Gives the full amount back, once |
| `GET /pay/{id}` | The page for the customer |

- The first four need a key that only the shop knows. The local default is in `compose.yaml`, like the other passwords.
- It learns no name, address or email: only the ID, the amount, the time limit and where to send the customer and the message.
- After a payment it sends the message to the shop, and repeats it for a few minutes if the shop doesn't answer.
- It has no card fields, and says on every page that it is a test.
- It keeps its data in a volume, so that payments can still be refunded after a restart. **(my call)**

In the shop, an interface in `Domain/Contracts` hides the provider. Replacing it with a real one means writing one class and its settings.

## Changes to the API

- `POST /checkout` returns `{ "paymentUrl": "..." }`, or `null` for a free order. It no longer creates the order itself, so **every client of the API has to change**.
- New for customers: `POST /api/Payment/{id}/check` and `POST /api/Payment/{id}/stop`. Someone else's payment returns `404`.
- New for the provider: `POST /api/Payment/{id}/notify`, without a sign-in.
- GraphQL: `payment(id)`, the customer's open payment, the payment of an order, and payments from the last 30 days whose money went back without an order. **(added with the plan)**

## Other effects

- **Baskets** get the status `Paying`. It counts as open when looking for the customer's basket, or they would silently get a second one. Releasing and deleting old baskets must leave it alone.
- **Personal data:** the address is on the payment only until the order has its own copy. Payments that were not paid are deleted after a day. It gets into no event, log or trace.
- **Health:** an unreachable provider is `Degraded`, and so is money that has waited more than five minutes to go back. It is never `503`, because restarting the shop would not help.
- **Coming back from another site:** the sign-in cookie is not sent with that first request, because it is `SameSite=Strict`. The page itself needs no sign-in, and its own requests then send the cookie. Someone who was signed out signs in and lands on the same page.
- **Limits:** the provider's message counts towards the ordinary limit for its address.
- **Both stacks** get the new container, with its page on port 8090 (`PAYMENT_PORT`).
- **The checkout page** no longer says that no payment is taken.

## Two pull requests

1. **Paying:** the provider, starting and finishing, and money back when an order can't be created.
2. **Refunds:** cancelling a paid order sends the money back, with what the pages and emails say about it.

Between the two, cancelling a paid order doesn't refund it. The README says so until the second one is merged.

## Checks that matter most

- Paying, then closing the browser, with the shop stopped, and with the provider stopped at every step
- The message, the return and the background job at the same moment: one order
- Stopping and paying at the same moment: an order, or no payment, and never both or neither
- Every sequence in `CancellingTests`, also with a payment open while an earlier order is cancelled
- A database from `main` with baskets and orders in it, upgraded
- The smoke test pays like a customer, on both stacks

## Not included

Real money or cards, partial refunds, returns after shipping, saved payment methods, more than one currency, receipts, and a page where the admin sees payments.

## Approaches

When the order is created:

- **After payment (chosen):** every new order is a paid one, so shipping, emails and totals stay as they are. The basket has to be locked meanwhile.
- **Before payment, as "waiting for payment":** common in real shops, but unpaid orders hold stock, need cleaning up, and have to be left out of lists, emails and totals.

The provider:

- **Our own fake (chosen):** no account, works offline, and can be stopped or made slow in tests. It proves nothing about how a real provider behaves.
- **A ready-made fake:** `stripe-mock` keeps no state between requests. `localstripe` does, but a payment page could not be confirmed.
- **Stripe's test mode:** the most realistic, but everyone who runs the project would need an account.

## Left to the builder

Names of classes and settings, how the fake provider stores its data, how long to wait between tries, and the layout of the new pages within the existing styles.
