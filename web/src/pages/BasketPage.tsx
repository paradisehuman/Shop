import { useState } from 'react'
import { Link } from 'react-router'
import { money } from '../money'
import { OpenPayment } from '../OpenPayment'
import { useBasket, useChangeQuantity, useCheckout, useRemoveFromBasket, useStopPaying } from '../shop'
import { ChangeError, LoadError, Loading, ProductPicture } from '../ui'

export function BasketPage() {
  const { data: basket, error, refetch } = useBasket()
  const remove = useRemoveFromBasket()
  // Both are for an open payment.
  const checkout = useCheckout()
  const stop = useStopPaying()
  const released = basket?.items.some((item) => !item.isReserved)
  const short = basket?.items.some(isShort)

  return (
    <>
      <title>Basket · Shop</title>
      <h1>Basket</h1>
      <ChangeError error={remove.error ?? checkout.error ?? stop.error} />
      {error ? (
        <LoadError error={error} onRetry={refetch} />
      ) : basket === undefined ? (
        <Loading />
      ) : !basket?.items.length ? (
        <EmptyBasket />
      ) : (
        <>
          {released && (
            <p className="notice" role="status">
              Some items are no longer reserved, because the basket was inactive for too long. You can buy them at
              today's price while they last.
              {short && ' To check out, remove the items that are not available, or take fewer if there are some left.'}
            </p>
          )}
          <div className="split">
            <ul className="lines">
              {basket.items.map((item) => (
                <BasketLine key={item.product.id} basketId={basket.id} item={item} remove={remove} isLocked={!!basket.payment} />
              ))}
            </ul>
            {basket.payment ? (
              <OpenPayment basketId={basket.id} payment={basket.payment} checkout={checkout} stop={stop} />
            ) : (
              <div className="card">
                <p className="total">
                  <span>Total</span>
                  <strong>{money(basket.totalPrice)}</strong>
                </p>
                {short ? (
                  <button type="button" className="button" disabled>
                    Go to checkout
                  </button>
                ) : (
                  <Link to="/checkout" className="button">
                    Go to checkout
                  </Link>
                )}
              </div>
            )}
          </div>
        </>
      )}
    </>
  )
}

type Item = NonNullable<ReturnType<typeof useBasket>['data']>['items'][number]

type LineProps = { basketId: string; item: Item; remove: ReturnType<typeof useRemoveFromBasket>; isLocked: boolean }

function BasketLine({ basketId, item, remove, isLocked }: LineProps) {
  const { product, quantity, unitPrice } = item
  const change = useChangeQuantity()
  // The number clicked last, until it is saved: the next click continues from there. It has its own state
  // because `change` reports a new request a moment later, and a second click can come before that.
  const [clicked, setClicked] = useState<number | null>(null)
  const wanted = clicked ?? quantity

  function take(quantity: number) {
    setClicked(quantity)
    // Runs only for the last click, once the page has the saved number.
    change.mutate({ basketId, productId: product.id, quantity }, { onSettled: () => setClicked(null) })
  }

  return (
    <li>
      <ProductPicture title={product.title} picture={product.picture} />
      <div>
        <h2>{product.title}</h2>
        <p className="muted">
          {quantity} × {money(unitPrice)}
        </p>
        {isShort(item) && <p className="short">{missingText(product)}</p>}
      </div>
      <strong>{money(quantity * unitPrice)}</strong>
      {!isLocked && (
        <div className="actions">
          <div className="stepper" role="group" aria-label={`Quantity of ${product.title}`}>
            <button
              type="button"
              className="quiet"
              aria-label={`One fewer ${product.title}`}
              disabled={wanted === 1}
              onClick={() => take(wanted - 1)}
            >
              −
            </button>
            <span aria-live="polite">{wanted}</span>
            <button
              type="button"
              className="quiet"
              aria-label={`One more ${product.title}`}
              onClick={() => take(wanted + 1)}
            >
              +
            </button>
          </div>
          <button
            type="button"
            className="quiet"
            aria-label={`Remove ${product.title}`}
            disabled={remove.isPending}
            onClick={() => remove.mutate({ basketId, productId: product.id })}
          >
            Remove
          </button>
        </div>
      )}
      {/* Below the buttons, which would otherwise move away from the pointer when this disappears. */}
      {!isLocked && product.isOnSale && product.price !== unitPrice && (
        <p className="muted">Adding more changes all of them to today's price, {money(product.price)}.</p>
      )}
      <ChangeError error={change.error} />
    </li>
  )
}

type Availability = { stock: number; isOnSale: boolean }

/** A reserved item can always be bought, so only the others can be short. */
function isShort(item: { isReserved: boolean; quantity: number; product: Availability }) {
  return !item.isReserved && (!item.product.isOnSale || item.product.stock < item.quantity)
}

function missingText({ stock, isOnSale }: Availability) {
  if (!isOnSale) return 'No longer on sale'
  return stock === 0 ? 'Sold out' : `Only ${stock} left`
}

export function EmptyBasket() {
  return (
    <div className="empty">
      <p>Your basket is empty.</p>
      <Link to="/" className="button">
        See the products
      </Link>
    </div>
  )
}
