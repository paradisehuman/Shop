# Basket quantities

Approved on 2026-12-28.

## Why

Customers can only add one more of an item, on the products page, or remove the whole line. To buy one fewer, they have to remove the item and add it again, which also loses the price they had.

This hurts most after a basket was inactive for too long. A customer with five of an item, of which only two are left, can't go down to two.

## Design

One pull request, without a database change.

### On the basket page

Each line has a − and a + button around the number:

```
Stoneware mug                          $30.00
3 × $10.00
[ − ]  3  [ + ]   Remove
Adding more changes all of them to today's price, $12.00.
```

- − stops at 1. "Remove" still takes out the whole line.
- The sentence about today's price is shown only if it differs from the price the basket holds.
- Several quick clicks all count.

### The rules

- **Fewer** always works, even if the product is sold out or off sale. The rest keep their price, and the stock goes back at once.
- **More** moves all of that item to today's price, like adding it on the products page. A product that is off sale can't be increased.
- **Not enough stock:** nothing changes, and a message says how many the customer can have.
- **No longer reserved:** taking fewer doesn't reserve the item again. Adding more or checking out does.

### In the API

`PUT /api/Basket/{basketId}/items/{productId}` with a `quantity` sets the number. It is the new number and not a change, so a request that arrives twice counts once.

`PUT /api/Basket` still adds to what is there.

## Not included

Choosing a number on the products page. Each click there still adds one.

## Approaches

- **Only − and + (chosen):** the simplest to use, and there is no typed number to check.
- **− and + around a number to type:** quicker for large amounts, which are rare here.
- **A list from 1 to 10:** needs another way for more than ten.
