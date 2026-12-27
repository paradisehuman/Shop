import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, expect, test, vi } from 'vitest'
import { App } from './App'
import { getId, setId } from './session'

const lamp = { id: 'lamp', title: 'Lamp', description: 'Bright', picture: 'lamp.svg', price: 100, stock: 2 }

/** A small stand-in for the API. The real one is covered by Shop.Tests and the smoke test. */
class FakeApi {
  products = [{ ...lamp }]
  customers: string[] = []
  baskets: Record<string, { customerId: string; quantity: number; status: string; isReserved: boolean }> = {}
  orders: { id: string; customerId: string; createdAt: string; quantity: number; totalPrice: number }[] = []
  /** Answers the next change with this error. */
  failNext: { status: number; detail: string } | null = null
  down = false

  fetch = async (url: string, { method, body: json }: { method: string; body?: string }) => {
    if (this.down) throw new TypeError('Failed to fetch')
    const { pathname, searchParams } = new URL(url, 'http://shop.test')
    const body = json && JSON.parse(json)
    if (pathname === '/backend/graphql') return Response.json(this.query(body.query, body.variables))
    if (this.failNext) {
      const { status, detail } = this.failNext
      this.failNext = null
      return Response.json({ detail }, { status })
    }
    return this.change(`${method} ${pathname}`, body, searchParams)
  }

  private query(query: string, variables: Record<string, string>) {
    const name = /query (\w+)/.exec(query)![1]
    const notFound = (field: string) => ({
      errors: [{ message: 'Not found.', extensions: { code: 'NOT_FOUND' } }],
      data: { [field]: null },
    })
    const items = (quantity: number, isReserved = true) =>
      quantity
        ? [{ quantity, unitPrice: 100, isReserved, product: this.products[0], productId: lamp.id, productTitle: lamp.title }]
        : []

    if (name === 'Products') {
      return { data: { products: { nodes: this.products, pageInfo: { hasNextPage: false, endCursor: null } } } }
    }
    if (name === 'Basket') {
      const basket = this.baskets[variables.id]
      if (!basket) return notFound('basket')
      return { data: { basket: { ...basket, totalPrice: basket.quantity * 100, items: items(basket.quantity, basket.isReserved) } } }
    }
    const mine = this.orders.filter((order) => order.customerId === variables.customerId)
    if (name === 'ActiveDiscount') {
      return { data: { activeDiscount: mine.length ? { title: '5% off next purchase', value: 0.05 } : null } }
    }
    if (!this.customers.includes(variables.customerId)) return notFound('orders')
    // The newest first, like the API.
    return { data: { orders: mine.reverse().map((order) => ({ ...order, items: items(order.quantity) })) } }
  }

  private change(request: string, body: Record<string, string>, params: URLSearchParams) {
    switch (request) {
      case 'POST /backend/api/Customer':
        this.customers.push(`customer-${this.customers.length}`)
        return Response.json({ id: this.customers.at(-1) })
      case 'POST /backend/api/Basket': {
        if (!this.customers.includes(body.customerId)) {
          return Response.json({ detail: 'Customer not found.' }, { status: 404 })
        }
        const id = `basket-${Object.keys(this.baskets).length}`
        this.baskets[id] = { customerId: body.customerId, quantity: 0, status: 'ACTIVE', isReserved: true }
        return Response.json({ id })
      }
      case 'PUT /backend/api/Basket':
        this.baskets[body.basketId].quantity++
        this.products[0].stock--
        return new Response()
      case 'DELETE /backend/api/Basket': {
        const basket = this.baskets[params.get('basketId')!]
        if (basket.isReserved) this.products[0].stock += basket.quantity
        basket.quantity = 0
        return new Response()
      }
      case 'POST /backend/checkout': {
        const basket = this.baskets[body.basketId]
        const discount = this.orders.some((order) => order.customerId === basket.customerId) ? 0.95 : 1
        basket.status = 'COMPLETED'
        const n = this.orders.length
        this.orders.push({
          ...basket,
          id: `order-${n}`,
          createdAt: `2026-12-${20 + n}T12:00:00Z`,
          totalPrice: basket.quantity * 100 * discount,
        })
        return Response.json('Purchase completed.')
      }
      case 'POST /backend/api/Product':
        this.products.push({ ...lamp, ...body, id: body.title })
        return Response.json({ id: body.title })
      default:
        throw new Error(`Unexpected request: ${request}`)
    }
  }
}

let api: FakeApi

beforeEach(() => {
  api = new FakeApi()
  vi.stubGlobal('fetch', vi.fn(api.fetch))
})

function open(path: string) {
  window.history.pushState(null, '', path)
  render(<App />)
  return userEvent.setup()
}

const addButton = () => screen.findByRole('button', { name: 'Add Lamp to basket' })

async function buyLamp(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getByRole('link', { name: 'Products' }))
  await user.click(await addButton())
  await screen.findByText('Lamp is in your basket.')
  await user.click(screen.getByRole('link', { name: /^Basket/ }))
  await user.click(await screen.findByRole('link', { name: 'Go to checkout' }))
}

