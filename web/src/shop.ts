import { type Query, QueryCache, QueryClient, useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate } from 'react-router'
import { ApiError, change, query } from './api'
import { graphql } from './gql'
import { sampleProducts } from './sampleProducts'

const ProductsQuery = graphql(`
  query Products($after: String) {
    products(first: 12, after: $after) {
      nodes {
        id
        title
        description
        picture
        price
        stock
      }
      pageInfo {
        hasNextPage
        endCursor
      }
    }
  }
`)

const AllProductsQuery = graphql(`
  query AllProducts($after: String) {
    allProducts(first: 50, after: $after) {
      nodes {
        id
        title
        description
        picture
        price
        stock
        isOnSale
      }
      pageInfo {
        hasNextPage
        endCursor
      }
    }
  }
`)

const DiscountTotalQuery = graphql(`
  query DiscountTotal {
    discountTotal
  }
`)

const MeQuery = graphql(`
  query Me {
    me {
      firstName
      email
      emailConfirmed
      isAdmin
    }
  }
`)

const BasketQuery = graphql(`
  query OpenBasket {
    openBasket {
      id
      totalPrice
      items {
        quantity
        unitPrice
        isReserved
        product {
          id
          title
          picture
          price
          stock
          isOnSale
        }
      }
    }
    openPayment {
      id
      amount
      address {
        name
        street
        postalCode
        city
        country
      }
    }
  }
`)

const BasketIdQuery = graphql(`
  query OpenBasketId {
    openBasket {
      id
    }
  }
`)

const DiscountQuery = graphql(`
  query ActiveDiscount {
    activeDiscount {
      title
      value
    }
  }
`)

const PaymentQuery = graphql(`
  query Payment($id: UUID!) {
    payment(id: $id) {
      status
      amount
      hasOrder
      address {
        name
        street
        postalCode
        city
        country
      }
    }
  }
`)

const ReturnedPaymentsQuery = graphql(`
  query ReturnedPayments {
    returnedPayments {
      id
      status
      amount
    }
  }
`)

const StockRemindersQuery = graphql(`
  query StockReminders {
    stockReminders
  }
`)

const OrdersQuery = graphql(`
  query Orders {
    orders {
      id
      createdAt
      totalPrice
      shippedAt
      cancelledAt
      usedDiscount
      payment {
        status
        amount
      }
      address {
        name
        street
        postalCode
        city
        country
      }
      items {
        productId
        productTitle
        unitPrice
        quantity
      }
      returnableUntil
      returns {
        id
        status
        amount
        items {
          productId
          productTitle
          quantity
        }
      }
    }
  }
`)

const ReturnAddressQuery = graphql(`
  query ReturnAddress {
    returnAddress
  }
`)

const ReturnsToReceiveQuery = graphql(`
  query ReturnsToReceive($after: String) {
    returnsToReceive(first: 24, after: $after) {
      nodes {
        id
        orderId
        createdAt
        items {
          productId
          productTitle
          quantity
        }
      }
      pageInfo {
        hasNextPage
        endCursor
      }
    }
  }
`)

const OrdersToShipQuery = graphql(`
  query OrdersToShip($after: String) {
    ordersToShip(first: 24, after: $after) {
      nodes {
        id
        createdAt
        payment {
          amount
        }
        address {
          name
          street
          postalCode
          city
          country
        }
        items {
          productId
          productTitle
          quantity
        }
      }
      pageInfo {
        hasNextPage
        endCursor
      }
    }
  }
`)

export function createClient() {
  const client: QueryClient = new QueryClient({
    // Errors are shown with a "Try again" button, so there are no silent retries.
    defaultOptions: { queries: { retry: false } },
    queryCache: new QueryCache({
      // The sign-in has ended, so the pages that need one lead to the sign-in page.
      onError: (error) => {
        if (isNotSignedIn(error)) client.setQueryData(['me'], null)
      },
    }),
  })
  return client
}

/** The signed-in customer, or null. */
export function useMe() {
  return useQuery({ queryKey: ['me'], queryFn: async () => (await query(MeQuery, {})).me ?? null })
}

export function useProducts() {
  return useInfiniteQuery({
    queryKey: ['products'],
    queryFn: async ({ pageParam }) => {
      const { products } = await query(ProductsQuery, { after: pageParam })
      return { products: products?.nodes ?? [], next: products?.pageInfo.hasNextPage ? products.pageInfo.endCursor : null }
    },
    initialPageParam: null as string | null | undefined,
    getNextPageParam: (page) => page.next,
  })
}

