import { Link, useLocation, useNavigate } from 'react-router'
import { money } from '../money'
import {
  type ChosenProduct,
  isNotSignedIn,
  useAddSampleProducts,
  useAddToBasket,
  useAllProducts,
  useChangeReminder,
  useMe,
  useProducts,
  useStockReminders,
} from '../shop'
import { ChangeError, LoadError, Loading, ProductPicture } from '../ui'

export function ProductsPage() {
  const { data, error, refetch, hasNextPage, fetchNextPage, isFetchingNextPage } = useProducts()
  const { data: me } = useMe()
  const { data: reminders } = useStockReminders()
  const add = useAddToBasket()
  const remind = useChangeReminder()
  const navigate = useNavigate()
  // What happened to the item that was chosen before signing in. The next change replaces it.
  const { state } = useLocation()
  const signedIn = add.isIdle && remind.isIdle ? state : null
  const products = data?.pages.flatMap((page) => page.products) ?? []

  // Only the last change shows its result.
  const last = remind.submittedAt > add.submittedAt ? remind : add
  const added = last === add && add.isSuccess ? add.variables.title : signedIn?.added
  const reminded = last === remind && remind.isSuccess && remind.variables.wanted ? remind.variables.title : signedIn?.reminded

  function addToBasket({ id, title }: ChosenProduct) {
    const product = { id, title }
    const askToSignIn = () => navigate('/sign-in', { state: { product } })
    if (me === null) askToSignIn()
    else add.mutate(product, { onError: (error) => isNotSignedIn(error) && askToSignIn() })
  }

  function changeReminder({ id, title }: ChosenProduct, wanted: boolean) {
    const product = { id, title }
    const askToSignIn = () => navigate('/sign-in', { state: { product, remind: true } })
    if (me === null) askToSignIn()
    else remind.mutate({ ...product, wanted }, { onError: (error) => isNotSignedIn(error) && askToSignIn() })
  }

  return (
    <>
      <title>Products · Shop</title>
      {(!data || products.length > 0) && (
        <div className="banner">
          <p className="welcome">Welcome to the shop</p>
          <p>Good things for your home and your desk.</p>
        </div>
      )}
      <h1>Products</h1>
      {error ? (
        <LoadError error={error} onRetry={refetch} />
      ) : !data ? (
        <Loading />
      ) : products.length === 0 ? (
        <EmptyShop />
      ) : (
        <ul className="products">
          {products.map((product) => (
            <li key={product.id}>
              <ProductPicture title={product.title} picture={product.picture} />
              <h2>{product.title}</h2>
              <p className="muted">{product.description}</p>
              <p className="price-line">
                <strong>{money(product.price)}</strong>
                <span className={product.stock === 1 ? 'last' : 'muted'}>{stockText(product.stock)}</span>
              </p>
              {product.stock > 0 ? (
                <button
                  type="button"
                  aria-label={`Add ${product.title} to basket`}
                  disabled={add.isPending}
                  onClick={() => addToBasket(product)}
                >
                  {add.isPending && add.variables.id === product.id ? 'Adding…' : 'Add to basket'}
                </button>
              ) : reminders?.includes(product.id) ? (
                <div className="waiting">
                  <p>We'll email you when it's back.</p>
                  <button
                    type="button"
                    className="quiet"
                    aria-label={`Stop waiting for ${product.title}`}
                    disabled={remind.isPending}
                    onClick={() => changeReminder(product, false)}
                  >
                    Stop
                  </button>
                </div>
              ) : (
                <button
                  type="button"
                  className="secondary"
                  aria-label={`Email me when ${product.title} is back`}
                  disabled={remind.isPending}
                  onClick={() => changeReminder(product, true)}
                >
                  Email me when it's back
                </button>
              )}
            </li>
          ))}
        </ul>
      )}
      {hasNextPage && (
        <button type="button" className="secondary" disabled={isFetchingNextPage} onClick={() => fetchNextPage()}>
          {isFetchingNextPage ? 'Loading…' : 'Show more'}
        </button>
      )}
      <div className="toast">
        <ChangeError error={last.error ?? (signedIn?.failed ? new Error(signedIn.failed) : null)} />
        <div role="status">
          {(added || reminded) && (
            // The key restarts the fade after another change.
            <p key={last.submittedAt} className="notice fades">
              {added ? `${added} is in your basket.` : `We'll email you when ${reminded} is back.`}
            </p>
          )}
        </div>
      </div>
    </>
  )
}

function EmptyShop() {
  const { data: me } = useMe()
  const { data: all, error, refetch } = useAllProducts()
  const addSamples = useAddSampleProducts()

  if (!me?.isAdmin) {
    return (
      <div className="empty">
        <p>No products are on sale right now. An admin can add some.</p>
        {/* Someone who was the admin until now is told why adding the samples failed. */}
        <ChangeError error={addSamples.error} />
      </div>
    )
  }
  if (!all) return error ? <LoadError error={error} onRetry={refetch} /> : <Loading />
  if (all.pages[0].products.length > 0) {
    return (
      <div className="empty">
        <p>No products are on sale right now.</p>
        <Link to="/manage">Manage products</Link>
      </div>
    )
  }
  return (
    <div className="empty">
      <p>The shop has no products yet.</p>
      <button type="button" disabled={addSamples.isPending} onClick={() => addSamples.mutate()}>
        {addSamples.isPending ? 'Adding…' : 'Add sample products'}
      </button>
      <ChangeError error={addSamples.error} />
    </div>
  )
}

function stockText(stock: number) {
  if (stock === 0) return 'Sold out'
  return stock === 1 ? 'Last one' : `${stock} in stock`
}
