import { dateTime } from '../dates'
import { money } from '../money'
import { CancelOrder, numberOf, OrderChangeResult } from '../orders'
import { useChangeOrder, useOrdersToShip } from '../shop'
import { LoadError, Loading } from '../ui'

/** For the admin: what to send, and where. */
export function OrdersToShipPage() {
  const { data, error, refetch, hasNextPage, fetchNextPage, isFetchingNextPage } = useOrdersToShip()
  const change = useChangeOrder()
  const orders = data?.pages.flatMap((page) => page.orders)

  return (
    <>
      <title>Orders to send · Shop</title>
      <h1>Orders to send</h1>
      {error && <LoadError error={error} onRetry={refetch} />}
      {!orders && !error && <Loading />}
      {orders?.length === 0 && <p>There is nothing to send.</p>}
      {!!orders?.length && (
        <ul className="orders">
          {orders.map(({ id, createdAt, address, items, payment }) => {
            const number = numberOf(id)
            return (
              <li key={id} className="card">
                <div>
                  <h2>
                    Order <code>{number}</code>
                  </h2>
                  <time className="muted" dateTime={createdAt}>
                    {dateTime(createdAt)}
                  </time>
                </div>
                <div>
                  {items.map((item) => (
                    <p key={item.productId}>
                      {item.quantity} × {item.productTitle}
                    </p>
                  ))}
                </div>
                {address && (
                  <address>
                    <p>{address.name}</p>
                    <p>{address.street}</p>
                    <p>
                      {address.postalCode} {address.city}
                    </p>
                    <p>{address.country}</p>
                  </address>
                )}
                <button
                  type="button"
                  disabled={change.isPending}
                  aria-label={`Mark order ${number} as shipped`}
                  onClick={() => change.mutate({ id, type: 'ship' })}
                >
                  Mark as shipped
                </button>
                <CancelOrder
                  id={id}
                  note={payment ? `The customer gets ${money(payment.amount)} back.` : undefined}
                  change={change}
                />
              </li>
            )
          })}
        </ul>
      )}
      {hasNextPage && (
        <button type="button" className="secondary" disabled={isFetchingNextPage} onClick={() => fetchNextPage()}>
          {isFetchingNextPage ? 'Loading…' : 'Show more'}
        </button>
      )}
      <OrderChangeResult change={change} />
    </>
  )
}