/**
 * Reads something that belongs to the signed-in customer. The email in the key keeps customers apart.
 * It asks again while `isWaiting` says that a refund will change the answer.
 */
function useMine<T>(name: string, queryFn: () => Promise<T>, isWaiting?: (data: T) => boolean) {
  const { data: me } = useMe()
  return useQuery({
    queryKey: [name, me?.email],
    queryFn,
    enabled: !!me,
    refetchInterval: ({ state }) => (state.data !== undefined && isWaiting?.(state.data as T) ? refundInterval : false),
  })
}

/** The open basket, or null if there is none. With a payment, it can't be changed until that is finished or stopped. */
export const useBasket = () =>
  useMine('basket', async () => {
    const { openBasket, openPayment } = await query(BasketQuery, {})
    return openBasket ? { ...openBasket, payment: openPayment ?? null } : null
  })

/** The address of a payment that was not paid. Null without an ID, and for the payment of someone else. */
export const useUnpaidAddress = (paymentId?: string) =>
  useMine(`unpaidAddress ${paymentId}`, async () =>
    paymentId ? query(PaymentQuery, { id: paymentId }).then(({ payment }) => payment?.address ?? null, () => null) : null,
  )

/** Payments that gave no order. Their money went back or is on its way. */
export const useReturnedPayments = () =>
  useMine(
    'returnedPayments',
    async () => (await query(ReturnedPaymentsQuery, {})).returnedPayments ?? [],
    (payments) => payments.some(isReturning),
  )

/** Asks the shop how a payment ended, and again until it knows. If the money goes back, also until it has arrived. */
export function useCheckedPayment(id: string) {
  const client = useQueryClient()
  const { data: me } = useMe()
  const queryKey = ['checkedPayment', me?.email, id]
  return useQuery({
    queryKey,
    queryFn: async () => {
      await change('POST', `/api/Payment/${id}/check`)
      const { payment } = await query(PaymentQuery, { id })
      const last = client.getQueryData<typeof payment>(queryKey)
      if (payment?.status !== 'OPEN' && payment?.status !== last?.status) {
        // The basket and the orders are different now. The next page must not show the old ones first, so what is
        // not on screen is forgotten: `invalidateQueries` reloads only the rest.
        const others = { predicate: ({ queryKey }: Query) => queryKey[0] !== 'checkedPayment' }
        client.removeQueries({ type: 'inactive', ...others })
        await client.invalidateQueries(others)
      }
      return payment ?? null
    },
    refetchInterval: ({ state: { data } }) => (data?.status === 'OPEN' ? 3000 : data && isReturning(data) ? refundInterval : false),
    enabled: !!me,
  })
}

/** The discount that the next checkout will use, or null if there is none. */
export const useDiscount = () => useMine('discount', async () => (await query(DiscountQuery, {})).activeDiscount ?? null)

/** The IDs of the products that the customer gets an email about when they are back. */
export const useStockReminders = () =>
  useMine('stockReminders', async () => (await query(StockRemindersQuery, {})).stockReminders ?? [])

/** With `followRefunds`, it asks again until all refunds have arrived. */
export const useOrders = ({ followRefunds = false } = {}) =>
  useMine(
    'orders',
    async () => (await query(OrdersQuery, {})).orders ?? [],
    (orders) =>
      followRefunds &&
      orders.some(
        ({ payment, returns }) => (payment && isReturning(payment)) || returns.some(({ status }) => status === 'REFUNDING'),
      ),
  )

const isReturning = ({ status }: { status: string }) => status === 'RETURNING'

/** Five seconds, like the shop's job that sends the money back. */
const refundInterval = 5000

/** Every product, on sale or not. Only the admin can read them. */
export function useAllProducts() {
  const { data: me } = useMe()
  return useInfiniteQuery({
    queryKey: ['allProducts', me?.email],
    queryFn: async ({ pageParam }) => {
      const { allProducts } = await query(AllProductsQuery, { after: pageParam })
      const next = allProducts?.pageInfo.hasNextPage ? allProducts.pageInfo.endCursor : null
      return { products: allProducts?.nodes ?? [], next }
    },
    initialPageParam: null as string | null | undefined,
    getNextPageParam: (page) => page.next,
    enabled: !!me?.isAdmin,
  })
}

