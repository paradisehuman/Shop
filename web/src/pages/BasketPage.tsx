import { Link } from 'react-router'
import { money } from '../money'
import { useBasket, useRemoveFromBasket } from '../shop'
import { ChangeError, LoadError, Loading, ProductPicture } from '../ui'

export function BasketPage() {
  const { data: basket, error, refetch } = useBasket()
  const remove = useRemoveFromBasket()
  const released = basket?.items.some((item) => !item.isReserved)
  const short = basket?.items.some(isShort)

  return (
    <>
      <title>Basket · Shop</title>
      <h1>Basket</h1>
      <ChangeError error={remove.error} />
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
              {short && ' To check out, remove the items that are not available. If there are some left, you can add fewer.'}
            </p>
          )}
          <div className="split">
            <ul className="lines">
              {basket.items.map(({ product, quantity, unitPrice, isReserved }) => (
                <li key={product.id}>
                  <ProductPicture title={product.title} picture={product.picture} />
                  <div>
                    <h2>{product.title}</h2>
                    <p className="muted">
                      {quantity} × {money(unitPrice)}
                    </p>
                    {isShort({ product, quantity, isReserved }) && (
                      <p className="short">{missingText(product)}</p>
                    )}
                  </div>
                  <strong>{money(quantity * unitPrice)}</strong>
                  <button
                    type="button"
                    className="quiet"
                    aria-label={`Remove ${product.title}`}
                    disabled={remove.isPending}
                    onClick={() => remove.mutate({ basketId: basket.id, productId: product.id })}
                  >
                    Remove
                  </button>
                </li>
              ))}
            </ul>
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
          </div>
        </>
      )}
    </>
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
