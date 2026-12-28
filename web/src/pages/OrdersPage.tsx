import { Link, useLocation } from 'react-router'
import { dateTime } from '../dates'
import { money } from '../money'
import { useDiscount, useOrders } from '../shop'
import { LoadError, Loading } from '../ui'

export function OrdersPage() {
  const { data: orders, error, refetch } = useOrders()
  const { data: discount } = useDiscount()
  const purchased = useLocation().state?.purchased

  return (
    <>
      <title>Orders · Shop</title>
      <h1>Orders</h1>
      {purchased && (
        <p className="notice" role="status">
          Purchase complete.{discount && ` You have a discount waiting: ${discount.title}.`}
        </p>
      )}
      {error ? (
        <LoadError error={error} onRetry={refetch} />
      ) : !orders ? (
        <Loading />
      ) : orders.length === 0 ? (
        <div className="empty">
          <p>You have not ordered anything yet.</p>
          <Link to="/" className="button">
            See the products
          </Link>
        </div>
      ) : (
        <ul className="orders">
          {orders.map((order) => {
            const to = order.address
            const fullPrice = order.items.reduce((sum, item) => sum + item.unitPrice * item.quantity, 0)
            return (
              <li key={order.id} className="card">
                <div>
                  <h2>
                    Order <code>{order.id.slice(0, 8)}</code>
                  </h2>
                  <time className="muted" dateTime={order.createdAt}>
                    {dateTime(order.createdAt)}
                  </time>
                  <p className="label">{order.shippedAt ? `Shipped ${dateTime(order.shippedAt)}` : 'Preparing'}</p>
                </div>
                <dl>
                  {order.items.map((item) => (
                    <div key={item.productId}>
                      <dt>
                        {item.quantity} × {item.productTitle}
                      </dt>
                      <dd>{money(item.unitPrice * item.quantity)}</dd>
                    </div>
                  ))}
                  {fullPrice - order.totalPrice >= 0.005 && (
                    <div className="discount">
                      <dt>Discount</dt>
                      <dd>{money(order.totalPrice - fullPrice)}</dd>
                    </div>
                  )}
                  <div className="sum">
                    <dt>Total</dt>
                    <dd>{money(order.totalPrice)}</dd>
                  </div>
                </dl>
                {to && (
                  <p className="muted">
                    To {to.name}, {to.street}, {to.postalCode} {to.city}, {to.country}
                  </p>
                )}
              </li>
            )
          })}
        </ul>
      )}
    </>
  )
}
