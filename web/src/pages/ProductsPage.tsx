import { Link, useLocation, useNavigate } from 'react-router'
import { money } from '../money'
import {
  type ChosenProduct,
  isNotSignedIn,
  useAddSampleProducts,
  useAddToBasket,
  useAllProducts,
  useMe,
  useProducts,
} from '../shop'
import { ChangeError, LoadError, Loading, ProductPicture } from '../ui'

export function ProductsPage() {
  const { data, error, refetch, hasNextPage, fetchNextPage, isFetchingNextPage } = useProducts()
  const { data: me } = useMe()
  const add = useAddToBasket()
  const navigate = useNavigate()
  // What happened to the item that was chosen before signing in. The next item replaces it.
  const { state } = useLocation()
  const signedIn = add.isIdle ? state : null
  const products = data?.pages.flatMap((page) => page.products) ?? []
  const added = add.isSuccess ? add.variables.title : signedIn?.added

  function addToBasket({ id, title }: ChosenProduct) {
    const product = { id, title }
    const askToSignIn = () => navigate('/sign-in', { state: { product } })
    if (me === null) askToSignIn()
    else add.mutate(product, { onError: (error) => isNotSignedIn(error) && askToSignIn() })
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
              <button
                type="button"
                aria-label={`Add ${product.title} to basket`}
                disabled={add.isPending || product.stock === 0}
                onClick={() => addToBasket(product)}
              >
                {add.isPending && add.variables.id === product.id ? 'Adding…' : 'Add to basket'}
              </button>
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
        <ChangeError error={add.error ?? (signedIn?.notAdded ? new Error(signedIn.notAdded) : null)} />
        <div role="status">
          {added && (
            // The key restarts the fade when another item is added.
            <p key={add.submittedAt} className="notice fades">
              {added} is in your basket.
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
