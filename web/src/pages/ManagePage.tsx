import { type FormEvent, useEffect, useRef, useState } from 'react'
import { money } from '../money'
import { type ManagedProduct, type ProductChange, useAllProducts, useChangeProduct, useDiscountTotal } from '../shop'
import { ChangeError, LoadError, Loading, ProductPicture } from '../ui'

type Change = ReturnType<typeof useChangeProduct>['mutate']

export function ManagePage() {
  const { data, error, refetch, hasNextPage, fetchNextPage, isFetchingNextPage } = useAllProducts()
  const discounts = useDiscountTotal()
  const change = useChangeProduct()
  /** What the open form is for. */
  const [form, setForm] = useState<ManagedProduct | 'new' | null>(null)
  const products = data?.pages.flatMap((page) => page.products)
  const loadError = error ?? discounts.error

  function openForm(product: ManagedProduct | 'new') {
    change.reset()
    setForm(product)
  }

  function closeForm() {
    setForm(null)
    // The error was about the form. A save that is still running can report its result on the page.
    if (change.isError) change.reset()
  }

  return (
    <>
      <title>Manage products · Shop</title>
      <h1>Manage products</h1>
      {/* The list stays on screen when a reload fails, so that an open form does too. */}
      {loadError && (
        <LoadError
          error={loadError}
          onRetry={() => {
            refetch()
            discounts.refetch()
          }}
        />
      )}
      {products && (
        <>
          <div className="toolbar">
            {discounts.data !== undefined && (
              <p>
                Discounts given so far: <strong>{money(discounts.data)}</strong>
              </p>
            )}
            <button type="button" disabled={change.isPending} onClick={() => openForm('new')}>
              Add product
            </button>
          </div>
          {products.length === 0 ? (
            <p>The shop has no products yet.</p>
          ) : (
            <ul className="lines managed">
              {products.map((product) => (
                <ProductRow
                  key={product.id}
                  product={product}
                  isPending={change.isPending}
                  onChange={change.mutate}
                  onEdit={() => openForm(product)}
                />
              ))}
            </ul>
          )}
        </>
      )}
      {!products && !loadError && <Loading />}
      {hasNextPage && (
        <button type="button" className="secondary" disabled={isFetchingNextPage} onClick={() => fetchNextPage()}>
          {isFetchingNextPage ? 'Loading…' : 'Show more'}
        </button>
      )}
      {form && (
        <ProductForm
          product={form === 'new' ? null : form}
          isPending={change.isPending}
          isSaved={change.isSuccess}
          error={change.error}
          onChange={change.mutate}
          onClose={closeForm}
        />
      )}
      <div className="toast">
        <ChangeError error={form ? null : change.error} />
        <div role="status">
          {change.isSuccess && (
            // The key restarts the fade after another change.
            <p key={change.submittedAt} className="notice fades">
              {doneText(change.variables)}
            </p>
          )}
        </div>
      </div>
    </>
  )
}

function doneText(change: ProductChange) {
  switch (change.type) {
    case 'add':
      return `${change.product.title} is added.`
    case 'edit':
      return `${change.product.title} is saved.`
    case 'stock':
      return `${Math.abs(change.change)} ${change.change < 0 ? 'removed from' : 'added to'} the stock of ${change.title}.`
    case 'sale':
      return `${change.title} is ${change.isOnSale ? 'back on' : 'off'} sale.`
  }
}

type RowProps = { product: ManagedProduct; isPending: boolean; onChange: Change; onEdit: () => void }