/** What the shop still has to send, for all customers. Only the admin can read it. */
export function useOrdersToShip() {
  const { data: me } = useMe()
  return useInfiniteQuery({
    queryKey: ['ordersToShip', me?.email],
    queryFn: async ({ pageParam }) => {
      const { ordersToShip } = await query(OrdersToShipQuery, { after: pageParam })
      const next = ordersToShip?.pageInfo.hasNextPage ? ordersToShip.pageInfo.endCursor : null
      return { orders: ordersToShip?.nodes ?? [], next }
    },
    initialPageParam: null as string | null | undefined,
    getNextPageParam: (page) => page.next,
    enabled: !!me?.isAdmin,
  })
}

/** The parcels that customers send back, for all customers. Only the admin can read it. */
export function useReturnsToReceive() {
  const { data: me } = useMe()
  return useInfiniteQuery({
    queryKey: ['returnsToReceive', me?.email],
    queryFn: async ({ pageParam }) => {
      const { returnsToReceive } = await query(ReturnsToReceiveQuery, { after: pageParam })
      const next = returnsToReceive?.pageInfo.hasNextPage ? returnsToReceive.pageInfo.endCursor : null
      return { returns: returnsToReceive?.nodes ?? [], next }
    },
    initialPageParam: null as string | null | undefined,
    getNextPageParam: (page) => page.next,
    enabled: !!me?.isAdmin,
  })
}

/** Where customers send their returns. */
export const useReturnAddress = () =>
  useQuery({ queryKey: ['returnAddress'], queryFn: async () => (await query(ReturnAddressQuery, {})).returnAddress ?? null })

/** The total of all discounts so far. Only the admin can read it. */
export const useDiscountTotal = () =>
  useMine('discountTotal', async () => (await query(DiscountTotalQuery, {})).discountTotal ?? 0)

export type ChosenProduct = { id: string; title: string }

type SignIn = {
  /** Only for a new account. */
  firstName?: string
  email: string
  password: string
  /** Added to the basket right after signing in. */
  product?: ChosenProduct
  /** Asks for an email when the product is back, instead of adding it. */
  remind?: boolean
  /** The page to go to afterwards. */
  from?: string
}

export function useSignIn() {
  const client = useQueryClient()
  const navigate = useNavigate()
  return useMutation({
    scope,
    mutationFn: async ({ firstName, email, password, product, remind }: SignIn) => {
      if (firstName === undefined) await change('POST', '/api/Account/login', { email, password })
      else await change('POST', '/api/Account/register', { firstName, email, password })

      if (!product) return null
      // The customer is signed in by now, so a problem with the item must not look like a failed sign-in.
      return (remind ? changeReminder(product.id, true) : addToBasket(product.id)).then(
        () => (remind ? { reminded: product.title } : { added: product.title }),
        (error: Error) => ({ failed: error.message }),
      )
    },
    onSuccess: (state, { from }) => {
      navigate(from ?? '/', { replace: true, state })
      client.resetQueries()
    },
  })
}

export function useSignOut() {
  const client = useQueryClient()
  const navigate = useNavigate()
  return useMutation({
    scope,
    mutationFn: () => change('POST', '/api/Account/logout'),
    onSuccess: () => {
      navigate('/')
      client.resetQueries()
    },
  })
}

/** Sends the signed-in customer another link that confirms their email. */
export const useSendConfirmation = () =>
  useChange(async () => {
    await change('POST', '/api/Account/send-confirmation')
  })

type EmailedLink = { accountId: string; token: string }

export const useConfirmEmail = () =>
  useChange(async (link: EmailedLink) => {
    await change('POST', '/api/Account/confirm-email', link)
  })

export const useForgotPassword = () =>
  useChange(async (email: string) => {
    await change('POST', '/api/Account/forgot-password', { email })
  })

export const useResetPassword = () =>
  useChange(async (input: EmailedLink & { password: string }) => {
    await change('POST', '/api/Account/reset-password', input)
  })

export const useAddToBasket = () => useChange(({ id }: ChosenProduct) => addToBasket(id))

export const useChangeReminder = () =>
  useChange(({ id, wanted }: ChosenProduct & { wanted: boolean }) => changeReminder(id, wanted))

export const useRemoveFromBasket = () =>
  useChange(async ({ basketId, productId }: { basketId: string; productId: string }) => {
    await change('DELETE', `/api/Basket?basketId=${basketId}&productId=${productId}`)
  })

