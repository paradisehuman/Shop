import { money } from '../money'
import { useAddSampleProducts, useAddToBasket, useProducts } from '../shop'
import { ChangeError, LoadError, Loading, ProductPicture } from '../ui'

export function ProductsPage() {
  const { data, error, refetch, hasNextPage, fetchNextPage, isFetchingNextPage } = useProducts()
  const add = useAddToBasket()
  const products = data?.pages.flatMap((page) => page.products) ?? []
  const added = add.isSuccess && products.find((product) => product.id === add.variables)

  return (
    <>
      <title>Products · Shop</title>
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
                onClick={() => add.mutate(product.id)}
              >
                {add.isPending && add.variables === product.id ? 'Adding…' : 'Add to basket'}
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
        <ChangeError error={add.error} />
        <div role="status">
          {added && (
            // The key restarts the fade when another item is added.
            <p key={add.submittedAt} className="notice fades">
              {added.title} is in your basket.
            </p>
          )}
        </div>
      </div>
    </>
  )
}

function EmptyShop() {
  const addSamples = useAddSampleProducts()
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
