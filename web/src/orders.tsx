import { type ReactNode, useState } from 'react'
import type { useChangeOrder } from './shop'
import { ChangeError } from './ui'

/** What customers and the admin call an order. The emails use it too. */
export const numberOf = (id: string) => id.slice(0, 8)

type OrderChange = ReturnType<typeof useChangeOrder>

/** Asks before it cancels, because there is no way back. */
export function CancelOrder({ id, note, change }: { id: string; note?: string; change: OrderChange }) {
  return (
    <AskFirst
      action="Cancel order"
      label={`Cancel order ${numberOf(id)}`}
      question={`Cancel this order? This can't be undone. ${note ?? ''}`}
      yes="Yes, cancel it"
      isPending={change.isPending}
      onYes={() => change.mutate({ id, type: 'cancel' })}
    />
  )
}

type AskFirstProps = {
  /** The text of the button. */
  action: string
  /** Its name for screen readers, which also says what it is about. */
  label: string
  question: string
  yes: string
  no?: string
  /** For the main thing to do, which stands out. */
  isMain?: boolean
  isPending: boolean
  onYes: () => void
}

/** A button that asks before it does something. */
export function AskFirst({ action, label, question, yes, no = 'Keep it', isMain, isPending, onYes }: AskFirstProps) {
  /** Null until the first click, so that the button takes the focus only when it comes back. */
  const [asking, setAsking] = useState<boolean | null>(null)

  if (!asking) {
    return (
      <button
        type="button"
        className={isMain ? undefined : 'secondary'}
        aria-label={label}
        autoFocus={asking === false}
        onClick={() => setAsking(true)}
      >
        {action}
      </button>
    )
  }
  return (
    <div className="question" role="group" aria-label={`${label}?`}>
      <p>{question}</p>
      <button type="button" className="secondary" autoFocus onClick={() => setAsking(false)}>
        {no}
      </button>
      <button type="button" disabled={isPending} onClick={onYes}>
        {yes}
      </button>
    </div>
  )
}

/** Says how the last change of an order went. Other messages go inside, so that they don't cover each other. */
export function OrderChangeResult({ change, children }: { change: OrderChange; children?: ReactNode }) {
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
        {children}
      </div>
    </div>
  )
}
