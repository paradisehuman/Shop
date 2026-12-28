import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, expect, test, vi } from 'vitest'
import { App } from './App'

const lamp = { id: 'lamp', title: 'Lamp', description: 'Bright', picture: 'lamp.svg', price: 100, stock: 2, isOnSale: true }

const sara = { firstName: 'Sara', email: 'sara@example.com', password: 'correct horse' }
const omar = { firstName: 'Omar', email: 'omar@example.com', password: 'battery staple' }
const admin = { firstName: 'Admin', email: 'admin@example.com', password: 'staple battery', isAdmin: true }

/** A small stand-in for the API. The real one is covered by Shop.Tests and the smoke test. */
class FakeApi {
  products = [{ ...lamp }]
  accounts: (typeof sara & { isAdmin?: boolean })[] = [sara, omar, admin]
  /** The email of the signed-in customer. The browser keeps this in a cookie. */
  signedIn: string | null = sara.email
  baskets: Record<string, { owner: string; quantity: number; status: string; isReserved: boolean }> = {}
  orders: { id: string; owner: string; createdAt: string; quantity: number; totalPrice: number }[] = []
  /** Answers the next change with this error. */
  failNext: { status: number; detail: string } | null = null
  down = false

  fetch = async (url: string, { method, body: json }: { method: string; body?: string }) => {
    if (this.down) throw new TypeError('Failed to fetch')
    const { pathname, searchParams } = new URL(url, 'http://shop.test')
    const body = json && JSON.parse(json)
    if (pathname === '/backend/graphql') return Response.json(this.query(body.query))
    if (this.failNext) {
      const { status, detail } = this.failNext
      this.failNext = null
      return Response.json({ detail }, { status })
    }
    return this.change(`${method} ${pathname}`, body, searchParams)
  }

  private query(query: string) {
    const name = /query (\w+)/.exec(query)![1]
    // A reserved item keeps the price of 100 that every test starts with.
    const unitPrice = (isReserved: boolean) => (isReserved ? lamp.price : this.products[0].price)
    const items = (quantity: number, isReserved = true) =>
      quantity
        ? [{ quantity, unitPrice: unitPrice(isReserved), isReserved, product: this.products[0], productId: lamp.id, productTitle: lamp.title }]
        : []

    if (name === 'Products') {
      return { data: { products: { nodes: this.products, pageInfo: { hasNextPage: false, endCursor: null } } } }
    }
    if (name === 'Me') {
      const account = this.accounts.find((account) => account.email === this.signedIn)
      return { data: { me: account ? { ...account, isAdmin: account.isAdmin ?? false } : null } }
    }
    if (!this.signedIn) {
      return { errors: [{ message: 'Please sign in first.', extensions: { code: 'NOT_SIGNED_IN' } }], data: {} }
    }
    if (name === 'OpenBasket' || name === 'OpenBasketId') {
      const open = Object.entries(this.baskets).find(([, b]) => b.owner === this.signedIn && b.status === 'ACTIVE')
      if (!open) return { data: { openBasket: null } }
      const [id, basket] = open
      const totalPrice = basket.quantity * unitPrice(basket.isReserved)
      return { data: { openBasket: { id, totalPrice, items: items(basket.quantity, basket.isReserved) } } }
    }
    const mine = this.orders.filter((order) => order.owner === this.signedIn)
    if (name === 'ActiveDiscount') {
      return { data: { activeDiscount: mine.length ? { title: '5% off next purchase', value: 0.05 } : null } }
    }
    // The newest first, like the API.
    return { data: { orders: mine.reverse().map((order) => ({ ...order, items: items(order.quantity) })) } }
  }

