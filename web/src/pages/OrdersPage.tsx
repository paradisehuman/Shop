import { Link, useLocation } from 'react-router'
import { dateTime } from '../dates'
import { money } from '../money'
import { ReturnedMoney } from '../OpenPayment'
import { CancelOrder, numberOf, OrderChangeResult } from '../orders'
import { useChangeOrder, useDiscount, useOrders, useReturnedPayments } from '../shop'
import { LoadError, Loading } from '../ui'

export function OrdersPage() {
  const { data: orders, error, refetch } = useOrders()
  const { data: discount } = useDiscount()
  const { data: returned } = useReturnedPayments()
  const change = useChangeOrder()
  // The newest order is the one just bought. The message goes when it is cancelled.
  const purchased = useLocation().state?.purchased && !orders?.[0]?.cancelledAt

  return (
    <>
      <title>Orders · Shop</title>
      <h1>Orders</h1>
      {purchased && (
        <p className="notice" role="status">
          Purchase complete.{discount && ` You have a discount waiting: ${discount.title}.`}
        </p>
      )}
      {returned?.map((payment) => (
        <ReturnedMoney key={payment.id} payment={payment} />
      ))}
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
                    Order <code>{numberOf(order.id)}</code>
                  </h2>
                  <time className="muted" dateTime={order.createdAt}>
                    {dateTime(order.createdAt)}
                  </time>
                  <div className="labels">
                    <p className="label">
                      {order.shippedAt
                        ? `Shipped ${dateTime(order.shippedAt)}`
                        : order.cancelledAt
                          ? `Cancelled ${dateTime(order.cancelledAt)}`
                          : 'Preparing'}
                    </p>
                    {order.payment?.status === 'COMPLETED' && !order.cancelledAt && <p className="label">Paid</p>}
                  </div>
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
                {!order.shippedAt && !order.cancelledAt && (
                  <CancelOrder
                    id={order.id}
                    note={order.usedDiscount ? undefined : 'The 5% off your next purchase came with it and goes too.'}
                    change={change}
                  />
                )}
              </li>
            )
          })}
        </ul>
      )}
      <OrderChangeResult change={change} />
    </>
  )
}