/** Sends the new number and not a change, so a click that arrives twice counts once. */
export const useChangeQuantity = () =>
  useChange(async ({ basketId, productId, quantity }: { basketId: string; productId: string; quantity: number }) => {
    await change('PUT', `/api/Basket/${basketId}/items/${productId}`, { quantity })
  })

export type Address = { name: string; street: string; postalCode: string; city: string; country: string }

/** Gives the address of the payment page, or null if there is nothing to pay. Also continues an open payment. */
export const useCheckout = () =>
  useChange(async (purchase: { basketId: string; address: Address; expectedTotal: number }) => {
    const { paymentUrl } = await change<{ paymentUrl: string | null }>('POST', '/checkout', purchase)
    return paymentUrl
  })

/** Gives the status that the payment has now: it may have been paid a moment before. */
export const useStopPaying = () =>
  useChange(async (paymentId: string) => {
    const { status } = await change<{ status: string }>('POST', `/api/Payment/${paymentId}/stop`)
    return status
  })

/** Only the admin can ship. As one hook, it has one result to show at a time. */
export const useChangeOrder = () =>
  useChange(async ({ id, type }: { id: string; type: 'ship' | 'cancel' }) => {
    await change('POST', `/api/Order/${id}/${type}`)
  })

export type ReturnChange =
  | { type: 'register'; orderId: string; items: { productId: string; quantity: number }[] }
  | { type: 'withdraw' | 'close'; orderId: string; id: string }
  /** The parcel is here. Only what can be sold again goes back into stock. */
  | { type: 'arrive'; orderId: string; id: string; sellable: { productId: string; quantity: number }[] }

/** Only the admin can close and receive returns. As one hook, it has one result to show at a time. */
export const useChangeReturn = () =>
  useChange(async (input: ReturnChange) => {
    const path = `/api/Order/${input.orderId}/returns`
    switch (input.type) {
      case 'register':
        await change('POST', path, { items: input.items })
        break
      case 'arrive':
        await change('POST', `${path}/${input.id}/arrive`, { sellable: input.sellable })
        break
      default:
        await change('POST', `${path}/${input.id}/${input.type}`)
    }
  })

export const useAddSampleProducts = () =>
  useChange(async () => {
    for (const product of sampleProducts) await change('POST', '/api/Product', product)
  })

type ProductDetails = { title: string; description: string; picture: string; price: number }

export type ManagedProduct = ProductDetails & { id: string; stock: number; isOnSale: boolean }

export type ProductChange =
  | { type: 'add'; product: ProductDetails & { stock: number } }
  | { type: 'edit'; id: string; product: ProductDetails }
  /** Adds to the stock, or takes away from it if the change is negative. */
  | { type: 'stock'; id: string; title: string; change: number }
  | { type: 'sale'; id: string; title: string; isOnSale: boolean }

/** Everything the admin can do with a product. As one hook, it has one result to show at a time. */
export const useChangeProduct = () =>
  useChange(async (input: ProductChange) => {
    switch (input.type) {
      case 'add':
        await change('POST', '/api/Product', input.product)
        break
      case 'edit':
        await change('PUT', `/api/Product/${input.id}`, input.product)
        break
      case 'stock':
        await change('POST', `/api/Product/${input.id}/change-stock`, { change: input.change })
        break
      case 'sale':
        await change('PUT', `/api/Product/${input.id}/on-sale`, { isOnSale: input.isOnSale })
    }
  })

/** Changes run one at a time: two quick clicks must not start two baskets. */
const scope = { id: 'shop' }

/** Runs a change, then reloads what is on screen. It also reloads after an error, which often means old data. */
function useChange<TInput = void, TResult = void>(mutationFn: (input: TInput) => Promise<TResult>) {
  const client = useQueryClient()
  return useMutation({
    mutationFn,
    scope,
    onSettled: () => client.invalidateQueries(),
  })
}

async function addToBasket(productId: string) {
  // Asks again instead of using the basket on screen, which may have been bought on another device.
  const { openBasket } = await query(BasketIdQuery, {})
  const basketId = openBasket?.id ?? (await change<{ id: string }>('POST', '/api/Basket')).id
  await change('PUT', '/api/Basket', { basketId, productId, quantity: 1 })
}

/** An email for when a sold-out product is back. */
async function changeReminder(productId: string, wanted: boolean) {
  await change(wanted ? 'PUT' : 'DELETE', `/api/Product/${productId}/reminder`)
}

export const isNotSignedIn = (error: unknown) => error instanceof ApiError && error.notSignedIn
