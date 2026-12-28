import { dateTime } from '../dates'
import { useOrdersToShip, useShip } from '../shop'
import { ChangeError, LoadError, Loading } from '../ui'

/** For the admin: what to send, and where. */
export function OrdersToShipPage() {
  const { data, error, refetch, hasNextPage, fetchNextPage, isFetchingNextPage } = useOrdersToShip()
  const ship = useShip()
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
          {orders.map(({ id, createdAt, address, items }) => {
            const number = id.slice(0, 8)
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
                  disabled={ship.isPending}
                  aria-label={`Mark order ${number} as shipped`}
                  onClick={() => ship.mutate({ id, number })}
                >
                  Mark as shipped
                </button>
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
      <div className="toast">
        <ChangeError error={ship.error} />
        <div role="status">
          {ship.isSuccess && (
            // The key restarts the fade after another order.
            <p key={ship.submittedAt} className="notice fades">
              Order {ship.variables.number} is marked as shipped.
            </p>
          )}
        </div>
      </div>
    </>
  )
}
