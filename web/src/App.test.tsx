import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, expect, test, vi } from 'vitest'
import { App } from './App'
import { leaveTo } from './leave'

vi.mock('./leave', () => ({ leaveTo: vi.fn() }))

const lamp = { id: 'lamp', title: 'Lamp', description: 'Bright', picture: 'lamp.svg', price: 100, stock: 2, isOnSale: true }

const sara = { firstName: 'Sara', email: 'sara@example.com', password: 'correct horse' }
const omar = { firstName: 'Omar', email: 'omar@example.com', password: 'battery staple' }
const admin = { firstName: 'Admin', email: 'admin@example.com', password: 'staple battery', isAdmin: true }

const home = { name: 'Sara Miller', street: '12 Lake Road', postalCode: 'K1A 0B1', city: 'Ottawa', country: 'Canada' }

/** A small stand-in for the API. The real one is covered by Shop.Tests and the smoke test. */
class FakeApi {
  products = [{ ...lamp }]
  accounts: (typeof sara & { isAdmin?: boolean; emailConfirmed?: boolean })[] = [sara, omar, admin].map((account) => ({ ...account }))
  /** The links in the emails that were sent. Each works once. */
  links: { page: string; account: string; token: string }[] = []
  /** The email of the signed-in customer. The browser keeps this in a cookie. */
  signedIn: string | null = sara.email
  /** A reserved item holds its price, which is the 100 that every test starts with unless it says otherwise. */
  baskets: Record<string, { owner: string; quantity: number; status: string; isReserved: boolean; heldPrice?: number }> = {}
  orders: {
    id: string
    owner: string
    createdAt: string
    quantity: number
    totalPrice: number
    address: typeof home | null
    shippedAt: string | null
    cancelledAt: string | null
    usedDiscount: boolean
    payment: { status: string; amount: number } | null
    returnableUntil: string | null
    returns: { id: string; quantity: number; status: string }[]
  }[] = []
  /** What the admin said about each parcel that has arrived. */
  received: object[] = []
  payments: {
    id: string
    url: string
    owner: string
    basketId: string
    status: string
    amount: number
    address: typeof home | null
    /** What the provider knows. Unknown means that it doesn't answer. */
    atProvider: 'open' | 'paid' | 'closed' | 'unknown'
    /** The basket is gone, so a payment can't become an order. */
    isRefused?: boolean
  }[] = []
  /** Who waits for the lamp. */
  reminders: string[] = []
  /** Answers the next change with this error. */
  failNext: { status: number; detail: string } | null = null
  down = false
  /** Refuses to read anything, like the API above its request limit. */
  tooManyRequests = false
  /** Can't say where to send returns. */
  noReturnAddress = false

  fetch = async (url: string, { method, body: json }: { method: string; body?: string }) => {
    if (this.down) throw new TypeError('Failed to fetch')
    const { pathname, searchParams } = new URL(url, 'http://shop.test')
    const body = json && JSON.parse(json)
    if (this.tooManyRequests) return Response.json({ detail: 'Too many requests. Please try again in a minute.' }, { status: 429 })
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
    const items = (quantity: number, isReserved = true, unitPrice = lamp.price) =>
      quantity
        ? [{ quantity, unitPrice, isReserved, product: this.products[0], productId: lamp.id, productTitle: lamp.title }]
        : []

    if (name === 'Products') {
      const nodes = this.products.filter((product) => product.isOnSale)
      return { data: { products: { nodes, pageInfo: { hasNextPage: false, endCursor: null } } } }
    }
    if (name === 'Me') {
      const account = this.accounts.find((account) => account.email === this.signedIn)
      return { data: { me: account ? { emailConfirmed: true, ...account, isAdmin: account.isAdmin ?? false } : null } }
    }
    if (!this.signedIn) {
      return { errors: [{ message: 'Please sign in first.', extensions: { code: 'NOT_SIGNED_IN' } }], data: {} }
    }
    if (['AllProducts', 'DiscountTotal', 'OrdersToShip', 'ReturnsToReceive'].includes(name)) {
      if (this.signedIn !== admin.email) {
        return { errors: [{ message: 'Only an admin can do this.', extensions: { code: 'NOT_ALLOWED' } }], data: {} }
      }
      if (name === 'DiscountTotal') return { data: { discountTotal: 12.5 } }
      if (name === 'OrdersToShip') {
        const nodes = this.orders.filter((order) => !order.shippedAt && !order.cancelledAt).map((order) => ({ ...order, items: items(order.quantity) }))
        return { data: { ordersToShip: { nodes, pageInfo: { hasNextPage: false, endCursor: null } } } }
      }
      if (name === 'ReturnsToReceive') {
        const nodes = this.orders.flatMap((order) =>
          this.returnsOf(order).filter(({ status }) => status === 'EXPECTED').map((parcel) => ({ ...parcel, orderId: order.id })),
        )
        return { data: { returnsToReceive: { nodes, pageInfo: { hasNextPage: false, endCursor: null } } } }
      }
      return { data: { allProducts: { nodes: this.products, pageInfo: { hasNextPage: false, endCursor: null } } } }
    }
    const myPayments = this.payments.filter((payment) => payment.owner === this.signedIn)
    if (name === 'Payment') {
      const payment = myPayments.find((payment) => payment.id === variables.id)
      return payment
        ? { data: { payment: { ...payment, hasOrder: this.orders.some((order) => order.payment === payment) } } }
        : { errors: [{ message: 'Payment not found.', extensions: { code: 'NOT_FOUND' } }], data: { payment: null } }
    }
    if (name === 'ReturnedPayments') {
      return { data: { returnedPayments: myPayments.filter((payment) => payment.status.startsWith('RETURN')) } }
    }
    if (name === 'OpenBasket' || name === 'OpenBasketId') {
      const open = Object.entries(this.baskets).find(([, b]) => b.owner === this.signedIn && b.status !== 'COMPLETED')
      const openPayment = myPayments.find((payment) => payment.status === 'OPEN') ?? null
      if (!open) return { data: { openBasket: null, openPayment } }
      const [id, basket] = open
      const unitPrice = basket.isReserved ? (basket.heldPrice ?? lamp.price) : this.products[0].price
      const totalPrice = basket.quantity * unitPrice
      return { data: { openBasket: { id, totalPrice, items: items(basket.quantity, basket.isReserved, unitPrice) }, openPayment } }
    }
    if (name === 'ReturnAddress' && this.noReturnAddress) return { errors: [{ message: 'Unexpected Execution Error' }], data: { returnAddress: null } }
    if (name === 'ReturnAddress') return { data: { returnAddress: 'Shop Returns, 1 Example Street, 12345 Example City' } }
    if (name === 'StockReminders') return { data: { stockReminders: this.reminders.includes(this.signedIn) ? [lamp.id] : [] } }
    const mine = this.orders.filter((order) => order.owner === this.signedIn)
    if (name === 'ActiveDiscount') {
      return { data: { activeDiscount: this.hasDiscount(this.signedIn) ? { title: '5% off next purchase', value: 0.05 } : null } }
    }
    // The newest first, like the API.
    return { data: { orders: mine.reverse().map((order) => ({ ...order, items: items(order.quantity), returns: this.returnsOf(order) })) } }
  }

  private returnsOf(order: FakeApi['orders'][number]) {
    return order.returns.map(({ id, quantity, status }) => ({
      id,
      status,
      createdAt: '2026-12-26T12:00:00Z',
      amount: (order.totalPrice * quantity) / order.quantity,
      items: [{ productId: lamp.id, productTitle: lamp.title, quantity }],
    }))
  }

  /** Every purchase gives one, and cancelling one that used none takes it back. */
  private hasDiscount(owner: string) {
    return this.orders.some((order) => order.owner === owner && !order.usedDiscount && !order.cancelledAt)
  }