  private change(request: string, body: Record<string, string>, params: URLSearchParams) {
    if (!this.signedIn && !/Account/.test(request)) return new Response(null, { status: 401 })
    switch (request) {
      case 'POST /backend/api/Account/register':
        this.accounts.push(body as typeof sara)
        this.signedIn = body.email
        return Response.json({ id: body.email })
      case 'POST /backend/api/Account/login':
        if (!this.accounts.some((account) => account.email === body.email && account.password === body.password)) {
          return Response.json({ detail: 'Wrong email or password.' }, { status: 400 })
        }
        this.signedIn = body.email
        return new Response()
      case 'POST /backend/api/Account/logout':
        this.signedIn = null
        return new Response()
      case 'POST /backend/api/Basket': {
        const id = `basket-${Object.keys(this.baskets).length}`
        this.baskets[id] = { owner: this.signedIn!, quantity: 0, status: 'ACTIVE', isReserved: true }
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
        const discount = this.orders.some((order) => order.owner === basket.owner) ? 0.95 : 1
        const price = basket.isReserved ? lamp.price : this.products[0].price
        const totalPrice = basket.quantity * price * discount
        if (Number(body.expectedTotal) !== totalPrice) {
          return Response.json({ detail: 'The total has changed. Nothing was bought.' }, { status: 400 })
        }
        basket.status = 'COMPLETED'
        const n = this.orders.length
        this.orders.push({
          ...basket,
          id: `order-${n}`,
          createdAt: `2026-12-${20 + n}T12:00:00Z`,
          totalPrice,
        })
        return Response.json('Purchase completed.')
      }
      case 'POST /backend/api/Product':
        if (this.signedIn !== admin.email) return new Response(null, { status: 403 })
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
  api.baskets['basket-0'] = { owner: sara.email, quantity: 2, status: 'ACTIVE', isReserved: false }
  api.products[0].stock = stock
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

test('a price that changes during checkout is shown before anything is bought', async () => {
  abandonBasket(2)
  const user = open('/checkout')
  expect((await screen.findByText('You pay')).nextSibling).toHaveTextContent('$200.00')
  api.products[0].price = 150

  await user.click(screen.getByRole('button', { name: 'Complete purchase' }))

  expect(await screen.findByRole('alert')).toHaveTextContent('The total has changed. Nothing was bought.')
  await waitFor(() => expect(screen.getByText('You pay').nextSibling).toHaveTextContent('$300.00'))
  await user.click(screen.getByRole('button', { name: 'Complete purchase' }))
  expect(await screen.findByText(/Purchase complete/)).toBeVisible()
})

test('a product that went off sale stops an abandoned basket, but not a reserved one', async () => {
  abandonBasket(2)
  api.products[0].isOnSale = false
  const user = open('/basket')
  expect(await screen.findByText('No longer on sale')).toBeVisible()
  expect(screen.getByRole('button', { name: 'Go to checkout' })).toBeDisabled()

  api.baskets['basket-0'].isReserved = true
  await user.click(screen.getByRole('link', { name: 'Orders' }))
  await user.click(screen.getByRole('link', { name: /^Basket/ }))

  expect(await screen.findByRole('link', { name: 'Go to checkout' })).toBeVisible()
  expect(screen.queryByText('No longer on sale')).not.toBeInTheDocument()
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

type User = ReturnType<typeof userEvent.setup>

async function signIn(user: User, { email, password }: typeof sara) {
  await user.type(await screen.findByLabelText('Email'), email)
  await user.type(screen.getByLabelText('Password'), password)
  await user.click(within(screen.getByRole('main')).getByRole('button', { name: 'Sign in' }))
}

test('a visitor who adds an item signs in first, and then has it in the basket', async () => {
  api.signedIn = null
  const user = open('/')
  await user.click(await addButton())
  expect(await screen.findByText('Sign in to add Lamp to your basket.')).toBeVisible()
  expect(api.baskets).toEqual({})

  await signIn(user, { ...sara, password: 'wrong' })
  expect(await screen.findByRole('alert')).toHaveTextContent('Wrong email or password.')
  await user.clear(screen.getByLabelText('Email'))
  await user.clear(screen.getByLabelText('Password'))
  await signIn(user, sara)

  expect(await screen.findByText('Lamp is in your basket.')).toBeVisible()
  expect(await screen.findByText('Last one')).toBeVisible()
  expect(screen.getByText('Sara')).toBeVisible()
  expect(api.baskets['basket-0']).toMatchObject({ owner: sara.email, quantity: 1 })
})

test('a new customer registers and gets the chosen item too', async () => {
  api.signedIn = null
  const user = open('/')
  await user.click(await addButton())
  await user.click(await screen.findByRole('link', { name: 'Create an account' }))
  await user.type(await screen.findByLabelText('First name'), 'Mina')
  await user.type(screen.getByLabelText('Email'), 'mina@example.com')
  await user.type(screen.getByLabelText('Password'), 'long enough')
  await user.click(screen.getByRole('button', { name: 'Create account' }))

  expect(await screen.findByText('Lamp is in your basket.')).toBeVisible()
  expect(await screen.findByText('Mina')).toBeVisible()
  expect(api.baskets['basket-0']).toMatchObject({ owner: 'mina@example.com', quantity: 1 })
})

test('signing in still works when the chosen item cannot be added', async () => {
  api.signedIn = null
  const user = open('/')
  await user.click(await addButton())
  await screen.findByLabelText('Email')
  const login = api.fetch
  vi.stubGlobal('fetch', async (url: string, init: { method: string; body?: string }) => {
    if (init.method === 'PUT') return Response.json({ detail: 'Not enough stock.' }, { status: 400 })
    return login(url, init)
  })
  await signIn(user, sara)

  expect(await screen.findByRole('alert')).toHaveTextContent('Not enough stock.')
  expect(await screen.findByText('Sara')).toBeVisible()
})

test.each(['/basket', '/checkout', '/orders'])('%s asks a visitor to sign in and then opens', async (path) => {
  api.signedIn = null
  const user = open(path)

  await signIn(user, sara)

  await screen.findByText('Sara')
  await waitFor(() => expect(window.location.pathname).toBe(path))
})

test('signing out leaves nothing behind for the next customer', async () => {
  const user = open('/')
  await buyLamp(user)
  await user.click(await screen.findByRole('button', { name: 'Complete purchase' }))
  await screen.findByText(/Purchase complete/)
  await user.click(screen.getByRole('link', { name: 'Products' }))
  await user.click(await addButton())
  expect(await screen.findByLabelText(', 1 in it')).toBeVisible()

  await user.click(screen.getByRole('button', { name: 'Sign out' }))
  await user.click(await screen.findByRole('link', { name: 'Sign in' }))
  expect(screen.queryByLabelText(', 1 in it')).not.toBeInTheDocument()
  await signIn(user, omar)
  await screen.findByText('Omar')
  await user.click(screen.getByRole('link', { name: 'Orders' }))

  expect(await screen.findByText('You have not ordered anything yet.')).toBeVisible()
})

test('a sign-in that has ended leads to the sign-in page', async () => {
  const user = open('/')
  await screen.findByText('Sara')
  api.signedIn = null

  await user.click(screen.getByRole('link', { name: 'Orders' }))

  expect(await screen.findByLabelText('Email')).toBeVisible()
})

test('adding an item after the sign-in has ended keeps the item', async () => {
  const user = open('/')
  await screen.findByText('Sara')
  api.signedIn = null
  await user.click(await addButton())
  expect(await screen.findByText('Sign in to add Lamp to your basket.')).toBeVisible()

  await signIn(user, sara)

  expect(await screen.findByText('Lamp is in your basket.')).toBeVisible()
})

test('an empty shop offers an admin sample products', async () => {
  api.products = []
  api.signedIn = admin.email
  const user = open('/')

  await user.click(await screen.findByRole('button', { name: 'Add sample products' }))

  expect(await screen.findByRole('heading', { name: 'Stoneware mug' })).toBeVisible()
})

test.each([null, sara.email])('an empty shop offers no sample products to %s', async (email) => {
  api.products = []
  api.signedIn = email
  open('/')

  expect(await screen.findByText(/The shop has no products yet/)).toBeVisible()
  await screen.findByRole(email ? 'button' : 'link', { name: email ? 'Sign out' : 'Sign in' })
  expect(screen.queryByRole('button', { name: 'Add sample products' })).not.toBeInTheDocument()
})

test('an admin who is now signed in as a customer is told why adding products fails', async () => {
  api.products = []
  api.signedIn = admin.email
  const user = open('/')
  const button = await screen.findByRole('button', { name: 'Add sample products' })
  api.signedIn = sara.email // in another tab

  await user.click(button)

  expect(await screen.findByRole('alert')).toHaveTextContent('Only an admin can do this.')
})

test('an API that is down can be tried again', async () => {
  api.down = true
  const user = open('/')
  expect(await screen.findByRole('alert')).toHaveTextContent('The shop is not answering.')

  api.down = false
  await user.click(screen.getByRole('button', { name: 'Try again' }))

  expect(await addButton()).toBeEnabled()
})
