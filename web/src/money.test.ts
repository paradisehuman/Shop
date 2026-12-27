import { expect, test } from 'vitest'
import { afterDiscount } from './money'

// What the API charged for these prices with 5% off.
test.each([
  [12.5, 11.88],
  [12.35, 11.73],
  [0.99, 0.94],
  [19.9, 18.91],
  [100, 95],
])('%d with 5%% off costs %d, like the stored order', (price, expected) => {
  expect(afterDiscount(price, 0.05)).toBe(expected)
})
