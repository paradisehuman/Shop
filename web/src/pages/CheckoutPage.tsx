import { type FormEvent, useState } from 'react'
import { useNavigate } from 'react-router'
import { afterDiscount, money } from '../money'
import { type Address, useBasket, useCheckout, useDiscount, useOrders } from '../shop'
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
  const navigate = useNavigate()
  /** Null until the customer types. Kept here, so that it survives a refused purchase, which hides the form for a moment. */
  const [typed, setTyped] = useState<Address | null>(null)

  // The basket is already gone while the rest reloads, so don't call it empty.
  if (checkout.isPending || checkout.isSuccess) {
    return <p role="status">Completing your purchase…</p>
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
  if (basket.data === undefined || discount.data === undefined || !orders.data) return <Loading />
  if (!basket.data?.items.length) return <EmptyBasket />

  // The API applies the discount during checkout, so until then the basket has its full price.
  const { id, totalPrice: subtotal } = basket.data
  const total = discount.data ? afterDiscount(subtotal, discount.data.value) : subtotal

  const lastAddress = orders.data.find((order) => order.address)?.address
  const address = typed ?? lastAddress ?? noAddress

  function buy(event: FormEvent) {
    event.preventDefault()
    checkout.mutate(
      // The API refuses if the total is no longer the one on screen.
      { basketId: id, address, expectedTotal: total },
      { onSuccess: () => navigate('/orders', { state: { purchased: true } }) },
    )
  }

  return (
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
        <button>Complete purchase</button>
        <p className="muted">This is a demo. No payment is taken.</p>
      </section>
    </form>
  )
}
