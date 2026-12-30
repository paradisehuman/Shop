import { Link, Navigate, useParams } from 'react-router'
import { ReturnedMoney } from '../OpenPayment'
import { useCheckedPayment } from '../shop'
import { LoadError } from '../ui'

/** Where the payment page sends the customer back to. */
export function PaymentPage() {
  const { id } = useParams()
  const { data: payment, error, refetch } = useCheckedPayment(id!)

  if (payment?.status === 'COMPLETED') return <Navigate to="/orders" replace state={{ purchased: true }} />
  // The order was cancelled since. That page shows what happens to the money.
  if (payment?.hasOrder) return <Navigate to="/orders" replace />
  if (payment?.status === 'NOT_PAID') return <Navigate to="/checkout" replace state={{ notPaid: id }} />
  return (
    <>
      <title>Payment · Shop</title>
      <h1>Payment</h1>
      {error && <LoadError error={error} onRetry={refetch} />}
      {!payment || payment.status === 'OPEN' ? (
        !error && <p role="status">We're checking your payment…</p>
      ) : (
        <ReturnedMoney payment={payment} />
      )}
      <Link to="/basket">Back to the basket</Link>
    </>
  )
}
