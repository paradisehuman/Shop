# Managing products

Approved on 2026-12-28.

## Why

An admin can only add products. Nobody can restock a sold-out one, correct a price or a typo, or take a product off sale.

Changing a price also needs a rule that doesn't exist yet. An open basket shows each item at the price from when it was added, but adds up the total with today's price. After a price change the two would differ, and so would the order made from that basket.

## Design

Two pull requests: the price rule and the API, then the page.

### What the admin can do

- **Add and edit:** title, description, picture address and price.
- **Change the stock:** by an amount, such as +10 or -2, and not to a new total. Customers may be buying at the same moment, and a new total could undo a sale.
- **Take off sale:** the product disappears from the shop but can come back. Products are never deleted, and past orders stay as they are.
- **See the discount total** on the same page.

### Prices in baskets

A basket holds an item's price for as long as it holds its stock, which is 30 minutes without changes.

- While an item is reserved, a new price doesn't affect it, and it can still be bought if the product goes off sale.
- Once the reservation ends, today's price applies, and an item that is off sale can't be bought.
- Adding more of an item moves all of it to today's price. A product that is off sale can't be added.
- If the total changes while the checkout page is open, the purchase stops and the page shows the new total.
- Finished purchases keep their prices, and so does the discount total.

### The page

"Manage" in the menu, only for the admin: every product with its price, stock and whether it is on sale, and a form to add or edit one.

## Not included

Uploading pictures, categories, and a history of price changes.

## Approaches

Prices in open baskets:

- **Held with the stock (chosen):** a customer who is shopping sees no surprise, and an old basket can't be bought at an old price.
- **New prices at once:** simpler, but the price can change while a customer is still shopping.

Removing products:

- **Off sale (chosen):** reversible, and baskets that contain the product keep working.
- **Deleting:** baskets refer to their products, so each one would have to be changed or the deletion refused.
