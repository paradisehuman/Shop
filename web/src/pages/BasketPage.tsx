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
              Some items are no longer reserved, because the basket was inactive for too long. You can buy them while they
              last.{short && ' To check out, remove the items that are short. You can add them again in a smaller quantity.'}
            </p>
          )}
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
                    <p className="short">{product.stock === 0 ? 'Sold out' : `Only ${product.stock} left`}</p>
                  )}
                </div>
                <strong>{money(quantity * unitPrice)}</strong>
                <button
                  type="button"
                  className="secondary"
                  aria-label={`Remove ${product.title}`}
                  disabled={remove.isPending}
                  onClick={() => remove.mutate({ basketId: basket.id, productId: product.id })}
                >
                  Remove
                </button>
              </li>
            ))}
          </ul>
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
        </>
      )}
    </>
  )
}

/** A reserved item is already taken out of the stock, so only the others can be short. */
function isShort(item: { isReserved: boolean; quantity: number; product: { stock: number } }) {
  return !item.isReserved && item.product.stock < item.quantity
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