  private change(request: string, body: Record<string, string>, params: URLSearchParams) {
    if (!this.signedIn && !/Account/.test(request)) return new Response(null, { status: 401 })
    const [, paymentId, end] = /^POST .*api\/Payment\/(.+)\/(check|stop)$/.exec(request) ?? []
    if (paymentId) {
      const payment = this.payments.find((payment) => payment.id === paymentId && payment.owner === this.signedIn)
      if (!payment) return Response.json({ detail: 'Payment not found.' }, { status: 404 })
      if (end === 'stop' && payment.atProvider === 'open') payment.atProvider = 'closed'
      this.settle(payment)
      const status = payment.status.toLowerCase().replace('_p', 'P') // notPaid in REST, NOT_PAID in GraphQL
      return Response.json({ status })
    }
    const [, orderId, step] = /^POST .*api\/Order\/(.+)\/(ship|cancel)$/.exec(request) ?? []
    if (orderId) {
      const order = this.orders.find((order) => order.id === orderId)!
      const allowed = this.signedIn === admin.email || (step === 'cancel' && this.signedIn === order.owner)
      if (!allowed) return new Response(null, { status: 403 })
      order[step === 'ship' ? 'shippedAt' : 'cancelledAt'] = '2026-12-24T12:00:00Z'
      if (step === 'cancel' && order.payment) order.payment.status = 'RETURNING'
      return new Response()
    }
    const [, returnedId, parcelId, action2] = /^POST .*api\/Order\/([^/]+)\/returns(?:\/(.+)\/(withdraw|close|arrive))?$/.exec(request) ?? []
    if (returnedId) return this.changeReturn(this.orders.find((order) => order.id === returnedId)!, parcelId, action2, body)
    if (/api\/Product\/lamp\/reminder$/.test(request)) return this.changeReminder(request.startsWith('PUT'))
    const [, id, action] = /api\/Product\/(\w+)(.*)$/.exec(request) ?? []
    if (id) return this.changeProduct(this.products.find((product) => product.id === id)!, action, body)
    const [, basketId] = /^PUT .*api\/Basket\/(.+)\/items\/lamp$/.exec(request) ?? []
    if (basketId) return this.changeQuantity(this.baskets[basketId], Number(body.quantity))
    switch (request) {
      case 'POST /backend/api/Account/register':
        this.accounts.push({ ...(body as typeof sara), emailConfirmed: false })
        this.signedIn = body.email
        this.sendLink('confirm-email', body.email)
        return Response.json({ id: body.email })
      case 'POST /backend/api/Account/login':
        if (!this.accounts.some((account) => account.email === body.email && account.password === body.password)) {
          return Response.json({ detail: 'Wrong email or password.' }, { status: 400 })
        }
        this.signedIn = body.email
        return new Response()
      case 'POST /backend/api/Account/send-confirmation':
        this.sendLink('confirm-email', this.signedIn!)
        return new Response()
      case 'POST /backend/api/Account/forgot-password':
        if (this.accounts.some((account) => account.email === body.email)) this.sendLink('reset-password', body.email)
        return new Response()
      case 'POST /backend/api/Account/confirm-email':
        return this.useLink('confirm-email', body, { emailConfirmed: true })
      case 'POST /backend/api/Account/reset-password':
        this.signedIn = null
        return this.useLink('reset-password', body, { emailConfirmed: true, password: body.password })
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
        const address = body.address as unknown as typeof home
        const open = this.payments.find((payment) => payment.basketId === body.basketId && payment.status === 'OPEN')
        const price = basket.isReserved ? (basket.heldPrice ?? lamp.price) : this.products[0].price
        const amount = open?.amount ?? basket.quantity * price * (this.hasDiscount(basket.owner) ? 0.95 : 1)
        if (Number(body.expectedTotal) !== amount) {
          return Response.json({ detail: 'The total has changed. Nothing was bought.' }, { status: 400 })
        }
        if (open) {
          open.address = address
          return Response.json({ paymentUrl: open.url })
        }
        if (amount === 0) {
          this.order(body.basketId, address, amount, null)
          return Response.json({ paymentUrl: null })
        }
        const id = `payment-${this.payments.length}`
        const url = `http://payments.test/pay/${id}`
        this.payments.push({ id, url, owner: basket.owner, basketId: body.basketId, status: 'OPEN', amount, address, atProvider: 'open' })
        basket.status = 'PAYING'
        return Response.json({ paymentUrl: url })
      }
      case 'POST /backend/api/Product':
        if (this.signedIn !== admin.email) return new Response(null, { status: 403 })
        this.products.push({ ...lamp, ...body, id: body.title })
        return Response.json({ id: body.title })
      default:
        throw new Error(`Unexpected request: ${request}`)
    }
  }

  /** Brings a payment to where the provider says it is. */
  private settle(payment: FakeApi['payments'][number]) {
    if (payment.status !== 'OPEN') return
    if (payment.atProvider === 'closed') {
      payment.status = 'NOT_PAID'
      this.baskets[payment.basketId].status = 'ACTIVE'
    }
    if (payment.atProvider !== 'paid') return
    if (payment.isRefused) {
      payment.status = 'RETURNING'
      this.baskets[payment.basketId].status = 'ACTIVE'
    } else {
      payment.status = 'COMPLETED'
      this.order(payment.basketId, payment.address!, payment.amount, payment)
    }
    payment.address = null
  }

  private order(basketId: string, address: typeof home, totalPrice: number, payment: FakeApi['orders'][number]['payment']) {
    const { owner, quantity } = this.baskets[basketId]
    const usedDiscount = this.hasDiscount(owner)
    this.baskets[basketId].status = 'COMPLETED'
    const n = this.orders.length
    const createdAt = `2026-12-${20 + n}T12:00:00Z`
    this.orders.push({ id: `order-${n}`, owner, quantity, createdAt, totalPrice, address, shippedAt: null, cancelledAt: null, usedDiscount, payment, returnableUntil: null, returns: [] })
  }

  private changeReturn(order: FakeApi['orders'][number], id: string | undefined, step: string, body: object) {
    const isAllowed = this.signedIn === (step === 'close' || step === 'arrive' ? admin.email : order.owner)
    if (!isAllowed) return new Response(null, { status: 403 })
    if (!id) {
      const quantity = (body as { items: { quantity: number }[] }).items[0]?.quantity ?? 0
      if (quantity === 0) return Response.json({ detail: 'Choose at least one item to return.' }, { status: 400 })
      const newId = `return-${order.returns.length}`
      order.returns.push({ id: newId, quantity, status: 'EXPECTED' })
      return Response.json({ id: newId })
    }
    if (step === 'arrive') this.received.push(body)
    const parcel = order.returns.find((parcel) => parcel.id === id)!
    parcel.status = { withdraw: 'WITHDRAWN', close: 'CLOSED', arrive: order.payment ? 'REFUNDING' : 'ARRIVED' }[step]!
    return new Response()
  }

  private changeReminder(wanted: boolean) {
    const account = this.accounts.find((account) => account.email === this.signedIn)!
    if (wanted && account.emailConfirmed === false) {
      return Response.json({ detail: 'Please confirm your email first. Then we can write to you.' }, { status: 400 })
    }
    this.reminders = this.reminders.filter((email) => email !== this.signedIn)
    if (wanted) this.reminders.push(account.email)
    return new Response()
  }

  private sendLink(page: string, account: string) {
    this.links.push({ page, account, token: `${this.links.length}+/=` })
  }

  private useLink(page: string, { accountId, token }: Record<string, string>, change: object) {
    const link = this.links.findIndex((link) => link.page === page && link.account === accountId && link.token === token)
    if (link < 0) return Response.json({ detail: 'This link is not valid any more. Please ask for a new one.' }, { status: 400 })
    this.links.splice(link, 1)
    Object.assign(this.accounts.find((account) => account.email === accountId)!, change)
    return new Response()
  }

  private changeQuantity(basket: FakeApi['baskets'][string], quantity: number) {
    const [product] = this.products
    const available = product.stock + (basket.isReserved ? basket.quantity : 0)
    if (quantity > basket.quantity) {
      if (quantity > available) {
        return Response.json({ detail: `You can have at most ${available} of Lamp.` }, { status: 400 })
      }
      basket.isReserved = true
      basket.heldPrice = product.price
    }
    if (basket.isReserved) product.stock = available - quantity
    basket.quantity = quantity
    return new Response()
  }

  private changeProduct(product: typeof lamp, action: string, body: object) {
    if (this.signedIn !== admin.email) return new Response(null, { status: 403 })
    if (action === '/change-stock') {
      const { change } = body as { change: number }
      if (product.stock + change < 0) {
        return Response.json({ detail: `There are only ${product.stock} in stock.` }, { status: 400 })
      }
      product.stock += change
    } else {
      Object.assign(product, body)
    }
    return new Response()
  }
}

/** The list item of a product on the "Manage" page. */
const row = async (title: string) => within((await screen.findByRole('heading', { name: title })).closest('li')!)

let api: FakeApi

beforeEach(() => {
  api = new FakeApi()
  vi.stubGlobal('fetch', vi.fn(api.fetch))
  vi.mocked(leaveTo).mockReset()
})

function open(path: string) {
  window.history.pushState(null, '', path)
  render(<App />)
  return userEvent.setup()
}

/** Holds back the answer to a change until the returned function is called. */
function holdBack(path: string) {
  let answer = () => {}
  const waiting = new Promise<void>((resolve) => (answer = resolve))
  vi.stubGlobal('fetch', async (...request: Parameters<typeof api.fetch>) => {
    if (request[0].endsWith(path)) await waiting
    return api.fetch(...request)
  })
  return answer
}

/** Holds back the list of orders until the returned function is called. */
function holdBackOrders() {
  let answer = () => {}
  const waiting = new Promise<void>((resolve) => (answer = resolve))
  vi.stubGlobal('fetch', async (...request: Parameters<typeof api.fetch>) => {
    if (request[1].body?.includes('query Orders ')) await waiting
    return api.fetch(...request)
  })
  return answer
}

function manage() {
  api.signedIn = admin.email
  return open('/manage')
}

const addButton = () => screen.findByRole('button', { name: 'Add Lamp to basket' })
const remindButton = () => screen.findByRole('button', { name: 'Email me when Lamp is back' })

/** Fills in the address, unless it is there from the last order, and goes on to the payment page. */
async function startPaying(user: ReturnType<typeof userEvent.setup>) {
  const name = await screen.findByLabelText<HTMLInputElement>('Name')
  if (!name.value) {
    await user.type(name, home.name)
    await user.type(screen.getByLabelText('Street and number'), home.street)
    await user.type(screen.getByLabelText('Postal code'), home.postalCode)
    await user.type(screen.getByLabelText('City'), home.city)
    await user.type(screen.getByLabelText('Country'), home.country)
  }
  await user.click(screen.getByRole('button', { name: /^Pay / }))
}

/** The payment that the customer is now sent to. */
async function sentToPay() {
  const payment = await waitFor(() => {
    const newest = api.payments.at(-1)
    expect(newest?.status).toBe('OPEN')
    expect(leaveTo).toHaveBeenLastCalledWith(newest!.url)
    return newest!
  })
  return payment
}

/** Opens the shop again where the provider sends the customer. */
function comeBack({ id }: { id: string }) {
  cleanup()
  return open(`/payment/${id}`)
}

async function pay(user: ReturnType<typeof userEvent.setup>) {
  await startPaying(user)
  const payment = await sentToPay()
  payment.atProvider = 'paid'
  comeBack(payment)
}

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
  await pay(user)
  expect(await screen.findByText(/You have a discount waiting: 5% off next purchase/)).toBeVisible()

  await buyLamp(user)
  expect(await screen.findByText('5% off next purchase')).toBeVisible()
  expect(screen.getByText('-$5.00')).toBeVisible()
  expect(screen.getByText('You pay').nextSibling).toHaveTextContent('$95.00')
  await pay(user)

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
  expect(screen.queryByRole('button', { name: 'Add Lamp to basket' })).not.toBeInTheDocument()
  expect(await remindButton()).toBeEnabled()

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
  await pay(user)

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

test('an abandoned basket can be bought after taking only what is left', async () => {
  abandonBasket(1)
  const user = open('/basket')
  expect(await screen.findByText('Only 1 left')).toBeVisible()

  await user.click(fewer())
  await user.click(await screen.findByRole('link', { name: 'Go to checkout' }))
  await pay(user)

  expect(await screen.findByText(/Purchase complete/)).toBeVisible()
  expect(api.orders[0].quantity).toBe(1)
})

/** A basket with reserved lamps for 100 each, next to the two lamps that are still in stock. */
function fillBasket(quantity: number) {
  api.baskets['basket-0'] = { owner: sara.email, quantity, status: 'ACTIVE', isReserved: true }
}

const fewer = () => screen.getByRole('button', { name: 'One fewer Lamp' })
const more = () => screen.getByRole('button', { name: 'One more Lamp' })
/** The number between the two buttons. */
const shownQuantity = () => fewer().nextSibling

