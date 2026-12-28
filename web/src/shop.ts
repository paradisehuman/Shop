import { QueryCache, QueryClient, useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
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

const MeQuery = graphql(`
  query Me {
    me {
      firstName
      email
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
          stock
          isOnSale
        }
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

const OrdersQuery = graphql(`
  query Orders {
    orders {
      id
      createdAt
      totalPrice
      items {
        productId
        productTitle
        unitPrice
        quantity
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

/** Reads something that belongs to the signed-in customer. The email in the key keeps customers apart. */
function useMine<T>(name: string, queryFn: () => Promise<T>) {
  const { data: me } = useMe()
  return useQuery({ queryKey: [name, me?.email], queryFn, enabled: !!me })
}

/** The open basket, or null if there is none. */
export const useBasket = () => useMine('basket', async () => (await query(BasketQuery, {})).openBasket ?? null)

/** The discount that the next checkout will use, or null if there is none. */
export const useDiscount = () => useMine('discount', async () => (await query(DiscountQuery, {})).activeDiscount ?? null)

export const useOrders = () => useMine('orders', async () => (await query(OrdersQuery, {})).orders ?? [])

export type ChosenProduct = { id: string; title: string }

type SignIn = {
  /** Only for a new account. */
  firstName?: string
  email: string
  password: string
  /** Added to the basket right after signing in. */
  product?: ChosenProduct
  /** The page to go to afterwards. */
  from?: string
}

export function useSignIn() {
  const client = useQueryClient()
  const navigate = useNavigate()
  return useMutation({
    scope,
    mutationFn: async ({ firstName, email, password, product }: SignIn) => {
      if (firstName === undefined) await change('POST', '/api/Account/login', { email, password })
      else await change('POST', '/api/Account/register', { firstName, email, password })

      if (!product) return null
      // The customer is signed in by now, so a problem with the item must not look like a failed sign-in.
      return addToBasket(product.id).then(
        () => ({ added: product.title }),
        (error: Error) => ({ notAdded: error.message }),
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

export const useAddToBasket = () => useChange(({ id }: ChosenProduct) => addToBasket(id))

export const useRemoveFromBasket = () =>
  useChange(async ({ basketId, productId }: { basketId: string; productId: string }) => {
    await change('DELETE', `/api/Basket?basketId=${basketId}&productId=${productId}`)
  })

export const useCheckout = () =>
  useChange(async (purchase: { basketId: string; expectedTotal: number }) => {
    await change('POST', '/checkout', purchase)
  })

export const useAddSampleProducts = () =>
  useChange(async () => {
    for (const product of sampleProducts) await change('POST', '/api/Product', product)
  })

/** Changes run one at a time: two quick clicks must not start two baskets. */
const scope = { id: 'shop' }

/** Runs a change, then reloads what is on screen. It also reloads after an error, which often means old data. */
function useChange<TInput = void>(mutationFn: (input: TInput) => Promise<void>) {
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
  const basketId = openBasket?.id ?? (await change('POST', '/api/Basket'))
  await change('PUT', '/api/Basket', { basketId, productId, quantity: 1 })
}

export const isNotSignedIn = (error: unknown) => error instanceof ApiError && error.notSignedIn