function ProductRow({ product, isPending, onChange, onEdit }: RowProps) {
  const { id, title, picture, price, stock, isOnSale } = product
  const [amount, setAmount] = useState('')

  function changeStock(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const isRemoving = (event.nativeEvent as SubmitEvent).submitter?.getAttribute('value') === 'remove'
    onChange(
      { type: 'stock', id, title, change: isRemoving ? -amount : Number(amount) },
      // Keeps what was typed in the meantime.
      { onSuccess: () => setAmount((current) => (current === amount ? '' : current)) },
    )
  }

  return (
    <li>
      <ProductPicture title={title} picture={picture} />
      <div>
        <h2>{title}</h2>
        {!isOnSale && <p className="label">Off sale</p>}
      </div>
      <p className="facts">
        <span>{money(price)}</span>
        <span>{stock} in stock</span>
      </p>
      <div className="actions">
        <form onSubmit={changeStock}>
          <input
            type="number"
            value={amount}
            onChange={(event) => setAmount(event.target.value)}
            min={1}
            max={maxAmount}
            placeholder="How many"
            aria-label={`How many to add to or remove from the stock of ${title}`}
            required
          />
          <button className="quiet" disabled={isPending} aria-label={`Add stock for ${title}`}>
            Add stock
          </button>
          <button className="quiet" disabled={isPending} value="remove" aria-label={`Remove stock for ${title}`}>
            Remove stock
          </button>
        </form>
        <button type="button" className="quiet" disabled={isPending} aria-label={`Edit ${title}`} onClick={onEdit}>
          Edit
        </button>
        <button
          type="button"
          className="quiet"
          disabled={isPending}
          aria-label={isOnSale ? `Take ${title} off sale` : `Put ${title} back on sale`}
          onClick={() => onChange({ type: 'sale', id, title, isOnSale: !isOnSale })}
        >
          {isOnSale ? 'Take off sale' : 'Put back on sale'}
        </button>
      </div>
    </li>
  )
}

type FormProps = {
  /** Null for a new product. */
  product: ManagedProduct | null
  isPending: boolean
  isSaved: boolean
  error: Error | null
  onChange: Change
  onClose: () => void
}

function ProductForm({ product, isPending, isSaved, error, onChange, onClose }: FormProps) {
  const dialog = useRef<HTMLDialogElement>(null)

  useEffect(() => {
    if (!dialog.current?.open) dialog.current?.showModal()
  }, [])

  // Closing the dialog before it is removed gives the focus back to the button that opened it.
  // An effect, because that button is disabled until the page shows that the change is done.
  useEffect(() => {
    if (isSaved) dialog.current?.close()
  }, [isSaved])

  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const text = (name: string) => String(form.get(name)).trim()
    const details = {
      title: text('title'),
      description: text('description'),
      picture: text('picture'),
      price: Number(form.get('price')),
    }
    if (product) {
      onChange({ type: 'edit', id: product.id, product: details })
    } else {
      onChange({ type: 'add', product: { ...details, stock: Number(form.get('stock')) } })
    }
  }

  return (
    <dialog ref={dialog} aria-labelledby="form-title" onClose={onClose}>
      <form onSubmit={save}>
        <h2 id="form-title">{product ? `Edit ${product.title}` : 'Add product'}</h2>
        <label>
          Title
          <input name="title" defaultValue={product?.title} required />
        </label>
        <label>
          Description
          <textarea name="description" rows={3} defaultValue={product?.description} />
        </label>
        <label>
          Picture address
          <input name="picture" defaultValue={product?.picture} aria-describedby="picture-hint" />
        </label>
        <p id="picture-hint" className="muted">
          For example https://example.com/lamp.jpg. Without one, the shop shows the first letter of the title.
        </p>
        <label>
          Price
          <input name="price" type="number" min={0} max={maxAmount} step="0.01" defaultValue={product?.price} required />
        </label>
        {!product && (
          <label>
            Stock
            <input name="stock" type="number" min={0} max={maxAmount} required />
          </label>
        )}
        <ChangeError error={error} />
        <div className="actions">
          <button disabled={isPending}>{isPending ? 'Saving…' : 'Save'}</button>
          <button type="button" className="secondary" onClick={() => dialog.current?.close()}>
            Cancel
          </button>
        </div>
      </form>
    </dialog>
  )
}

const maxAmount = 1_000_000
