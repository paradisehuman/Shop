# A new look for the UI

Approved on 2026-12-28.

## Why

Almost everything in the UI is the same green: the page, the buttons, the links, the logo, the picture backgrounds and the product drawings. Nothing stands out. The layout is plain too, with every page a heading and a list in one left-aligned column.

## Design

The shop should feel like a cheerful home and stationery shop. Everything it does stays the same.

### Colours

| Role | Light | Dark |
| --- | --- | --- |
| Page | `#f5f6fb` | `#11132a` |
| Cards | `#ffffff` | `#1a1d3a` |
| Text | `#191c3a` | `#eceefb` |
| Quiet text | `#585d7c` | `#a6abcf` |
| Things you can click | `#2c3fd1` | `#a3b0ff` |
| "Last one" and discounts | `#b3301a` | `#ff9f85` |
| Errors | `#b3182d` | `#ff9aa5` |

- Blue is only for things you can click. Messages, logos and decoration use other colours.
- Product backgrounds: marigold `#ffd166`, coral `#ffb8a3`, sky `#a9d8f5`, mint `#b5e2c4` and lilac `#d3c6f7`, the same in dark mode, with dark text on them.
- All text has a contrast of at least 4.5:1 with what is behind it.

### Screens

- **Products:** each product has its own background colour and keeps it in the basket and on the "Manage" page. Larger pictures, bolder names and prices. A short welcome banner above the list.
- **Drawings:** the six sample drawings get navy outlines instead of green.
- **Top of the page:** a new logo, also as the browser tab icon, and a clear mark on the current page.
- **Basket:** the items on the left, and a card with the total and "Go to checkout" on the right that stays in view. On phones, one below the other.
- **Checkout:** the items on the left and the card with the discount, the total and "Complete purchase" on the right, in the same way.
- **Orders:** compact receipts in a grid.
- **Sign in and register:** a centred card.
- **Manage:** a tidier list like a table, "Off sale" as a visible label, and quieter buttons.

## Must stay the same

- Button names, messages and page headings. The welcome banner is the only new text.
- Dark mode, which follows the system.
- What screen readers and the keyboard can do.
- The API, and the packages the UI uses. No web fonts, so that the page loads nothing from other sites.

## Approaches

- **Colourful products on a quiet page (chosen):** the products bring the colour, and the one blue shows what to click.
- **Calm and minimal, in neutral colours:** elegant with good photos, but the shop starts with simple drawings and would look empty.
- **Only new colours in the old layout:** the least work, but the plain layout is half of the problem.

How the background of a product is chosen:

- **From its title (chosen):** needs no change to the API. Renaming a product can change its colour, and two neighbours can have the same one.
- **From its place in the list:** neighbours always differ, but the colour would not be the same in the basket.
