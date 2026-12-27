import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ApiError, change, query } from './api'
import { graphql } from './gql'
import { sampleProducts } from './sampleProducts'
import { getId, setId, useId } from './session'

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

const BasketQuery = graphql(`
  query Basket($id: UUID!) {
    basket(id: $id) {
      status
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
        }
      }
    }
  }
`)

const DiscountQuery = graphql(`
  query ActiveDiscount($customerId: UUID!) {
    activeDiscount(customerId: $customerId) {
      title
      value
    }
  }
`)

const OrdersQuery = graphql(`
  query Orders($customerId: UUID!) {
    orders(customerId: $customerId) {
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

/** The open basket, or null if there is none. */
export function useBasket() {
  const id = useId('basketId')
  return useQuery({
    queryKey: ['basket', id],
    queryFn: async () => {
      if (!id) return null
      const basket = await query(BasketQuery, { id }).then((data) => data.basket, nullIfNotFound)
      if (basket?.status === 'ACTIVE') return basket

      // Bought in another tab, or the database was reset.
      if (getId('basketId') === id) setId('basketId', null)
      return null
    },
  })
}

/** The discount that the next checkout will use, or null if there is none. */
export function useDiscount() {
  const customerId = useId('customerId')
  return useQuery({
    queryKey: ['discount', customerId],
    queryFn: async () =>
      customerId ? ((await query(DiscountQuery, { customerId })).activeDiscount ?? null) : null,
  })
}

export function useOrders() {
  const customerId = useId('customerId')
  return useQuery({
    queryKey: ['orders', customerId],
    queryFn: async () =>
      customerId ? ((await query(OrdersQuery, { customerId }).then((data) => data.orders, nullIfNotFound)) ?? []) : [],
  })
}

export const useAddToBasket = () =>
  useChange(async (productId: string) => {
    const basketId = getId('basketId') ?? (await startBasket())
    await change('PUT', '/api/Basket', { basketId, productId, quantity: 1 })
  })

export const useRemoveFromBasket = () =>
  useChange(async (productId: string) => {
    await change('DELETE', `/api/Basket?basketId=${getId('basketId')}&productId=${productId}`)
  })

export const useCheckout = () =>
  useChange(async () => {
    await change('POST', '/checkout', { basketId: getId('basketId'), customerId: getId('customerId') })
    setId('basketId', null)
  })

export const useAddSampleProducts = () =>
  useChange(async () => {
    for (const product of sampleProducts) await change('POST', '/api/Product', product)
  })

/** Runs a change, then reloads what is on screen. It also reloads after an error, which often means old data. */
function useChange<TInput = void>(mutationFn: (input: TInput) => Promise<void>) {
  const client = useQueryClient()
  return useMutation({
    mutationFn,
    // One at a time: two quick clicks must not start two baskets.
    scope: { id: 'shop' },
    onSettled: () => client.invalidateQueries(),
  })
}

async function startBasket() {
  const customerId = getId('customerId') ?? (await createCustomer())
  const basketId = await change('POST', '/api/Basket', { customerId }).catch(async (error) => {
    if (!(error instanceof ApiError && error.notFound)) throw error
    // The database was reset, so this customer is gone.
    return change('POST', '/api/Basket', { customerId: await createCustomer() })
  })
  setId('basketId', basketId)
  return basketId
}

async function createCustomer() {
  const id = await change('POST', '/api/Customer', { firstName: 'Demo' })
  setId('customerId', id)
  return id
}

function nullIfNotFound(error: unknown) {
  if (error instanceof ApiError && error.notFound) return null
  throw error
}
