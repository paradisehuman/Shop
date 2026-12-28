import { useNavigate } from 'react-router'
import { afterDiscount, money } from '../money'
import { useBasket, useCheckout, useDiscount } from '../shop'
import { ChangeError, LoadError, Loading } from '../ui'
import { EmptyBasket } from './BasketPage'

export function CheckoutPage() {
  return (
    <>
      <title>Checkout · Shop</title>
      <h1>Checkout</h1>
      <Checkout />
    </>
  )
}

function Checkout() {
  const basket = useBasket()
  const discount = useDiscount()
  const checkout = useCheckout()
  const navigate = useNavigate()

  // The basket is already gone while the rest reloads, so don't call it empty.
  if (checkout.isPending || checkout.isSuccess) {
    return <p role="status">Completing your purchase…</p>
  }
  const error = basket.error ?? discount.error
  if (error) {
    return (
      <LoadError
        error={error}
        onRetry={() => {
          basket.refetch()
          discount.refetch()
        }}
      />
    )
  }
  if (basket.data === undefined || discount.data === undefined) return <Loading />
  if (!basket.data?.items.length) return <EmptyBasket />

  // The API applies the discount during checkout, so until then the basket has its full price.
  const { id, totalPrice: subtotal } = basket.data
  const total = discount.data ? afterDiscount(subtotal, discount.data.value) : subtotal

  return (
    <section className="receipt" aria-label="Summary">
      <dl>
        {basket.data.items.map(({ product, quantity, unitPrice }) => (
          <div key={product.id}>
            <dt>
              {quantity} × {product.title}
            </dt>
            <dd>{money(quantity * unitPrice)}</dd>
          </div>
        ))}
        {discount.data && (
          <div className="discount">
            <dt>{discount.data.title}</dt>
            <dd>{money(total - subtotal)}</dd>
          </div>
        )}
        <div className="sum">
          <dt>You pay</dt>
          <dd>{money(total)}</dd>
        </div>
      </dl>
      <ChangeError error={checkout.error} />
      <button
        type="button"
        onClick={() =>
          // The API refuses if the total is no longer the one on screen.
          checkout.mutate(
            { basketId: id, expectedTotal: total },
            { onSuccess: () => navigate('/orders', { state: { purchased: true } }) },
          )
        }
      >
        Complete purchase
      </button>
      <p className="muted">This is a demo. No payment is taken.</p>
    </section>
  )
}
