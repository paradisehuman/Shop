const format = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' })

export const money = (amount: number) => format.format(amount)

/** Rounds to the cent like the database does when it stores an order, so the preview matches the charge. */
export function afterDiscount(total: number, discount: number) {
  const cents = total * 100 * (1 - discount)
  // toFixed removes floating-point noise: 1890.4999999999998 is really 1890.5.
  return Math.round(Number(cents.toFixed(4))) / 100
}
