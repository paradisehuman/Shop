# Cleaning up old baskets

Approved on 2026-12-28, with bought baskets included.

## Why

Some rows in the database are never deleted, although nothing needs them any more:

- **Open baskets** stay forever, even empty ones.
- **Bought baskets** stay too. The admin's total of all discounts is calculated from them, and that loads every one of them with its items and products.
- **Removed items:** taking an item out of a basket leaves its row behind, linked to no basket.
- **The inbox** gets a row for every event a consumer handles.

## Design

One pull request, with a database migration.

### What is deleted

| What | When |
|---|---|
| Baskets with their items, open or bought | 90 days after the last change to their items |
| Inbox rows | 30 days after the event was handled |
| An item that is removed from a basket | right away |

- An open basket that still holds stock is never deleted, so no stock gets lost. Returning the stock comes first, and that happens after 30 minutes.
- A customer who comes back after 90 days sees an empty basket. Orders are never deleted.
- Someone who changes an old basket just as it is being cleaned up keeps it.

### The total of all discounts

An order has the full price of its items and what the customer paid, so the difference is its discount. The total now comes from the orders, calculated by the database. The orders need no new column, and orders from before this change count too.

The total is now exact to the cent. Before, it added up discounts that were not rounded, unlike the orders.

Purchases from before the shop stored orders are the exception. They have no order, so they no longer count.

### The job

- It runs in the app every hour. The first run is one hour after the start, not at once. Repeats of events that waited while the app was down are then skipped before their inbox rows can go.
- It deletes directly in the database, in small batches.
- The 90 days, the 30 days and the hour are settings under `Cleanup`.

### The migration

It deletes the rows of items that were removed earlier, which can't be undone. From then on, an item always belongs to a basket, and the database deletes both together.

## Not included

- Used discounts stay. There is one small row for each purchase.
- Nobody is told that a basket was deleted, because the shop can't send email.

## Approaches

- **Delete directly in the database, in small batches (chosen):** fast, and little code.
- **One basket at a time, like returning stock:** slower, and only useful if something has to react to each deletion.
- **A scheduled job outside the app:** one more thing to run and watch in both stacks.
