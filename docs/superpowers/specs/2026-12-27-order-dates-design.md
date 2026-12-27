# Order dates

Approved on 2026-12-27.

## Why

Orders have no date, so the orders page can't show the newest first. Customers should recognise their latest purchase at a glance.

## Design

- **Date:** an order records when it was created, once, at checkout. It never changes.
- **Time zone:** the date is stored with its offset (`DateTimeOffset`, in UTC). A plain `DateTime` loses its UTC marker in SQL Server, and browsers would then read it as local time.
- **Sorting:** the API returns a customer's orders newest first, in REST and GraphQL. The ID breaks ties, so the result is stable.
- **API:** REST and GraphQL both return the date as a required field, `createdAt`.
- **Orders page:** the date and time appear under the order number, in the visitor's time zone.
- **Existing orders:** they get the time of the database upgrade. Their real time was never recorded.
- **Tests and docs:** cover the date, the sorting and the page, and remove the limitation from the README.

## Not included

Filtering by date, and paging through orders.

## Approaches

- **Sort in the API (chosen):** every client gets the same order.
- **Sort in the UI:** a smaller change to the API, but other clients would still get unsorted orders.

For existing orders:

- **Use the upgrade time (chosen):** the date is always present. It is wrong for orders made before the upgrade, which only affects a few days of local data, because orders were added on 2026-12-24.
- **Leave it blank:** more accurate, but every client would have to handle a missing date.

## Left to the builder

Names, the exact date format on the page, and how the tests are arranged.