test('the second purchase shows its discount before and after paying', async () => {
  const user = open('/')
  await buyLamp(user)
  const first = await screen.findByRole('region', { name: 'Summary' })
  expect(within(first).queryByText('5% off next purchase')).not.toBeInTheDocument()
  await user.click(screen.getByRole('button', { name: 'Complete purchase' }))
  expect(await screen.findByText(/You have a discount waiting: 5% off next purchase/)).toBeVisible()

  await buyLamp(user)
  expect(await screen.findByText('5% off next purchase')).toBeVisible()
  expect(screen.getByText('-$5.00')).toBeVisible()
  expect(screen.getByText('You pay').nextSibling).toHaveTextContent('$95.00')
  await user.click(screen.getByRole('button', { name: 'Complete purchase' }))

  await waitFor(() => expect(screen.getAllByText('Total').map((total) => total.nextSibling?.textContent)).toEqual(['$95.00', '$100.00']))
  const dates = screen.getAllByText(/^Dec 2\d, 2026/)
  expect(dates.map((date) => date.getAttribute('datetime'))).toEqual(['2026-12-21T12:00:00Z', '2026-12-20T12:00:00Z'])
  expect(getId('basketId')).toBeNull()
})

test('stock goes down when an item is added and comes back when it is removed', async () => {
  const user = open('/')
  await user.click(await addButton())
  expect(await screen.findByText('Last one')).toBeVisible()
  await user.click(await addButton())
  expect(await screen.findByText('Sold out')).toBeVisible()
  expect(await addButton()).toBeDisabled()

  await user.click(screen.getByRole('link', { name: /^Basket/ }))
  await user.click(await screen.findByRole('button', { name: 'Remove Lamp' }))
  expect(await screen.findByText('Your basket is empty.')).toBeVisible()

  await user.click(screen.getByRole('link', { name: 'Products' }))
  expect(await screen.findByText('2 in stock')).toBeVisible()
})

/** A basket with two lamps whose customer stayed away for too long. */
function abandonBasket(stock: number) {
  api.customers = ['customer-0']
  api.baskets['basket-0'] = { customerId: 'customer-0', quantity: 2, status: 'ACTIVE', isReserved: false }
  api.products[0].stock = stock
  setId('customerId', 'customer-0')
  setId('basketId', 'basket-0')
}

test('an abandoned basket keeps its items and can still be bought', async () => {
  abandonBasket(2)
  const user = open('/basket')

  expect(await screen.findByText(/no longer reserved/)).toBeVisible()
  await user.click(screen.getByRole('link', { name: 'Go to checkout' }))
  await user.click(await screen.findByRole('button', { name: 'Complete purchase' }))

  expect(await screen.findByText(/Purchase complete/)).toBeVisible()
})

test.each([
  [1, 'Only 1 left'],
  [0, 'Sold out'],
])('an abandoned basket with 2 lamps shows that %d are left', async (stock, message) => {
  abandonBasket(stock)
  const user = open('/basket')

  expect(await screen.findByText(message)).toBeVisible()
  expect(screen.getByRole('button', { name: 'Go to checkout' })).toBeDisabled()

  await user.click(screen.getByRole('button', { name: 'Remove Lamp' }))
  expect(await screen.findByText('Your basket is empty.')).toBeVisible()
})

test('a basket in use says nothing about reservations', async () => {
  const user = open('/')
  await user.click(await addButton())
  await user.click(screen.getByRole('link', { name: /^Basket/ }))

  expect(await screen.findByRole('link', { name: 'Go to checkout' })).toBeVisible()
  expect(screen.queryByText(/no longer reserved/)).not.toBeInTheDocument()
})

test('a lost race shows the message from the API, and trying again works', async () => {
  const detail = 'Another request changed this data at the same time. Please try again.'
  const user = open('/')
  await user.click(await addButton())
  await screen.findByText('Lamp is in your basket.')

  api.failNext = { status: 409, detail }
  await user.click(await addButton())
  expect(await screen.findByRole('alert')).toHaveTextContent(detail)

  await waitFor(async () => expect(await addButton()).toBeEnabled())
  await user.click(await addButton())
  await waitFor(() => expect(screen.queryByRole('alert')).not.toBeInTheDocument())
  expect(api.baskets['basket-0'].quantity).toBe(2)
})

test('a customer and basket from an old database are replaced', async () => {
  setId('customerId', 'gone')
  setId('basketId', 'gone')
  const user = open('/basket')
  expect(await screen.findByText('Your basket is empty.')).toBeVisible()

  await user.click(screen.getByRole('link', { name: 'Products' }))
  await user.click(await addButton())

  expect(await screen.findByText('Lamp is in your basket.')).toBeVisible()
  expect(getId('customerId')).toBe('customer-0')
  expect(getId('basketId')).toBe('basket-0')
})

test('an empty shop offers sample products', async () => {
  api.products = []
  const user = open('/')

  await user.click(await screen.findByRole('button', { name: 'Add sample products' }))

  expect(await screen.findByRole('heading', { name: 'Stoneware mug' })).toBeVisible()
})

test('an API that is down can be tried again', async () => {
  api.down = true
  const user = open('/')
  expect(await screen.findByRole('alert')).toHaveTextContent('The shop is not answering.')

  api.down = false
  await user.click(screen.getByRole('button', { name: 'Try again' }))

  expect(await addButton()).toBeEnabled()
})
