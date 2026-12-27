import { Link } from 'react-router'
import { money } from '../money'
import { useBasket, useRemoveFromBasket } from '../shop'
import { ChangeError, LoadError, Loading, ProductPicture } from '../ui'

export function BasketPage() {
  const { data: basket, error, refetch } = useBasket()
  const remove = useRemoveFromBasket()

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
          <ul className="lines">
            {basket.items.map(({ product, quantity, unitPrice }) => (
              <li key={product.id}>
                <ProductPicture title={product.title} picture={product.picture} />
                <div>
                  <h2>{product.title}</h2>
                  <p className="muted">
                    {quantity} × {money(unitPrice)}
                  </p>
                </div>
                <strong>{money(quantity * unitPrice)}</strong>
                <button
                  type="button"
                  className="secondary"
                  aria-label={`Remove ${product.title}`}
                  disabled={remove.isPending}
                  onClick={() => remove.mutate(product.id)}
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
          <Link to="/checkout" className="button">
            Go to checkout
          </Link>
        </>
      )}
    </>
  )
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