test('− and + change how many are in the basket, but not to zero', async () => {
  fillBasket(1)
  const user = open('/basket')
  expect(await screen.findByText('1 × $100.00')).toBeVisible()
  expect(screen.queryByText(/today's price/)).not.toBeInTheDocument()
  expect(fewer()).toBeDisabled()

  await user.click(more())
  expect(await screen.findByText('2 × $100.00')).toBeVisible()
  expect(screen.getByText('Total').nextSibling).toHaveTextContent('$200.00')
  expect(screen.getByLabelText(', 2 in it')).toBeVisible()
  expect(api.products[0].stock).toBe(1)

  await user.click(fewer())
  expect(await screen.findByText('1 × $100.00')).toBeVisible()
  expect(fewer()).toBeDisabled()
  expect(api.products[0].stock).toBe(2)
})

test('quick clicks all count while the first one is still being saved', async () => {
  fillBasket(1)
  const user = open('/basket')
  await screen.findByText('1 × $100.00')
  const answer = holdBack('/items/lamp')

  await user.click(more())
  await user.click(more())
  expect(shownQuantity()).toHaveTextContent('3')
  expect(screen.getByText('1 × $100.00')).toBeVisible()
  answer()

  expect(await screen.findByText('3 × $100.00')).toBeVisible()
  expect(shownQuantity()).toHaveTextContent('3')
})

test('two clicks count even if they come before the page could change', async () => {
  fillBasket(1)
  open('/basket')
  await screen.findByText('1 × $100.00')

  fireEvent.click(more())
  fireEvent.click(more())

  expect(await screen.findByText('3 × $100.00')).toBeVisible()
})

test('asking for more than there is shows how many the customer can have', async () => {
  fillBasket(1)
  api.products[0].stock = 0
  const user = open('/basket')
  await screen.findByText('1 × $100.00')

  await user.click(more())

  expect(await screen.findByRole('alert')).toHaveTextContent('You can have at most 1 of Lamp.')
  await waitFor(() => expect(shownQuantity()).toHaveTextContent('1'))
  expect(api.baskets['basket-0'].quantity).toBe(1)
})

test('the basket says that adding more moves the item to a new price', async () => {
  fillBasket(2)
  api.products[0].price = 150
  const user = open('/basket')
  expect(await screen.findByText('2 × $100.00')).toBeVisible()
  const note = "Adding more changes all of them to today's price, $150.00."
  expect(screen.getByText(note)).toBeVisible()

  await user.click(fewer())
  expect(await screen.findByText('1 × $100.00')).toBeVisible()
  await user.click(more())

  expect(await screen.findByText('2 × $150.00')).toBeVisible()
  expect(screen.queryByText(note)).not.toBeInTheDocument()
})

test('a price that changes during checkout is shown before anything is bought', async () => {
  abandonBasket(2)
  const user = open('/checkout')
  expect((await screen.findByText('You pay')).nextSibling).toHaveTextContent('$200.00')
  api.products[0].price = 150

  await startPaying(user)

  expect(await screen.findByRole('alert')).toHaveTextContent('The total has changed. Nothing was bought.')
  await waitFor(() => expect(screen.getByText('You pay').nextSibling).toHaveTextContent('$300.00'))
  expect(screen.getByLabelText('Street and number')).toHaveValue(home.street)
  await pay(user)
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
  await pay(user)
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

  expect(await screen.findByText(/No products are on sale right now/)).toBeVisible()
  await screen.findByRole(email ? 'button' : 'link', { name: email ? 'Sign out' : 'Sign in' })
  expect(screen.queryByRole('button', { name: 'Add sample products' })).not.toBeInTheDocument()
})

test('an admin whose products are all off sale is led to them, not offered samples', async () => {
  api.products[0].isOnSale = false
  api.signedIn = admin.email
  const user = open('/')

  await user.click(await screen.findByRole('link', { name: 'Manage products' }))

  expect((await row('Lamp')).getByText('Off sale')).toBeVisible()
})

test('a shop whose products are all off sale does not offer the samples', async () => {
  api.products[0].isOnSale = false
  api.signedIn = admin.email
  open('/')

  expect(await screen.findByText('No products are on sale right now.')).toBeVisible()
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

test('too many requests are explained, and trying again works later', async () => {
  api.tooManyRequests = true
  const user = open('/')
  expect(await screen.findByRole('alert')).toHaveTextContent('Too many requests. Please try again in a minute.')

  api.tooManyRequests = false
  await user.click(screen.getByRole('button', { name: 'Try again' }))

  expect(await addButton()).toBeEnabled()
})

test('only the admin sees the way to the Manage page', async () => {
  api.signedIn = admin.email
  const user = open('/')
  await user.click(await screen.findByRole('link', { name: 'Manage' }))
  expect(await screen.findByRole('heading', { name: 'Manage products' })).toBeVisible()

  await user.click(screen.getByRole('button', { name: 'Sign out' }))

  await screen.findByRole('link', { name: 'Sign in' })
  expect(screen.queryByRole('link', { name: 'Manage' })).not.toBeInTheDocument()
})

test('a customer who opens the Manage page is told that it is for the admin', async () => {
  open('/manage')

  expect(await screen.findByText('Only an admin can open this page.')).toBeVisible()
  expect(screen.queryByRole('link', { name: 'Manage' })).not.toBeInTheDocument()
  expect(screen.queryByRole('button', { name: 'Add product' })).not.toBeInTheDocument()
})

test('an admin who has to sign in first gets to the Manage page afterwards', async () => {
  api.signedIn = null
  const user = open('/manage')
  await screen.findByRole('heading', { name: 'Sign in' })

  await signIn(user, admin)

  expect(await screen.findByRole('heading', { name: 'Manage products' })).toBeVisible()
})

test('the Manage page lists every product and the discounts so far', async () => {
  api.products.push({ ...lamp, id: 'fern', title: 'Fern', price: 19.9, stock: 0, isOnSale: false })
  manage()

  const fern = await row('Fern')
  expect(fern.getByText('$19.90')).toBeVisible()
  expect(fern.getByText('0 in stock')).toBeVisible()
  expect(fern.getByText('Off sale')).toBeVisible()
  expect((await row('Lamp')).queryByText('Off sale')).not.toBeInTheDocument()
  expect(await screen.findByText('$12.50')).toBeVisible()
})

test('the Manage page of an empty shop has no list', async () => {
  api.products = []
  manage()

  expect(await screen.findByText('The shop has no products yet.')).toBeVisible()
  expect(screen.queryByRole('list')).not.toBeInTheDocument()
})

test('an admin adds a product', async () => {
  const user = manage()
  await user.click(await screen.findByRole('button', { name: 'Add product' }))
  const form = within(screen.getByRole('dialog', { name: 'Add product' }))
  await user.type(form.getByLabelText('Title'), 'Fern')
  await user.type(form.getByLabelText('Description'), 'Likes shade')
  await user.type(form.getByLabelText('Picture address'), '/products/fern.svg')
  await user.type(form.getByLabelText('Price'), '19.90')
  await user.type(form.getByLabelText('Stock'), '12')
  await user.click(form.getByRole('button', { name: 'Save' }))

  expect(await screen.findByText('Fern is added.')).toBeVisible()
  expect((await row('Fern')).getByText('12 in stock')).toBeVisible()
  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
  expect(api.products[1]).toMatchObject({
    title: 'Fern',
    description: 'Likes shade',
    picture: '/products/fern.svg',
    price: 19.9,
    stock: 12,
  })
})

test('an admin edits a product, starting from what it has now', async () => {
  const user = manage()
  await user.click((await row('Lamp')).getByRole('button', { name: 'Edit Lamp' }))
  const form = within(screen.getByRole('dialog', { name: 'Edit Lamp' }))
  expect(form.getByLabelText('Description')).toHaveValue('Bright')
  expect(form.getByLabelText('Picture address')).toHaveValue('lamp.svg')
  // The stock is changed by an amount, because customers may be buying.
  expect(form.queryByLabelText('Stock')).not.toBeInTheDocument()

  await user.clear(form.getByLabelText('Price'))
  await user.type(form.getByLabelText('Price'), '120.5')
  const answer = holdBack('/api/Product/lamp')
  await user.click(form.getByRole('button', { name: 'Save' }))
  expect(await form.findByRole('button', { name: 'Saving…' })).toBeDisabled()
  answer()

  expect(await screen.findByText('Lamp is saved.')).toBeVisible()
  expect((await row('Lamp')).getByText('$120.50')).toBeVisible()
  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
  expect(screen.getByRole('button', { name: 'Edit Lamp' })).toHaveFocus()
  expect(api.products[0]).toEqual({ ...lamp, price: 120.5 })
})

test('a failed save keeps what was typed, and its error does not come back', async () => {
  const user = manage()
  await user.click((await row('Lamp')).getByRole('button', { name: 'Edit Lamp' }))
  const title = screen.getByLabelText('Title')
  await user.clear(title)
  await user.type(title, 'Desk lamp')
  api.failNext = { status: 409, detail: 'Someone else changed this.' }
  await user.click(screen.getByRole('button', { name: 'Save' }))

  expect(await within(screen.getByRole('dialog')).findByRole('alert')).toHaveTextContent('Someone else changed this.')
  expect(title).toHaveValue('Desk lamp')

  await user.click(screen.getByRole('button', { name: 'Cancel' }))
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  expect(api.products[0].title).toBe('Lamp')
  await user.click((await row('Lamp')).getByRole('button', { name: 'Edit Lamp' }))
  expect(screen.getByLabelText('Title')).toHaveValue('Lamp')
  expect(screen.queryByRole('alert')).not.toBeInTheDocument()
})

test('a reload that fails leaves the open form alone', async () => {
  const user = manage()
  await user.click((await row('Lamp')).getByRole('button', { name: 'Edit Lamp' }))
  await user.type(screen.getByLabelText('Title'), ' XL')

  api.down = true
  fireEvent(window, new Event('visibilitychange')) // coming back to the tab reloads the data

  expect(await screen.findByText(/The shop is not answering/)).toBeInTheDocument()
  expect(screen.getByLabelText('Title')).toHaveValue('Lamp XL')
})

test('a picture that did not load is tried again after its address changes', async () => {
  const user = manage()
  const lampRow = await row('Lamp')
  const picture = () => screen.getByRole('heading', { name: 'Lamp' }).closest('li')!.querySelector('img')
  fireEvent.error(picture()!)
  expect(picture()).toBeNull()

  await user.click(lampRow.getByRole('button', { name: 'Edit Lamp' }))
  await user.clear(screen.getByLabelText('Picture address'))
  await user.type(screen.getByLabelText('Picture address'), 'better.svg')
  await user.click(screen.getByRole('button', { name: 'Save' }))

  await screen.findByText('Lamp is saved.')
  expect(picture()).toHaveAttribute('src', 'better.svg')
})

test('a product without a picture shows the first letter of its title', async () => {
  api.products[0].picture = ''
  manage()

  const item = (await screen.findByRole('heading', { name: 'Lamp' })).closest('li')!
  expect(item.querySelector('.picture')).toHaveTextContent('L')
  expect(item.querySelector('img')).toBeNull()
})

test('an admin adds to the stock and removes from it, but not below zero', async () => {
  const user = manage()
  const lampRow = await row('Lamp')
  const amount = lampRow.getByLabelText('How many to add to or remove from the stock of Lamp')

  await user.type(amount, '10')
  await user.click(lampRow.getByRole('button', { name: 'Add stock for Lamp' }))
  expect(await lampRow.findByText('12 in stock')).toBeVisible()
  expect(amount).toHaveValue(null)

  await user.type(amount, '13')
  await user.click(lampRow.getByRole('button', { name: 'Remove stock for Lamp' }))
  expect(await screen.findByRole('alert')).toHaveTextContent('There are only 12 in stock.')
  expect(amount).toHaveValue(13)

  await user.clear(amount)
  await user.type(amount, '5')
  await user.click(lampRow.getByRole('button', { name: 'Remove stock for Lamp' }))
  expect(await lampRow.findByText('7 in stock')).toBeVisible()
  expect(screen.queryByRole('alert')).not.toBeInTheDocument()
})

test('an amount typed while the last one is being saved is kept', async () => {
  const user = manage()
  const lampRow = await row('Lamp')
  await user.click(lampRow.getByRole('button', { name: 'Take Lamp off sale' }))
  await screen.findByText('Lamp is off sale.')
  const amount = lampRow.getByLabelText('How many to add to or remove from the stock of Lamp')
  const answer = holdBack('/change-stock')

  await user.type(amount, '10')
  await user.click(lampRow.getByRole('button', { name: 'Add stock for Lamp' }))
  // The message of the change before must not show up again.
  expect(screen.queryByText('Lamp is off sale.')).not.toBeInTheDocument()
  await user.clear(amount)
  await user.type(amount, '3')
  answer()

  expect(await screen.findByText('10 added to the stock of Lamp.')).toBeVisible()
  expect(amount).toHaveValue(3)
})

test('an admin takes a product off sale and puts it back', async () => {
  api.products.push({ ...lamp, id: 'fern', title: 'Fern' })
  const user = manage()
  await user.click((await row('Lamp')).getByRole('button', { name: 'Take Lamp off sale' }))
  expect(await (await row('Lamp')).findByText('Off sale')).toBeVisible()

  await user.click(screen.getByRole('link', { name: 'Products' }))
  await screen.findByRole('heading', { name: 'Fern' })
  await waitFor(() => expect(screen.queryByRole('heading', { name: 'Lamp' })).not.toBeInTheDocument())

  await user.click(screen.getByRole('link', { name: 'Manage' }))
  await user.click((await row('Lamp')).getByRole('button', { name: 'Put Lamp back on sale' }))
  await waitFor(() => expect(screen.queryByText('Off sale')).not.toBeInTheDocument())
  await user.click(screen.getByRole('link', { name: 'Products' }))
  expect(await screen.findByRole('heading', { name: 'Lamp' })).toBeVisible()
})

test('a product has the same background in the shop and in the basket', async () => {
  const tile = async () =>
    (await screen.findByRole('heading', { name: 'Lamp' })).closest('li')!.querySelector('.picture')!.getAttribute('data-tile')
  const user = open('/')
  const inShop = await tile()
  expect(inShop).toMatch(/^[0-4]$/)

  await user.click(await addButton())
  await screen.findByText('Lamp is in your basket.')
  await user.click(screen.getByRole('link', { name: /^Basket/ }))
  await screen.findByRole('link', { name: 'Go to checkout' })
  expect(await tile()).toBe(inShop)
})

test('the welcome banner shows above products, but not in an empty shop', async () => {
  api.signedIn = null
  open('/')
  await addButton()
  expect(screen.getByText('Welcome to the shop')).toBeVisible()

  cleanup()
  api.products = []
  open('/')
  expect(await screen.findByText(/No products are on sale right now/)).toBeVisible()
  expect(screen.queryByText('Welcome to the shop')).not.toBeInTheDocument()
})

/** Opens the newest link from an email, like in a new tab. */
function openLink() {
  const { page, account, token } = api.links.at(-1)!
  cleanup()
  return open(`/${page}#account=${encodeURIComponent(account)}&token=${encodeURIComponent(token)}`)
}

async function askForPassword(email: string) {
  api.signedIn = null
  const user = open('/sign-in')
  await user.click(await screen.findByRole('link', { name: 'Forgot your password?' }))
  await user.type(await screen.findByLabelText('Email'), email)
  await user.click(screen.getByRole('button', { name: 'Send link' }))
  expect(await screen.findByText(new RegExp(`If ${email} has an account, a link is on its way`))).toBeVisible()
}

test('a customer who forgot their password chooses a new one and signs in with it', async () => {
  await askForPassword(sara.email)

  const user = openLink()
  await user.type(await screen.findByLabelText(/New password/), 'a new password')
  await user.click(screen.getByRole('button', { name: 'Save password' }))
  expect(await screen.findByText(/Your password is changed/)).toBeVisible()

  await user.click(within(screen.getByRole('main')).getByRole('link', { name: 'Sign in' }))
  await user.type(await screen.findByLabelText('Email'), sara.email)
  await user.type(screen.getByLabelText('Password'), 'a new password')
  await user.click(screen.getByRole('button', { name: 'Sign in' }))
  expect(await screen.findByText('Sara')).toBeVisible()
})

test('the page for a forgotten password says the same for an unknown email', async () => {
  await askForPassword('nobody@example.com')

  expect(api.links).toEqual([])
})

test('a link for a new password that was used already leads to a new one', async () => {
  await askForPassword(sara.email)
  const user = openLink()
  api.links = []
  await user.type(await screen.findByLabelText(/New password/), 'a new password')
  await user.click(screen.getByRole('button', { name: 'Save password' }))

  expect(await screen.findByText(/This link is not valid any more/)).toBeVisible()
  await user.click(screen.getByRole('link', { name: 'Ask for a new link' }))
  expect(await screen.findByRole('heading', { name: 'Forgot your password?' })).toBeVisible()
})

test.each(['/reset-password', '/confirm-email', '/confirm-email#account=sara'])('%s without a whole link says so', async (path) => {
  open(path)

  expect(await screen.findByText(/This link is not complete/)).toBeVisible()
  expect(screen.queryByRole('button', { name: /Save password|Confirm my email/ })).not.toBeInTheDocument()
})

test('a new customer is reminded to confirm their email until they do', async () => {
  api.signedIn = null
  const user = open('/register')
  await user.type(await screen.findByLabelText('First name'), 'Lena')
  await user.type(screen.getByLabelText('Email'), 'lena@example.com')
  await user.type(screen.getByLabelText('Password'), 'long enough')
  await user.click(screen.getByRole('button', { name: 'Create account' }))
  expect(await screen.findByText(/link we sent to lena@example.com/)).toBeVisible()
  expect(screen.getByText(/After that, you also get an email about every order/)).toBeVisible()
  expect(await addButton()).toBeEnabled()

  const later = openLink()
  await later.click(await screen.findByRole('button', { name: 'Confirm my email' }))
  expect(await screen.findByText(/your email is confirmed/)).toBeVisible()

  await later.click(screen.getByRole('link', { name: 'See the products' }))
  await addButton()
  expect(screen.queryByText(/link we sent to/)).not.toBeInTheDocument()
})

test('a customer asks for another link, and is told when it is too soon', async () => {
  api.accounts[0].emailConfirmed = false
  const user = open('/')
  api.failNext = { status: 400, detail: 'The last link is less than five minutes old.' }
  await user.click(await screen.findByRole('button', { name: 'Send it again' }))
  expect(await screen.findByText('The last link is less than five minutes old.')).toBeVisible()
  expect(api.links).toEqual([])

  await user.click(screen.getByRole('button', { name: 'Send it again' }))
  expect(await screen.findByText(/A new link is on its way/)).toBeVisible()
  expect(api.links).toHaveLength(1)
})

test('a used link for confirming offers another one', async () => {
  api.accounts[0].emailConfirmed = false
  api.links = [{ page: 'confirm-email', account: sara.email, token: 'old' }]
  const user = openLink()
  api.links = []
  await user.click(await screen.findByRole('button', { name: 'Confirm my email' }))

  expect(await screen.findByText(/This link is not valid any more/)).toBeVisible()
  await user.click(screen.getByRole('button', { name: 'Send it again' }))
  expect(await screen.findByText(/A new link is on its way/)).toBeVisible()
})

test.each([null, sara.email])('nobody else is asked to confirm an email: %s', async (email) => {
  api.signedIn = email
  open('/')
  await addButton()

  expect(screen.queryByRole('button', { name: 'Send it again' })).not.toBeInTheDocument()
})

test('checkout asks where to send the order, and remembers it for the next one', async () => {
  fillBasket(1)
  const user = open('/checkout')
  await user.click(await screen.findByRole('button', { name: 'Pay $100.00' }))
  expect(api.payments).toEqual([]) // the browser asks for the empty fields

  await pay(user)
  expect(await screen.findByText(/Purchase complete/)).toBeVisible()
  expect(api.orders[0].address).toEqual(home)

  await buyLamp(user)
  expect(await screen.findByLabelText('Name')).toHaveValue(home.name)
  await user.clear(screen.getByLabelText('City'))
  await user.type(screen.getByLabelText('City'), 'Toronto')
  await pay(user)
  await waitFor(() => expect(api.orders[1]?.address).toEqual({ ...home, city: 'Toronto' }))

  await buyLamp(user)
  expect(await screen.findByLabelText('City')).toHaveValue('Toronto')
})

/** Orders of one lamp each, the oldest first. */
function addOrders(...orders: Partial<FakeApi['orders'][number]>[]) {
  api.orders = orders.map((order, n) => ({
    id: `order-${n}`,
    owner: sara.email,
    createdAt: `2026-12-2${n}T12:00:00Z`,
    quantity: 1,
    totalPrice: 100,
    address: home,
    shippedAt: null,
    cancelledAt: null,
    usedDiscount: false,
    payment: null,
    returnableUntil: null,
    returns: [],
    ...order,
  }))
}

test('an older order without an address does not stop a purchase', async () => {
  addOrders({ address: null, shippedAt: '2026-12-20T12:00:00Z' })
  fillBasket(1)
  const user = open('/checkout')
  expect(await screen.findByLabelText('Name')).toHaveValue('')
  await pay(user)
  expect(await screen.findByText(/Purchase complete/)).toBeVisible()
})

test('customers see whether an order is shipped', async () => {
  addOrders({ address: null, shippedAt: '2026-12-24T12:00:00Z' }, {})
  open('/orders')

  const [newer, older] = await screen.findAllByRole('listitem')
  expect(within(newer).getByText('Preparing')).toBeVisible()
  expect(within(older).getByText(/^Shipped Dec 24, 2026/)).toBeVisible()
  expect(within(newer).getByText('To Sara Miller, 12 Lake Road, K1A 0B1 Ottawa, Canada')).toBeVisible()
  expect(within(older).queryByText(/^To /)).not.toBeInTheDocument()
})

test('the admin ships the orders of all customers', async () => {
  addOrders({}, { owner: omar.email, address: { ...home, name: 'Omar Haddad' }, quantity: 2 }, { shippedAt: '2026-12-23T12:00:00Z' })
  const user = manage()
  await user.click(await screen.findByRole('link', { name: 'Orders to send' }))

  const [first, second, ...others] = await screen.findAllByRole('listitem')
  expect(others).toEqual([])
  expect(within(first).getByText('Sara Miller')).toBeVisible()
  expect(within(second).getByText('Omar Haddad')).toBeVisible()
  expect(within(second).getByText('K1A 0B1 Ottawa')).toBeVisible()
  expect(within(second).getByText('2 × Lamp')).toBeVisible()

  await user.click(within(second).getByRole('button', { name: 'Mark order order-1 as shipped' }))
  expect(await screen.findByText('Order order-1 is marked as shipped.')).toBeVisible()
  await waitFor(() => expect(screen.getAllByRole('listitem')).toHaveLength(1))

  api.failNext = { status: 400, detail: 'This order is already shipped.' }
  await user.click(screen.getByRole('button', { name: 'Mark order order-0 as shipped' }))
  expect(await screen.findByRole('alert')).toHaveTextContent('This order is already shipped.')

  await user.click(screen.getByRole('button', { name: 'Mark order order-0 as shipped' }))
  expect(await screen.findByText('There is nothing to send.')).toBeVisible()
})

test('a customer can not open the orders to send', async () => {
  addOrders({ owner: omar.email })
  open('/manage/orders')
  expect(await screen.findByText('Only an admin can open this page.')).toBeVisible()
})

test('a customer cancels an order after confirming it', async () => {
  addOrders({})
  const user = open('/orders')
  await user.click(await screen.findByRole('button', { name: 'Cancel order order-0' }))
  const question = screen.getByRole('group', { name: 'Cancel order order-0?' })
  expect(question).toHaveTextContent("This can't be undone.")
  expect(question).toHaveTextContent('The 5% off your next purchase came with it and goes too.')

  // The first click changes nothing yet, and the safe answer has the focus.
  const keep = within(question).getByRole('button', { name: 'Keep it' })
  expect(keep).toHaveFocus()
  await user.click(keep)
  expect(api.orders[0].cancelledAt).toBeNull()
  expect(screen.getByRole('button', { name: 'Cancel order order-0' })).toHaveFocus()

  await user.click(screen.getByRole('button', { name: 'Cancel order order-0' }))
  await user.click(screen.getByRole('button', { name: 'Yes, cancel it' }))

  expect(await screen.findByText('Order order-0 is cancelled.')).toBeVisible()
  expect(await screen.findByText(/^Cancelled Dec 24, 2026/)).toBeVisible()
  expect(screen.queryByText('Preparing')).not.toBeInTheDocument()
  expect(screen.queryByRole('button', { name: /^Cancel order/ })).not.toBeInTheDocument()
})

test('a customer who cancels a paid order sees what happens to the money', async () => {
  addOrders({ payment: { status: 'COMPLETED', amount: 95 } })
  const user = open('/orders')
  expect(await screen.findByText('Paid')).toBeVisible()
  await user.click(screen.getByRole('button', { name: 'Cancel order order-0' }))
  expect(screen.getByRole('group')).toHaveTextContent('You get your $95.00 back.')
  await user.click(screen.getByRole('button', { name: 'Yes, cancel it' }))

  expect(await screen.findByText('Refund on its way')).toBeVisible()
  expect(screen.queryByText('Paid')).not.toBeInTheDocument()
})

test('a cancelled order says when the money is back', async () => {
  addOrders(
    { cancelledAt: '2026-12-24T12:00:00Z' },
    { cancelledAt: '2026-12-24T12:00:00Z', payment: { status: 'RETURNED', amount: 95 } },
  )
  open('/orders')

  const [paid, free] = await screen.findAllByRole('listitem') // the newest first
  expect(within(paid).getByText('Refunded $95.00')).toBeVisible()
  expect(within(free).queryByText(/refund/i)).not.toBeInTheDocument()
})

test('cancelling an order without a payment says nothing about money', async () => {
  addOrders({})
  const user = open('/orders')
  await user.click(await screen.findByRole('button', { name: 'Cancel order order-0' }))
  expect(screen.getByRole('group')).not.toHaveTextContent('$')
})

test('the admin sees that cancelling a paid order returns the money', async () => {
  addOrders({ owner: omar.email }, { owner: omar.email, payment: { status: 'COMPLETED', amount: 95 } })
  api.signedIn = admin.email
  const user = open('/manage/orders')
  await user.click(await screen.findByRole('button', { name: 'Cancel order order-1' }))
  expect(screen.getByRole('group', { name: 'Cancel order order-1?' })).toHaveTextContent('The customer gets $95.00 back.')
  await user.click(screen.getByRole('button', { name: 'Cancel order order-0' }))
  expect(screen.getByRole('group', { name: 'Cancel order order-0?' })).not.toHaveTextContent('$')
})

test('cancelling says nothing about the discount if it stays', async () => {
  addOrders({ usedDiscount: true })
  const user = open('/orders')
  await user.click(await screen.findByRole('button', { name: 'Cancel order order-0' }))
  expect(screen.getByRole('group')).not.toHaveTextContent('5%')
})

test('orders that are shipped or cancelled can not be cancelled', async () => {
  addOrders({ shippedAt: '2026-12-24T12:00:00Z' }, { cancelledAt: '2026-12-24T12:00:00Z' })
  open('/orders')
  expect(await screen.findAllByRole('listitem')).toHaveLength(2)
  expect(screen.queryByRole('button', { name: /^Cancel order/ })).not.toBeInTheDocument()
})

test('an order that is shipped while the customer decides stays', async () => {
  addOrders({})
  const user = open('/orders')
  await user.click(await screen.findByRole('button', { name: 'Cancel order order-0' }))
  api.orders[0].shippedAt = '2026-12-24T12:00:00Z'
  api.failNext = { status: 400, detail: "This order is already shipped and can't be cancelled." }
  await user.click(screen.getByRole('button', { name: 'Yes, cancel it' }))

  expect(await screen.findByRole('alert')).toHaveTextContent("This order is already shipped and can't be cancelled.")
  expect(await screen.findByText(/^Shipped Dec 24, 2026/)).toBeVisible()
})

test('the message about a waiting discount goes when its purchase is cancelled', async () => {
  fillBasket(1)
  const user = open('/checkout')
  await pay(user)
  expect(await screen.findByText(/You have a discount waiting/)).toBeVisible()

  await user.click(screen.getByRole('button', { name: 'Cancel order order-0' }))
  await user.click(screen.getByRole('button', { name: 'Yes, cancel it' }))

  await waitFor(() => expect(screen.queryByText(/You have a discount waiting/)).not.toBeInTheDocument())
  expect(screen.queryByText(/Purchase complete/)).not.toBeInTheDocument()
})

test('the admin cancels an order instead of sending it', async () => {
  addOrders({ owner: omar.email }, {})
  api.signedIn = admin.email
  const user = open('/manage/orders')
  await user.click(await screen.findByRole('button', { name: 'Cancel order order-0' }))
  const question = screen.getByRole('group', { name: 'Cancel order order-0?' })
  expect(question).toHaveTextContent("This can't be undone.")
  expect(question).not.toHaveTextContent('your next purchase')
  await user.click(screen.getByRole('button', { name: 'Yes, cancel it' }))

  expect(await screen.findByText('Order order-0 is cancelled.')).toBeVisible()
  await waitFor(() => expect(screen.getAllByRole('listitem')).toHaveLength(1))

  await user.click(screen.getByRole('button', { name: 'Mark order order-1 as shipped' }))
  expect(await screen.findByText('Order order-1 is marked as shipped.')).toBeVisible()
  expect(screen.queryByText('Order order-0 is cancelled.')).not.toBeInTheDocument()
})

test('a customer asks for an email about a sold-out product, and stops it again', async () => {
  api.products[0].stock = 0
  const user = open('/')

  await user.click(await remindButton())
  expect(await screen.findByText("We'll email you when it's back.")).toBeVisible()
  expect(api.reminders).toEqual([sara.email])
  expect(screen.queryByRole('button', { name: 'Email me when Lamp is back' })).not.toBeInTheDocument()

  await user.click(screen.getByRole('button', { name: 'Stop waiting for Lamp' }))
  expect(await remindButton()).toBeEnabled()
  expect(api.reminders).toEqual([])
})

test('a product in stock offers the basket and no email', async () => {
  api.reminders = [sara.email]
  open('/')

  expect(await addButton()).toBeEnabled()
  await screen.findByText('Sara')
  expect(screen.queryByRole('button', { name: /Email me/ })).not.toBeInTheDocument()
  expect(screen.queryByText(/We'll email you/)).not.toBeInTheDocument()
})

test('a visitor who wants an email signs in first, and then gets it', async () => {
  api.signedIn = null
  api.products[0].stock = 0
  const user = open('/')
  await user.click(await remindButton())
  expect(await screen.findByText('Sign in to get an email when Lamp is back.')).toBeVisible()
  expect(api.reminders).toEqual([])

  await signIn(user, sara)

  expect(await screen.findByText("We'll email you when it's back.")).toBeVisible()
  expect(api.reminders).toEqual([sara.email])
  expect(api.baskets).toEqual({})
  expect(screen.queryByText(/is in your basket/)).not.toBeInTheDocument()
})

test('a new customer who wants an email is told to confirm theirs first', async () => {
  api.signedIn = null
  api.products[0].stock = 0
  const user = open('/')
  await user.click(await remindButton())
  await user.click(await screen.findByRole('link', { name: 'Create an account' }))
  await user.type(await screen.findByLabelText('First name'), 'Mina')
  await user.type(screen.getByLabelText('Email'), 'mina@example.com')
  await user.type(screen.getByLabelText('Password'), 'long enough')
  await user.click(screen.getByRole('button', { name: 'Create account' }))

  expect(await screen.findByRole('alert')).toHaveTextContent('Please confirm your email first. Then we can write to you.')
  expect(await screen.findByText('Mina')).toBeVisible()
  expect(await remindButton()).toBeEnabled()
})

test('the newest result replaces the one before it', async () => {
  api.products.push({ ...lamp, id: 'mug', title: 'Mug', stock: 0 })
  const user = open('/')
  api.failNext = { status: 400, detail: 'Not enough stock.' }
  await user.click(await addButton())
  expect(await screen.findByRole('alert')).toHaveTextContent('Not enough stock.')

  api.failNext = { status: 400, detail: 'Mug is in stock.' }
  await user.click(screen.getByRole('button', { name: 'Email me when Mug is back' }))

  await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent('Mug is in stock.'))
})

test('a customer pays on the page of the provider, and then has the order', async () => {
  fillBasket(1)
  const user = open('/checkout')
  expect(await screen.findByText('This is a test shop. No real money moves.')).toBeVisible()

  await startPaying(user)
  const payment = await sentToPay()
  expect(screen.getByText('Taking you to the payment page…')).toBeVisible()
  expect(screen.queryByRole('button', { name: /^Pay / })).not.toBeInTheDocument()
  expect(api.orders).toEqual([])

  payment.atProvider = 'paid'
  comeBack(payment)

  expect(await screen.findByText(/Purchase complete/)).toBeVisible()
  expect(window.location.pathname).toBe('/orders')
  expect(within(await screen.findByRole('listitem')).getByText('Paid')).toBeVisible()
  expect(api.orders[0].address).toEqual(home)
  expect(screen.queryByLabelText(', 1 in it')).not.toBeInTheDocument()
})

test('a customer who comes back without paying can try again with the same address', async () => {
  fillBasket(1)
  const user = open('/checkout')
  await startPaying(user)
  const payment = await sentToPay()
  payment.atProvider = 'closed'
  comeBack(payment)

  expect(await screen.findByText('Nothing was bought.')).toBeVisible()
  expect(window.location.pathname).toBe('/checkout')
  expect(screen.getByLabelText('Name')).toHaveValue(home.name)
  expect(screen.getByLabelText('City')).toHaveValue(home.city)

  await pay(user)
  expect(await screen.findByText(/Purchase complete/)).toBeVisible()
  expect(screen.queryByText('Nothing was bought.')).not.toBeInTheDocument()
})

test('the address of an unpaid payment does not show for the next customer', async () => {
  addPayment({ status: 'NOT_PAID', atProvider: 'closed' })
  api.signedIn = omar.email
  api.baskets['basket-0'].owner = omar.email
  window.history.pushState({ usr: { notPaid: 'payment-0' } }, '', '/checkout')
  render(<App />)

  expect(await screen.findByLabelText('Name')).toHaveValue('')
})

test('the shop keeps asking while it does not know how a payment ended', async () => {
  vi.useFakeTimers({ shouldAdvanceTime: true })
  try {
    const payment = addPayment({ atProvider: 'unknown' })
    open('/payment/payment-0')
    expect(await screen.findByText("We're checking your payment…")).toBeVisible()
    expect(within(screen.getByRole('main')).getByRole('link', { name: 'Back to the basket' })).toHaveAttribute('href', '/basket')

    await vi.advanceTimersByTimeAsync(3000)
    expect(screen.getByText("We're checking your payment…")).toBeVisible()
    payment.atProvider = 'paid'
    await vi.advanceTimersByTimeAsync(3000)

    expect(await screen.findByText(/Purchase complete/)).toBeVisible()
  } finally {
    vi.useRealTimers()
  }
})

test('money that goes back is shown after paying and above the orders', async () => {
  const payment = addPayment({ atProvider: 'paid', isRefused: true })
  const text = "Your order couldn't be created. Your $100.00 is on its way back."
  const user = open('/payment/payment-0')
  expect(await screen.findByText(text)).toBeVisible()
  expect(window.location.pathname).toBe('/payment/payment-0')

  await user.click(screen.getByRole('link', { name: 'Orders' }))
  expect(await screen.findByText('You have not ordered anything yet.')).toBeVisible()
  expect(await screen.findByText(text)).toBeVisible()

  payment.status = 'RETURNED'
  await user.click(screen.getByRole('link', { name: 'Products' }))
  await user.click(screen.getByRole('link', { name: 'Orders' }))
  expect(await screen.findByText("Your order couldn't be created. Your $100.00 was returned.")).toBeVisible()
})

/** A payment of $100 for the lamp in the basket. It is not finished unless the test says otherwise. */
function addPayment(change: Partial<FakeApi['payments'][number]> = {}) {
  fillBasket(1)
  const id = `payment-${api.payments.length}`
  const payment = {
    id, url: `http://payments.test/pay/${id}`, owner: sara.email, basketId: 'basket-0', status: 'OPEN', amount: 100, address: home,
    atProvider: 'open' as const, ...change,
  }
  api.payments.push(payment)
  if (payment.status === 'OPEN') api.baskets['basket-0'].status = 'PAYING'
  return payment
}

test.each(['/basket', '/checkout'])('%s offers to continue an open payment, and nothing that changes the basket', async (path) => {
  addPayment()
  const user = open(path)
  expect(await screen.findByRole('heading', { name: "You're paying for this basket" })).toBeVisible()
  for (const name of ['One fewer Lamp', 'One more Lamp', 'Remove Lamp', /^Pay /]) {
    expect(screen.queryByRole('button', { name })).not.toBeInTheDocument()
  }
  expect(screen.queryByRole('link', { name: 'Go to checkout' })).not.toBeInTheDocument()

  await user.click(screen.getByRole('button', { name: 'Continue paying' }))

  await sentToPay()
  expect(api.payments).toHaveLength(1)
  expect(api.payments[0].address).toEqual(home)
  expect(await screen.findByText('Taking you to the payment page…')).toBeVisible()
})

test('a customer stops paying and can change the basket again', async () => {
  addPayment()
  const user = open('/basket')
  await user.click(await screen.findByRole('button', { name: 'Stop paying' }))

  await waitFor(() => expect(more()).toBeEnabled())
  expect(screen.getByRole('link', { name: 'Go to checkout' })).toBeVisible()
  expect(screen.queryByText("You're paying for this basket")).not.toBeInTheDocument()
})

test.each([
  ['Continue paying', 'Stop paying'],
  ['Stop paying', 'Continue paying'],
])('the error from "%s" goes when "%s" works', async (failing, working) => {
  addPayment()
  const user = open('/basket')
  api.failNext = { status: 503, detail: 'Payment is not available right now.' }
  await user.click(await screen.findByRole('button', { name: failing }))
  expect(await screen.findByRole('alert')).toBeVisible()

  await user.click(await screen.findByRole('button', { name: working }))
  await waitFor(() => expect(screen.queryByRole('alert')).not.toBeInTheDocument())
})

test('stopping on the checkout page keeps the address of a first purchase', async () => {
  addPayment()
  const user = open('/checkout')
  await user.click(await screen.findByRole('button', { name: 'Stop paying' }))

  expect(await screen.findByLabelText('Name')).toHaveValue(home.name)
  expect(screen.getByRole('button', { name: 'Pay $100.00' })).toBeEnabled()
})

test('stopping a payment that was just paid leads to the order', async () => {
  addPayment({ atProvider: 'paid' })
  const user = open('/basket')
  await user.click(await screen.findByRole('button', { name: 'Stop paying' }))

  expect(await screen.findByText(/Purchase complete/)).toBeVisible()
})

test('the old orders do not show next to a purchase that was just completed', async () => {
  addOrders({})
  addPayment({ atProvider: 'paid' })
  const user = open('/orders')
  await screen.findByRole('listitem') // the page has read the orders before
  await user.click(screen.getByRole('link', { name: /^Basket/ }))
  const answer = holdBackOrders()
  await user.click(await screen.findByRole('button', { name: 'Stop paying' }))

  expect(await screen.findByText(/Purchase complete/)).toBeVisible()
  expect(screen.queryByRole('listitem')).not.toBeInTheDocument()

  answer()
  expect(await screen.findAllByRole('listitem')).toHaveLength(2)
})

test.each([
  ['/basket', 'Continue paying'],
  ['/checkout', 'Continue paying'],
  ['/checkout', 'Pay $100.00'],
])('%s: when the browser does not load the payment page after "%s", the customer can try again or stop', async (path, name) => {
  if (name === 'Continue paying') addPayment()
  else {
    fillBasket(1)
    addOrders({ usedDiscount: true, cancelledAt: '2026-12-24T12:00:00Z' }) // the form has its address
  }
  const user = open(path)
  await user.click(await screen.findByRole('button', { name }))
  const { url } = await sentToPay()

  // In this test, the browser never leaves.
  await waitFor(() => expect(screen.getByRole('button', { name: 'Continue paying' })).toBeEnabled())
  expect(screen.getByText('Taking you to the payment page…')).toBeVisible()
  await user.click(screen.getByRole('button', { name: 'Continue paying' }))
  await waitFor(() => expect(vi.mocked(leaveTo).mock.calls).toEqual([[url], [url]]))
  expect(api.payments).toHaveLength(1)

  await waitFor(() => expect(screen.getByRole('button', { name: 'Stop paying' })).toBeEnabled())
  await user.click(screen.getByRole('button', { name: 'Stop paying' }))
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Stop paying' })).not.toBeInTheDocument())
  expect(screen.queryByText('Taking you to the payment page…')).not.toBeInTheDocument()
  expect(api.payments[0].status).toBe('NOT_PAID')
})

test.each(['/basket', '/checkout'])('%s keeps the open payment in place while it continues', async (path) => {
  addPayment()
  const user = open(path)
  const button = await screen.findByRole('button', { name: 'Continue paying' })
  const answer = holdBack('/backend/checkout')
  await user.click(button)

  expect(await screen.findByText('Taking you to the payment page…')).toBeVisible()
  expect(button).toBeVisible()
  expect(button).toBeDisabled()
  expect(screen.getByRole('button', { name: 'Stop paying' })).toBeDisabled()
  answer()
  await sentToPay()
})

test('the checkout does not say that it is leaving when the payment is over by now', async () => {
  fillBasket(1)
  const user = open('/checkout')
  await startPaying(user)
  const payment = await sentToPay()
  await screen.findByRole('button', { name: 'Stop paying' })

  // The browser stayed here, and the time to pay is over when the customer looks at this page again.
  payment.status = 'NOT_PAID'
  api.baskets['basket-0'].status = 'ACTIVE'
  fireEvent(window, new Event('visibilitychange'))

  expect(await screen.findByRole('button', { name: 'Pay $100.00' })).toBeEnabled()
  expect(screen.getByLabelText('Name')).toHaveValue(home.name)
  expect(screen.queryByText('Taking you to the payment page…')).not.toBeInTheDocument()
})

test.each(['/basket', '/checkout'])('%s says why a payment that is over can not continue', async (path) => {
  const payment = addPayment()
  const user = open(path)
  const button = await screen.findByRole('button', { name: 'Continue paying' })
  payment.status = 'NOT_PAID'
  api.baskets['basket-0'].status = 'ACTIVE'
  api.failNext = { status: 400, detail: 'The total has changed. Nothing was bought.' }
  await user.click(button)

  expect(await screen.findByRole('alert')).toHaveTextContent('The total has changed. Nothing was bought.')
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Continue paying' })).not.toBeInTheDocument())
  expect(screen.getByRole('alert')).toBeVisible()
})

test('a basket that costs nothing needs no payment', async () => {
  addOrders({ usedDiscount: true, cancelledAt: '2026-12-24T12:00:00Z' }) // the form has its address
  fillBasket(1)
  api.baskets['basket-0'].heldPrice = 0
  const user = open('/checkout')
  await user.click(await screen.findByRole('button', { name: 'Complete purchase' }))

  expect(await screen.findByText(/Purchase complete/)).toBeVisible()
  expect(leaveTo).not.toHaveBeenCalled()
  expect(screen.queryByText('Paid')).not.toBeInTheDocument()
})

test('checkout says when payment is not available, and keeps the address', async () => {
  const detail = 'Payment is not available right now. Nothing was bought.'
  fillBasket(1)
  const user = open('/checkout')
  await screen.findByLabelText('Name')
  api.failNext = { status: 503, detail }
  await startPaying(user)

  expect(await screen.findByRole('alert')).toHaveTextContent(detail)
  expect(screen.getByLabelText('City')).toHaveValue(home.city)
  await pay(user)
  expect(await screen.findByText(/Purchase complete/)).toBeVisible()
})

test('an unknown payment says so', async () => {
  open('/payment/payment-7')

  expect(await screen.findByRole('alert')).toHaveTextContent('Payment not found.')
  expect(within(screen.getByRole('main')).getByRole('link', { name: 'Back to the basket' })).toBeVisible()
})

test('a customer whose sign-in ended while paying signs in and then has the order', async () => {
  addPayment({ atProvider: 'paid' })
  api.signedIn = null
  const user = open('/payment/payment-0')
  await signIn(user, sara)

  expect(await screen.findByText(/Purchase complete/)).toBeVisible()
})

test('only paid orders that still count say so', async () => {
  const payment = { status: 'COMPLETED', amount: 100 }
  addOrders({}, { payment: { status: 'RETURNED', amount: 100 }, cancelledAt: '2026-12-24T12:00:00Z' }, { payment, shippedAt: '2026-12-24T12:00:00Z' }, { payment })
  open('/orders')

  const orders = await screen.findAllByRole('listitem') // the newest first
  expect(orders.map((order) => within(order).queryByText('Paid') !== null)).toEqual([true, true, false, false])
})

/** How often a query was sent, by its name. */
const timesRead = (name: string) => vi.mocked(fetch).mock.calls.filter(([, request]) => String(request?.body).includes(`query ${name}`)).length
const ordersRead = () => timesRead('Orders ')

test('a refund shows on the orders page by itself, and then the page stops asking', async () => {
  vi.useFakeTimers({ shouldAdvanceTime: true })
  try {
    const refund = { status: 'RETURNING', amount: 95 }
    addOrders({ payment: refund, cancelledAt: '2026-12-24T12:00:00Z' })
    open('/orders')
    expect(await screen.findByText('Refund on its way')).toBeVisible()

    // The list stays while the shop doesn't answer.
    api.down = true
    await vi.advanceTimersByTimeAsync(5000)
    expect(await screen.findByRole('alert')).toBeVisible()
    expect(screen.getByText('Refund on its way')).toBeVisible()

    api.down = false
    refund.status = 'RETURNED'
    await vi.advanceTimersByTimeAsync(5000)
    expect(await screen.findByText('Refunded $95.00')).toBeVisible()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()

    const before = ordersRead()
    await vi.advanceTimersByTimeAsync(20000)
    expect(ordersRead()).toBe(before)
  } finally {
    vi.useRealTimers()
  }
})

test('money of a payment without an order also shows by itself when it is back', async () => {
  vi.useFakeTimers({ shouldAdvanceTime: true })
  try {
    const payment = addPayment({ status: 'RETURNING', atProvider: 'paid' })
    open('/orders')
    expect(await screen.findByText(/Your \$100.00 is on its way back/)).toBeVisible()

    payment.status = 'RETURNED'
    await vi.advanceTimersByTimeAsync(5000)
    expect(await screen.findByText(/Your \$100.00 was returned/)).toBeVisible()
  } finally {
    vi.useRealTimers()
  }
})

test('the checkout does not keep asking for a refund', async () => {
  vi.useFakeTimers({ shouldAdvanceTime: true })
  try {
    addOrders({ payment: { status: 'RETURNING', amount: 95 }, cancelledAt: '2026-12-24T12:00:00Z' })
    fillBasket(1)
    open('/checkout')
    await screen.findByLabelText('Name')
    const before = ordersRead()
    expect(before).toBeGreaterThan(0)
    await vi.advanceTimersByTimeAsync(20000)
    expect(ordersRead()).toBe(before)
  } finally {
    vi.useRealTimers()
  }
})

test('the payment page shows by itself when the money is back, and then stops asking', async () => {
  vi.useFakeTimers({ shouldAdvanceTime: true })
  try {
    const payment = addPayment({ atProvider: 'paid', isRefused: true })
    open('/payment/payment-0')
    expect(await screen.findByText(/Your \$100.00 is on its way back/)).toBeVisible()

    // Nothing has changed yet, so the rest of the page isn't read again.
    const basketReads = timesRead('OpenBasket ')
    const paymentReads = timesRead('Payment(')
    await vi.advanceTimersByTimeAsync(5000)
    await waitFor(() => expect(timesRead('Payment(')).toBeGreaterThan(paymentReads))
    expect(timesRead('OpenBasket ')).toBe(basketReads)

    // The notice stays while the shop doesn't answer.
    api.down = true
    await vi.advanceTimersByTimeAsync(5000)
    expect(await screen.findByRole('alert')).toBeVisible()
    expect(screen.getByText(/Your \$100.00 is on its way back/)).toBeVisible()

    api.down = false
    payment.status = 'RETURNED'
    await vi.advanceTimersByTimeAsync(5000)
    expect(await screen.findByText(/Your \$100.00 was returned/)).toBeVisible()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()

    const before = timesRead('Payment(')
    await vi.advanceTimersByTimeAsync(20000)
    expect(timesRead('Payment(')).toBe(before)
  } finally {
    vi.useRealTimers()
  }
})

test.each(['RETURNING', 'RETURNED'])('the payment page of a cancelled order leads to the orders (%s)', async (status) => {
  const payment = addPayment({ status, atProvider: 'paid' })
  addOrders({ payment, cancelledAt: '2026-12-24T12:00:00Z' })
  open('/payment/payment-0')

  expect(await screen.findByText(status === 'RETURNED' ? 'Refunded $100.00' : 'Refund on its way')).toBeVisible()
  expect(window.location.pathname).toBe('/orders')
  expect(screen.queryByText(/Purchase complete/)).not.toBeInTheDocument()
})

/** Two lamps that Sara paid $190 for. They are here, and there is still time to return them. */
const shipped = (order: Partial<FakeApi['orders'][number]> = {}) => ({
  shippedAt: '2026-12-24T12:00:00Z',
  returnableUntil: new Date(Date.now() + 86_400_000).toISOString(),
  quantity: 2,
  totalPrice: 190,
  payment: { status: 'COMPLETED', amount: 190 },
  ...order,
})
const parcel = (status: string, quantity = 1) => ({ id: `return-${status}`, quantity, status })
const returnButton = () => screen.findByRole('button', { name: 'Return items of order order-0' })
const choose = async (user: ReturnType<typeof open>, quantity: string) => {
  const input = screen.getByRole('spinbutton', { name: /^Lamp/ })
  await user.clear(input)
  await user.type(input, quantity)
}

test('a customer returns part of an order', async () => {
  addOrders(shipped())
  const user = open('/orders')
  await user.click(await returnButton())
  const lamps = screen.getByRole('spinbutton', { name: 'Lamp, up to 2' })
  expect(lamps).toHaveValue(0)
  expect(lamps).toHaveFocus()
  expect(lamps).toHaveAttribute('min', '0')
  expect(lamps).toHaveAttribute('max', '2')

  await choose(user, '1')
  await user.click(screen.getByRole('button', { name: 'Return these items' }))

  expect(await screen.findByText('Return: 1 × Lamp, $95.00 back when it arrives')).toBeVisible()
  expect(await screen.findByText('Send it to: Shop Returns, 1 Example Street, 12345 Example City')).toBeVisible()
  expect(screen.queryByRole('spinbutton')).not.toBeInTheDocument()
  expect(screen.getByText('Paid')).toBeVisible()
  expect((await screen.findByText('Your return for order order-0 is registered.')).closest('[role=status]')).toBeVisible()

  await user.click(await returnButton())
  expect(screen.getByRole('spinbutton', { name: 'Lamp, up to 1' })).toHaveAttribute('max', '1')
})

test('a customer can ask again for the address for a return', async () => {
  addOrders(shipped({ returns: [parcel('EXPECTED')] }))
  api.noReturnAddress = true
  const user = open('/orders')
  const alert = await screen.findByRole('alert')
  expect(alert).toHaveTextContent("We can't show where to send it right now.")

  api.noReturnAddress = false
  await user.click(within(alert).getByRole('button', { name: 'Try again' }))

  expect(await screen.findByText('Send it to: Shop Returns, 1 Example Street, 12345 Example City')).toBeVisible()
  expect(screen.queryByRole('alert')).not.toBeInTheDocument()
})

test('a double click registers one return', async () => {
  addOrders(shipped())
  const user = open('/orders')
  await user.click(await returnButton())
  await choose(user, '1')

  const button = screen.getByRole('button', { name: 'Return these items' })
  fireEvent.click(button)
  fireEvent.click(button)

  expect(await screen.findByText(/^Return: 1 × Lamp/)).toBeVisible()
  await waitFor(() => expect(screen.queryByRole('spinbutton')).not.toBeInTheDocument())
  expect(api.orders[0].returns).toHaveLength(1)
})

test('a customer closes the form without returning anything', async () => {
  addOrders(shipped())
  const user = open('/orders')
  await user.click(await returnButton())
  await user.click(screen.getByRole('button', { name: 'Return these items' }))
  expect(await screen.findByRole('alert')).toHaveTextContent('Choose at least one item to return.')

  await user.click(screen.getByRole('button', { name: 'Keep everything' }))

  expect(screen.queryByRole('spinbutton')).not.toBeInTheDocument()
  expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  expect(await returnButton()).toHaveFocus()
  expect(api.orders[0].returns).toEqual([])
})

test('the form says what happens to the money and the discount', async () => {
  addOrders(shipped(), shipped({ usedDiscount: true, payment: null }))
  const user = open('/orders')
  await user.click(await returnButton())
  const form = screen.getByRole('form', { name: 'Return items of order order-0' })
  expect(form).toHaveTextContent('You get back what you paid for them when they arrive.')
  expect(form).toHaveTextContent('If you return everything, the 5% off your next purchase goes too.')

  await user.click(screen.getByRole('button', { name: 'Return items of order order-1' }))
  const other = screen.getByRole('form', { name: 'Return items of order order-1' })
  expect(other).not.toHaveTextContent('paid')
  expect(other).not.toHaveTextContent('5%')
})

test('a customer withdraws a return', async () => {
  addOrders(shipped({ returns: [parcel('EXPECTED', 2)] }))
  const user = open('/orders')
  await user.click(await screen.findByRole('button', { name: 'Withdraw return of 2 × Lamp from order order-0' }))

  expect(await screen.findByText('Withdrawn')).toBeVisible()
  expect((await screen.findByText('Your return for order order-0 is withdrawn.')).closest('[role=status]')).toBeVisible()
  expect(screen.queryByText(/^Send it to/)).not.toBeInTheDocument()
  await user.click(await returnButton())
  expect(screen.getByRole('spinbutton', { name: 'Lamp, up to 2' })).toBeVisible()
})

test('withdrawing asks first when the time for another return is over', async () => {
  addOrders(shipped({ returnableUntil: new Date(Date.now() - 1000).toISOString(), returns: [parcel('EXPECTED')] }))
  const user = open('/orders')
  await user.click(await screen.findByRole('button', { name: 'Withdraw return of 1 × Lamp from order order-0' }))
  expect(screen.getByRole('group')).toHaveTextContent("Withdraw this return? The time is over, so you can't return these items again.")
  expect(api.orders[0].returns[0].status).toBe('EXPECTED')

  await user.click(screen.getByRole('button', { name: 'Yes, withdraw it' }))
  expect(await screen.findByText('Withdrawn')).toBeVisible()
})

test('each status of a return says what happens to the money', async () => {
  addOrders(shipped({ quantity: 4, totalPrice: 380, returns: ['REFUNDING', 'REFUNDED', 'WITHDRAWN', 'CLOSED'].map((status) => parcel(status)) }))
  open('/orders')

  for (const text of ['Refund on its way', 'Refunded $95.00', 'Withdrawn', 'Closed by the shop']) {
    expect(await screen.findByText(text)).toBeVisible()
  }
  expect(screen.getAllByText('Return: 1 × Lamp')).toHaveLength(4)
  expect(screen.queryByRole('button', { name: /^Withdraw/ })).not.toBeInTheDocument()
})

test.each([
  ['without a payment', { payment: null }],
  ['for nothing', { totalPrice: 0 }],
])('a return without money says nothing about it: %s', async (_, order) => {
  addOrders(shipped({ ...order, returns: [parcel('EXPECTED'), parcel('ARRIVED')] }))
  open('/orders')

  expect(await screen.findByText('Not arrived yet')).toBeVisible()
  expect(screen.getByText('Arrived')).toBeVisible()
  for (const line of screen.getAllByText(/^Return: /)) expect(line).toHaveTextContent(/^Return: 1 × Lamp$/)
})

test('an order can be returned only while there is time and something left', async () => {
  addOrders(
    {},
    shipped({ returnableUntil: new Date(Date.now() - 1000).toISOString() }),
    shipped({ returns: [parcel('EXPECTED'), parcel('REFUNDED')] }),
    shipped({ returns: [parcel('EXPECTED'), parcel('CLOSED')] }),
  )
  open('/orders')
  await screen.findAllByRole('listitem')

  expect(screen.getAllByRole('button', { name: /^Return items/ }).map((button) => button.getAttribute('aria-label'))).toEqual([
    'Return items of order order-3',
  ])
})

test('a return that comes too late says so', async () => {
  addOrders(shipped(), shipped())
  const user = open('/orders')
  await user.click(await returnButton())
  await choose(user, '1')
  api.failNext = { status: 400, detail: 'The 30 days for returning this order are over.' }
  api.orders[0].returnableUntil = new Date(Date.now() - 1000).toISOString()
  await user.click(screen.getByRole('button', { name: 'Return these items' }))

  const [newer, older] = screen.getAllByRole('listitem')
  expect(await within(older).findByRole('alert')).toHaveTextContent('The 30 days for returning this order are over.')
  expect(within(newer).queryByRole('alert')).not.toBeInTheDocument()
  expect(within(older).getByRole('spinbutton')).toHaveValue(1)
  expect(api.orders[0].returns).toEqual([])
})

test('a refund of a return shows by itself', async () => {
  vi.useFakeTimers({ shouldAdvanceTime: true })
  try {
    addOrders(shipped({ returns: [parcel('REFUNDING')] }))
    open('/orders')
    expect(await screen.findByText('Refund on its way')).toBeVisible()

    api.orders[0].returns[0].status = 'REFUNDED'
    await vi.advanceTimersByTimeAsync(5000)
    expect(await screen.findByText('Refunded $95.00')).toBeVisible()

    const before = ordersRead()
    await vi.advanceTimersByTimeAsync(20000)
    expect(ordersRead()).toBe(before)
  } finally {
    vi.useRealTimers()
  }
})

test('the admin receives a return', async () => {
  addOrders(shipped({ owner: omar.email, returns: [parcel('EXPECTED', 2), parcel('WITHDRAWN')] }))
  const user = manage()
  await user.click(await screen.findByRole('link', { name: 'Returns' }))

  const [first, ...others] = await screen.findAllByRole('listitem')
  expect(others).toEqual([])
  expect(within(first).getByRole('heading', { name: 'Order order-0' })).toBeVisible()
  const sellable = within(first).getByRole('spinbutton', { name: '2 × Lamp, can be sold again:' })
  expect(sellable).toHaveValue(2)
  expect(sellable).toHaveAttribute('max', '2')

  await user.clear(sellable)
  await user.type(sellable, '0')
  const arrived = () => within(first).getByRole('button', { name: 'It has arrived: return for order order-0' })
  await user.click(arrived())
  const question = within(first).getByRole('group', { name: 'It has arrived: return for order order-0?' })
  expect(question).toHaveTextContent("Has everything arrived? This can't be undone.")
  await user.click(within(question).getByRole('button', { name: 'Not yet' }))
  expect(arrived()).toHaveFocus()
  expect(api.received).toEqual([])

  await user.click(arrived())
  await user.click(within(first).getByRole('button', { name: 'Yes, it has arrived' }))

  expect(await screen.findByText('No returns are on their way.')).toBeVisible()
  expect(screen.getByText('The return for order order-0 has arrived.')).toBeVisible()
  expect(api.received).toEqual([{ sellable: [{ productId: 'lamp', quantity: 0 }] }])
})

test('a return arrives only with numbers that are possible, and not by pressing Enter', async () => {
  addOrders(shipped({ returns: [parcel('EXPECTED', 2)] }))
  api.signedIn = admin.email
  const user = open('/manage/returns')
  const sellable = await screen.findByRole('spinbutton')
  await user.clear(sellable)
  await user.type(sellable, '1{Enter}')
  expect(api.received).toEqual([])

  await user.click(screen.getByRole('button', { name: /^It has arrived/ }))
  await user.clear(sellable)
  await user.type(sellable, '3')
  await user.click(screen.getByRole('button', { name: 'Yes, it has arrived' }))

  expect(api.received).toEqual([])
  expect(api.orders[0].returns[0].status).toBe('EXPECTED')
})

test('a return that was withdrawn a moment ago leaves the list with an explanation', async () => {
  addOrders(shipped({ returns: [parcel('EXPECTED')] }))
  api.signedIn = admin.email
  const user = open('/manage/returns')
  const button = await screen.findByRole('button', { name: /^It has arrived/ })
  api.orders[0].returns[0].status = 'WITHDRAWN'
  api.failNext = { status: 400, detail: 'This return is no longer expected.' }
  await user.click(button)
  await user.click(screen.getByRole('button', { name: 'Yes, it has arrived' }))

  expect(await screen.findByRole('alert')).toHaveTextContent('This return is no longer expected.')
  expect(await screen.findByText('No returns are on their way.')).toBeVisible()
})

test('the admin closes a return after confirming it', async () => {
  addOrders(shipped({ returns: [parcel('EXPECTED')] }))
  api.signedIn = admin.email
  const user = open('/manage/returns')
  await user.click(await screen.findByRole('button', { name: 'Close return for order order-0' }))
  const question = screen.getByRole('group', { name: 'Close return for order order-0?' })
  expect(question).toHaveTextContent('Close this return? The customer gets no money back.')
  await user.click(within(question).getByRole('button', { name: 'Keep it' }))
  expect(api.orders[0].returns[0].status).toBe('EXPECTED')

  await user.click(screen.getByRole('button', { name: 'Close return for order order-0' }))
  await user.click(screen.getByRole('button', { name: 'Yes, close it' }))

  expect(await screen.findByText('The return for order order-0 is closed.')).toBeVisible()
  expect(await screen.findByText('No returns are on their way.')).toBeVisible()
  expect(api.orders[0].returns[0].status).toBe('CLOSED')
})

test('a customer can not open the returns', async () => {
  addOrders(shipped({ returns: [parcel('EXPECTED')] }))
  open('/manage/returns')
  expect(await screen.findByText('Only an admin can open this page.')).toBeVisible()
})
