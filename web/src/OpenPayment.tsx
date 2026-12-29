import { useNavigate } from 'react-router'
import { leaveTo } from './leave'
import { money } from './money'
import type { useBasket, useCheckout, useStopPaying } from './shop'

/** Where a customer goes after the checkout: to the payment page, or to the order if there was nothing to pay. */
export function useAfterCheckout() {
  const navigate = useNavigate()
  return (paymentUrl: string | null) =>
    paymentUrl ? leaveTo(paymentUrl) : navigate('/orders', { state: { purchased: true } })
}

type Basket = NonNullable<ReturnType<typeof useBasket>['data']>

type Props = {
  basketId: string
  payment: NonNullable<Basket['payment']>
  checkout: ReturnType<typeof useCheckout>
  stop: ReturnType<typeof useStopPaying>
}

/**
 * Takes the place of everything that changes the basket. The page keeps `checkout` and `stop` and shows their errors,
 * because this is gone as soon as the payment is over.
 */
export function OpenPayment({ basketId, payment, checkout, stop }: Props) {
  const afterCheckout = useAfterCheckout()
  const navigate = useNavigate()
  const isBusy = checkout.isPending || stop.isPending

  return (
    <section className="card" aria-labelledby="open-payment">
      <h2 id="open-payment">You're paying for this basket</h2>
      <p className="total">
        <span>You pay</span>
        <strong>{money(payment.amount)}</strong>
      </p>
      {(checkout.isPending || checkout.isSuccess) && <Leaving />}
      {/* They also stay while the browser leaves. It doesn't say if it never gets to the payment page. */}
      <button
        type="button"
        disabled={isBusy}
        onClick={() => {
          stop.reset() // with its error
          checkout.mutate(
            { basketId, address: payment.address!, expectedTotal: payment.amount }, // open payments have an address
            { onSuccess: afterCheckout },
          )
        }}
      >
        Continue paying
      </button>
      <button
        type="button"
        className="secondary"
        disabled={isBusy}
        onClick={() => {
          checkout.reset()
          // If it wasn't stopped, the customer has just paid. That page knows what to say.
          stop.mutate(payment.id, { onSuccess: (status) => status !== 'notPaid' && navigate(`/payment/${payment.id}`) })
        }}
      >
        Stop paying
      </button>
      <p className="muted">Stop paying to change the basket.</p>
    </section>
  )
}

export const Leaving = () => <p role="status">Taking you to the payment page…</p>

/** For a payment that gave no order. */
export function ReturnedMoney({ payment }: { payment: { status: string; amount: number } }) {
  return (
    <p className="notice error" role="status">
      Your order couldn't be created. Your {money(payment.amount)}{' '}
      {payment.status === 'RETURNED' ? 'was returned.' : 'is on its way back.'}
    </p>
  )
}
