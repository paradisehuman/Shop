import { expect, test } from 'vitest'
import { sampleProducts } from './sampleProducts'
import { tileOf } from './tile'

test('a title always gets the same one of the five backgrounds', () => {
  for (const title of ['', 'L', 'Desk lamp', 'Кружка', '🪴', 'x'.repeat(10_000)]) {
    expect([0, 1, 2, 3, 4]).toContain(tileOf(title))
    expect(tileOf(title)).toBe(tileOf(title))
  }
})

test('the sample products use all backgrounds, and neighbours differ', () => {
  const tiles = sampleProducts.map((product) => tileOf(product.title))
  expect(new Set(tiles).size).toBe(5)
  tiles.slice(1).forEach((tile, i) => expect(tile).not.toBe(tiles[i]))
})
