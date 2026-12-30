# Returns

Approved on 2026-12-30. **(my call)** marks what was added while writing this, and approved with it.

## Why

An order is final once it is shipped. A customer who doesn't want an item any more can do nothing, and the shop can only give back a full payment. Returns are also the best test of the domain so far: they connect orders, stock, payments and discounts, and each has a rule that must hold.

## Design

### For the customer

```
Order 3f2a91bc     Shipped 28 Dec · Paid
2 × Mug    $40.00
1 × Lamp   $60.00
Discount   -$5.00
Total      $95.00
Return: 1 × Mug, $19.00 back when it arrives   [Withdraw]
[Return items]
```

- **Asking:** a shipped order can be returned for 30 days after shipping. The customer chooses items and quantities. The parcel may arrive later than that.
- **Several returns:** an order can have more than one, but never for more than was bought.
- **Withdrawing:** possible until the parcel has arrived. The items can then be returned again, within the 30 days.
- **Where to send it:** the page and the email show the shop's address, which is a new setting with an example value. **(my call: without it, nobody knows where to send the parcel)**
- **Progress:** each return says "$19.00 back when it arrives", "Refund on its way", "Refunded $19.00", "Withdrawn" or "Closed by the shop".
- **Emails:** one when a return is registered and one when it has arrived, with the amount. Only to confirmed addresses.

### For the admin

- A new page lists the expected returns, the oldest first, with the order number and the items. It shows no address, because nothing has to be sent. **(my call)**
- **Arrived:** the admin says how many of each item can be sold again. All of them is the default. Only those go back into stock. The customer gets the money for all of them. The page asks first, because this can't be undone.
- **Close:** for a parcel that never comes. No money moves.
- A return arrives as a whole. If something is missing, the admin closes it, and the customer registers what was really sent. **(my call)** Closing gives at least 14 more days for that, because the 30 days can be over by then. **(added after the review, and approved)**

## Rules

1. **Amount:** customers get back what they paid. A $20 mug bought with 5% off gives $19.
2. **Rounding:** a refund is the paid share of everything that has arrived so far, rounded to cents, minus what earlier returns gave. So the refunds for a whole order add up to exactly what was paid. The amount shown before the arrival can change by a cent if another return arrives first.
3. **Discount:** the waiting 5% is taken back only when every item of an order has arrived, and only if that order used no discount itself. This is the rule for cancelling. A partial return changes nothing, because one small item earns the same 5%.
4. **Total of all discounts:** returned items no longer count, neither their full price nor what was paid for them.
5. **Orders without a payment**, free or from before the shop took payments, can be returned too, but no money moves.
6. **Provider down:** the return still arrives and the stock is updated. The refund waits and is tried again, and is never paid twice.

For example, an order of 3 items at $0.35 each with 5% off costs $1.00. Returned one at a time, they give $0.33, $0.34 and $0.33.

## How it works

- **A return belongs to its order**, which checks all rules. What was bought still never changes: returns are stored next to it.
- **One save each:** registering, withdrawing, closing and arriving. Arriving saves the return, the stock and the discount together, and marks the money to go back. Nothing calls the provider in that request.
- **At the same moment:** every change of a return also writes the row of its order, so its `RowVersion` guards the quantities. Two requests can't return the same item, and only one of "withdraw" and "arrived" succeeds.
- **Refunds:** each return has its own refund, and its ID tells the provider which one it is. The existing background job sends them, with the same waiting times as for cancelled orders. The payment itself stays `Completed`.
- **The amount is stored** when the return arrives, also for orders without a payment, or the total of all discounts would be wrong for those.
- **Stock** goes back through `Product.ReturnStock`, so customers who wait for a sold-out product get their email.
- **Events** about returns carry only IDs. Their consumers write the emails.
- **Health:** a refund that has waited for more than five minutes makes payments `Degraded`, as for cancelled orders.

### The fake provider

`POST /payments/{id}/refunds/{refundId}` gives back the `amount` in its body. The same refund ID gives it only once. It refuses if all refunds together would be more than the payment, or if the full amount already went back. The request for a full refund stays as it is, and is refused after a partial one. Payments that are already stored must stay readable.

### API

| Request | For |
| --- | --- |
| `POST /api/Order/{id}/returns` with `items` (`productId`, `quantity`) | Customer |
| `POST /api/Order/{id}/returns/{returnId}/withdraw` | Customer |
| `POST /api/Order/{id}/returns/{returnId}/close` | Admin |
| `POST /api/Order/{id}/returns/{returnId}/arrive` with `sellable` (`productId`, `quantity`) | Admin |

Someone else's order gives `404`. GraphQL gets the returns of an order, and `returnsToReceive` for the admin.

## Parts

Two pull requests:

1. **Partial refunds:** the provider can give back part of a payment. Customers see no difference yet.
2. **Returns:** everything else, with the README, the decision record and `CLAUDE.md`.

## Checks that matter most

- Returning an order in every split and sequence: the refunds add up to what was paid, to the cent
- The sequences in `CancellingTests`, also with full and partial returns between them
- Two returns of the last item at once, and "withdraw" and "arrived" at once
- A parcel that arrives while the provider is stopped, and a refund that is asked for twice
- A full return while the customer pays for another order with the discount it gave
- A database from `main` with shipped orders, upgraded
- The smoke test returns one item and checks the refund, the stock and the email, on both stacks

## Not included

Return labels, reasons, exchanges, shipping costs, refusing a return or paying less for damaged items, cancelling single items, and an email when the admin closes a return.

## Approaches

When the money goes back:

- **When the parcel arrives (chosen):** nobody gets money without sending anything back. It needs one step by the admin.
- **As soon as the customer asks:** simpler, but the shop has to trust everyone.
- **After an approval, then the arrival:** the most control, but more waiting and more screens.

Where a return is kept **(my call)**:

- **In its order (chosen):** the order knows what was bought and returned, so one place checks the quantities, the amount and whether everything is back.
- **On its own:** changes to different returns never get in each other's way, but the rule "never more than was bought" would need a check across several rows.
