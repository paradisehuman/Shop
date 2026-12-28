# Managing Products, Part 2: The Page

**Goal:** The admin manages products in the UI instead of through the API.

**Architecture:** A `/manage` page that only the admin can open. It reads `allProducts` and `discountTotal` through GraphQL. All changes go through one hook, `useChangeProduct`, so the page shows one result at a time. Adding and editing share a form in a native `<dialog>`, which handles Escape and gives the focus back.

**Spec:** `docs/superpowers/specs/2026-12-28-manage-products-design.md` ("The page")

## Global Constraints

- Changes go through `useChange`, and the admin's data has the email in its query key.
- No API changes.

## Review Focus

- A failed save must not lose what was typed.
- A background reload must not close or reset an open form.
- An error from one change must not show up next to another.
- A picture that failed to load must be tried again after its address changes.
- With every product off sale, the shop looks empty but must not offer the samples again.

### Task 1: The page

**Files:** `web/src/pages/ManagePage.tsx`, `App.tsx`, `shop.ts`, `ui.tsx`, `styles.css`; tests in `App.test.tsx`

- "Manage" in the menu, only for the admin. Customers who open `/manage` are told that only an admin can. Visitors sign in first.
- Every product with its price and stock, and whether it is off sale. "Discounts given so far" above the list.
- "Add product" and "Edit": title, description, picture address and price. A new product also has a stock.
- Stock: an amount with the buttons "Add stock" and "Remove stock".
- "Take off sale" and "Put back on sale".

### Task 2: An empty shop

**Files:** `web/src/pages/ProductsPage.tsx`

- The admin is offered the samples only if there are no products at all. Otherwise there is a link to the "Manage" page.

### Task 3: Docs

**Files:** `README.md`, `CLAUDE.md`

- [x] Run the UI tests and the build, then check the page in the browser against a separate stack
