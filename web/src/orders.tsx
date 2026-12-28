import { useState } from 'react'
import type { useChangeOrder } from './shop'
import { ChangeError } from './ui'

/** What customers and the admin call an order. The emails use it too. */
export const numberOf = (id: string) => id.slice(0, 8)

type OrderChange = ReturnType<typeof useChangeOrder>

/** Asks before it cancels, because there is no way back. */
export function CancelOrder({ id, note, change }: { id: string; note?: string; change: OrderChange }) {
  /** Null until the first click, so that the button takes the focus only when it comes back. */
  const [asking, setAsking] = useState<boolean | null>(null)
  const label = `Cancel order ${numberOf(id)}`

  if (!asking) {
    return (
      <button type="button" className="secondary" aria-label={label} autoFocus={asking === false} onClick={() => setAsking(true)}>
        Cancel order
      </button>
    )
  }
  return (
    <div className="question" role="group" aria-label={`${label}?`}>
      <p>Cancel this order? This can't be undone. {note}</p>
      <button type="button" className="secondary" autoFocus onClick={() => setAsking(false)}>
        Keep it
      </button>
      <button type="button" disabled={change.isPending} onClick={() => change.mutate({ id, type: 'cancel' })}>
        Yes, cancel it
      </button>
    </div>
  )
}

/** Says how the last change of an order went. */
export function OrderChangeResult({ change }: { change: OrderChange }) {
  return (
    <div className="toast">
      <ChangeError error={change.error} />
      <div role="status">
        {change.isSuccess && (
          // The key restarts the fade after another order.
          <p key={change.submittedAt} className="notice fades">
            Order {numberOf(change.variables.id)} is {change.variables.type === 'ship' ? 'marked as shipped' : 'cancelled'}.
          </p>
        )}
      </div>
    </div>
  )
}
