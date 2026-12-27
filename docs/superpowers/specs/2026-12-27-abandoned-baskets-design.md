# Abandoned baskets

Approved on 2026-12-27.

## Why

Adding an item to a basket takes it out of stock at once, and it only returns when the customer removes it. A basket nobody comes back to holds its stock forever. The stock should go back on sale without anyone stepping in, and a customer who does come back should still find their items.

## Design

- **Release:** 30 minutes after a basket's last change, its stock goes back on sale. The items stay in the basket, marked as no longer reserved. Adding or removing an item is a change; looking at the basket is not.
- **Background job:** looks for such baskets every minute. Each basket is released in one save of its own, so a problem with one doesn't hold up the others. Both times are settings.
- **Purchase:** checkout reserves the released items again and buys them, in one save. If any are short, nothing is bought, the basket stays as it was, and the message names each problem.
- **Adding more of a released item:** reserves the whole line again, including the quantity already there. Other lines wait until checkout, so a sold-out item doesn't block adding another one.
- **Removing an item:** returns stock only if the line was still reserved.
- **Races:** the basket's row version decides. A purchase and a release at the same moment can't both use the same reservation.
- **Event:** each release raises an event, like a completed purchase.
- **API:** basket items in GraphQL say whether they are reserved.
- **Basket page:** says that some items are no longer reserved, and shows which ones are short. "Go to checkout" is off while an item is short.
- **Existing baskets:** their items count as reserved, and the database upgrade counts as their last change.

## Not included

Quantity controls in the basket, a countdown or reminder, and removing old or empty baskets.

## Approaches

- **Reserve again at purchase (chosen):** opening a basket never takes stock from others. An item can sell out while the customer is looking at it.
- **Reserve again when the customer returns:** feels safer, but an open or refreshed tab could keep holding stock.
- **Expire the basket and empty it:** simpler, but the customer loses their items.
