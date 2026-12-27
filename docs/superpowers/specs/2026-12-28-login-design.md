# Login

Approved on 2026-12-28.

## Why

Every request says which customer it is for, and the API believes it. Anyone who knows a customer's ID can read their orders and use their discount, and anyone can add products. Customers should only reach their own things, and only the shop should change its products.

## Design

Two pull requests. The first is customer login, the second is the admin part.

### Customer login

- **Accounts:** people register with a first name, email and password. Passwords are stored hashed. Five wrong tries lock the account for five minutes.
- **Staying signed in:** a cookie that page scripts can't read. The UI and the API share one address, so no other setup is needed. The keys that protect it are in the database, so sign-ins survive a restart.
- **Public:** products. Baskets, checkout, orders and discounts need a sign-in.
- **Own data only:** the customer comes from the sign-in, never from the request. Someone else's basket or order gives "not found", like an unknown ID.
- **Any device:** the open basket is found through the account, not remembered by the browser.
- **Adding to the basket:** a visitor who isn't signed in is asked to sign in or register, and the item they chose is then added.
- **Demo customers:** their orders stay in the database, but nobody can sign in as them. Letting someone claim one by its ID would keep today's hole open.

### Admin

Only an admin can add products, including the sample ones, or see the discount total. A local development admin comes with the stack, like the database password.

## Not included

Password reset and email confirmation, because the shop can't send email. Signing in with Google or similar.

## Approaches

- **Accounts in the shop with a cookie (chosen):** no extra service, and page scripts can't read the sign-in.
- **A separate login server, such as Keycloak:** closer to a large company's setup, but one more service to run in both Docker Compose and Terraform.
- **Tokens kept in the browser:** handy for scripts, but page scripts could steal them.

When to sign in:

- **When adding to the basket (chosen):** baskets hold stock, so every basket belongs to a known customer.
- **At checkout:** friendlier, but anyone could hold stock without an account, and a guest basket would have to be combined with the account's own.
