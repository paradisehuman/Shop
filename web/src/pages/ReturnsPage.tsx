import { useRef } from 'react'
import { dateTime } from '../dates'
import { AskFirst, numberOf } from '../orders'
import { useChangeReturn, useReturnsToReceive } from '../shop'
import { ChangeError, LoadError, Loading } from '../ui'

/** For the admin: the parcels that customers send back. */
export function ReturnsPage() {
  const { data, error, refetch, hasNextPage, fetchNextPage, isFetchingNextPage } = useReturnsToReceive()
  const change = useChangeReturn()
  const returns = data?.pages.flatMap((page) => page.returns)

  return (
    <>
      <title>Returns · Shop</title>
      <h1>Returns</h1>
      {error && <LoadError error={error} onRetry={refetch} />}
      {!returns && !error && <Loading />}
      {returns?.length === 0 && <p>No returns are on their way.</p>}
      {!!returns?.length && (
        <ul className="orders">
          {returns.map((parcel) => (
            <li key={parcel.id} className="card">
              <ReturnToReceive parcel={parcel} change={change} />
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
        <ChangeError error={change.error} />
        <div role="status">
          {change.isSuccess && (
            // The key restarts the fade after another return.
            <p key={change.submittedAt} className="notice fades">
              The return for order {numberOf(change.variables.orderId)} {change.variables.type === 'arrive' ? 'has arrived' : 'is closed'}.
            </p>
          )}
        </div>
      </div>
    </>
  )
}

type Props = {
  parcel: NonNullable<ReturnType<typeof useReturnsToReceive>['data']>['pages'][number]['returns'][number]
  change: ReturnType<typeof useChangeReturn>
}

function ReturnToReceive({ parcel: { id, orderId, createdAt, items }, change }: Props) {
  const number = numberOf(orderId)

  const form = useRef<HTMLFormElement>(null)

  function receive() {
    if (!form.current?.reportValidity()) return
    const sellable = new FormData(form.current)
    change.mutate({
      type: 'arrive',
      orderId,
      id,
      sellable: items.map(({ productId }) => ({ productId, quantity: Number(sellable.get(productId)) })),
    })
  }

  return (
    <>
      <div>
        <h2>
          Order <code>{number}</code>
        </h2>
        <time className="muted" dateTime={createdAt}>
          {dateTime(createdAt)}
        </time>
      </div>
      {/* The Enter key must not skip the question. */}
      <form ref={form} className="return-items" onSubmit={(event) => event.preventDefault()}>
        {items.map(({ productId, productTitle, quantity }) => (
          <label key={productId}>
            {quantity} × {productTitle}, can be sold again:
            <input type="number" name={productId} defaultValue={quantity} min={0} max={quantity} required />
          </label>
        ))}
        <p className="muted">These go back into stock. The customer gets the money for the whole return either way.</p>
        <AskFirst
          isMain
          action="It has arrived"
          label={`It has arrived: return for order ${number}`}
          question="Has everything arrived? This can't be undone. If something is missing, close the return instead."
          yes="Yes, it has arrived"
          no="Not yet"
          isPending={change.isPending}
          onYes={receive}
        />
      </form>
      <AskFirst
        action="Close return"
        label={`Close return for order ${number}`}
        question="Close this return? The customer gets no money back."
        yes="Yes, close it"
        isPending={change.isPending}
        onYes={() => change.mutate({ type: 'close', orderId, id })}
      />
    </>
  )
}
