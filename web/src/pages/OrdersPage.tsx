import { Link, useLocation } from 'react-router'
import { dateTime } from '../dates'
import { money } from '../money'
import { ReturnedMoney } from '../OpenPayment'
import { CancelOrder, numberOf, OrderChangeResult } from '../orders'
import { OrderReturns, ReturnItems } from '../returns'
import { useChangeOrder, useChangeReturn, useDiscount, useOrders, useReturnedPayments } from '../shop'
import { ChangeError, LoadError, Loading } from '../ui'

/** The payment of an order is made, or its money goes back because the order was cancelled. */
const paymentLabel = ({ status, amount }: { status: string; amount: number }) =>
  status === 'COMPLETED' ? 'Paid' : status === 'RETURNED' ? `Refunded ${money(amount)}` : 'Refund on its way'

export function OrdersPage() {
  const { data: orders, error, refetch } = useOrders({ followRefunds: true })
  const { data: discount } = useDiscount()
  const { data: returned } = useReturnedPayments()
  const change = useChangeOrder()
  const returnChange = useChangeReturn()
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
      {/* The orders stay below it: the page also asks by itself, while somebody reads them. */}
      {error && <LoadError error={error} onRetry={refetch} />}
      {!orders ? (
        !error && <Loading />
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
                    {order.payment && <p className="label">{paymentLabel(order.payment)}</p>}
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
                    note={[
                      order.payment && `You get your ${money(order.payment.amount)} back.`,
                      !order.usedDiscount && 'The 5% off your next purchase came with it and goes too.',
                    ]
                      .filter(Boolean)
                      .join(' ')}
                    change={change}
                  />
                )}
                <OrderReturns order={order} change={returnChange} />
                <ReturnItems order={order} change={returnChange} />
                {returnChange.variables?.orderId === order.id && <ChangeError error={returnChange.error} />}
              </li>
            )
          })}
        </ul>
      )}
      <OrderChangeResult change={change}>
        {returnChange.isSuccess && (
          // The key restarts the fade after another return.
          <p key={`return ${returnChange.submittedAt}`} className="notice fades">
            Your return for order {numberOf(returnChange.variables.orderId)} is{' '}
            {returnChange.variables.type === 'register' ? 'registered' : 'withdrawn'}.
          </p>
        )}
      </OrderChangeResult>
    </>
  )
}
