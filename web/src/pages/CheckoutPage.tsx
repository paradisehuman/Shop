import { type FormEvent, useState } from 'react'
import { useLocation } from 'react-router'
import { afterDiscount, money } from '../money'
import { Leaving, OpenPayment, useAfterCheckout } from '../OpenPayment'
import { type Address, useBasket, useCheckout, useDiscount, useOrders, useStopPaying, useUnpaidAddress } from '../shop'
import { ChangeError, LoadError, Loading, ProductPicture } from '../ui'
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

const noAddress: Address = { name: '', street: '', postalCode: '', city: '', country: '' }

const addressFields: { name: keyof Address; label: string; autoComplete: string }[] = [
  { name: 'name', label: 'Name', autoComplete: 'shipping name' },
  { name: 'street', label: 'Street and number', autoComplete: 'shipping address-line1' },
  { name: 'postalCode', label: 'Postal code', autoComplete: 'shipping postal-code' },
  { name: 'city', label: 'City', autoComplete: 'shipping address-level2' },
  { name: 'country', label: 'Country', autoComplete: 'shipping country-name' },
]

function Checkout() {
  const basket = useBasket()
  const discount = useDiscount()
  const orders = useOrders()
  const checkout = useCheckout()
  const stop = useStopPaying()
  const afterCheckout = useAfterCheckout()
  /** The payment that the customer has just come back from without paying. */
  const notPaid: string | undefined = useLocation().state?.notPaid
  const unpaidAddress = useUnpaidAddress(stop.isSuccess ? stop.variables : notPaid)
  /** Null until the customer types. Kept here, so that it survives a refused purchase, which hides the form for a moment. */
  const [typed, setTyped] = useState<Address | null>(null)

  // After a free purchase, the basket is already gone while the rest reloads, so don't call it empty. An open payment
  // shows `OpenPayment`, also while the browser leaves: it doesn't say if it never gets to the payment page.
  if ((checkout.isPending && !basket.data?.payment) || checkout.data === null) {
    return checkout.variables.expectedTotal > 0 ? <Leaving /> : <p role="status">Completing your purchase…</p>
  }
  const error = basket.error ?? discount.error ?? orders.error
  if (error) {
    return (
      <LoadError
        error={error}
        onRetry={() => {
          basket.refetch()
          discount.refetch()
          orders.refetch()
        }}
      />
    )
  }
  if (basket.data === undefined || discount.data === undefined || !orders.data || unpaidAddress.data === undefined) return <Loading />
  if (!basket.data?.items.length) return <EmptyBasket />
  if (basket.data.payment) {
    return (
      <>
        <ChangeError error={checkout.error ?? stop.error} />
        <OpenPayment basketId={basket.data.id} payment={basket.data.payment} checkout={checkout} stop={stop} />
      </>
    )
  }

  // The API applies the discount during checkout, so until then the basket has its full price.
  const { id, totalPrice: subtotal } = basket.data
  const total = discount.data ? afterDiscount(subtotal, discount.data.value) : subtotal

  const lastAddress = orders.data.find((order) => order.address)?.address
  const address = typed ?? unpaidAddress.data ?? lastAddress ?? noAddress

  function buy(event: FormEvent) {
    event.preventDefault()
    checkout.mutate(
      // The API refuses if the total is no longer the one on screen.
      { basketId: id, address, expectedTotal: total },
      { onSuccess: afterCheckout },
    )
  }

  return (
    <>
      {notPaid && !checkout.error && (
        <p className="notice" role="status">
          Nothing was bought.
        </p>
      )}
      <form className="split" onSubmit={buy}>
        <section className="card address" aria-labelledby="address-title">
          <h2 id="address-title">Where should we send it?</h2>
          {addressFields.map(({ name, label, autoComplete }) => (
            <label key={name}>
              {label}
              <input
                name={name}
                autoComplete={autoComplete}
                maxLength={200}
                value={address[name]}
                onChange={(event) => setTyped({ ...address, [name]: event.target.value })}
                required
              />
            </label>
          ))}
        </section>
        <ul className="lines">
          {basket.data.items.map(({ product, quantity, unitPrice }) => (
            <li key={product.id}>
              <ProductPicture title={product.title} picture={product.picture} />
              <p>
                {quantity} × {product.title}
              </p>
              <strong>{money(quantity * unitPrice)}</strong>
            </li>
          ))}
        </ul>
        <section className="card summary" aria-label="Summary">
          <dl>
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
          <button>{total > 0 ? `Pay ${money(total)}` : 'Complete purchase'}</button>
          {total > 0 && <p className="muted">This is a test shop. No real money moves.</p>}
        </section>
      </form>
    </>
  )
}
