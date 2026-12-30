import { type FormEvent, useRef, useState } from 'react'
import { dateTime } from './dates'
import { money } from './money'
import { AskFirst, numberOf } from './orders'
import { type useChangeReturn, type useOrders, useReturnAddress } from './shop'
import { LoadError } from './ui'

type Order = NonNullable<ReturnType<typeof useOrders>['data']>[number]
type OrderReturn = Order['returns'][number]
type ReturnChange = ReturnType<typeof useChangeReturn>

export const itemsOf = (parcel: { items: { quantity: number; productTitle: string }[] }) =>
  parcel.items.map((item) => `${item.quantity} × ${item.productTitle}`).join(', ')

/** What the customer has sent back or will send back. */
export function OrderReturns({ order, change }: { order: Order; change: ReturnChange }) {
  return order.returns.map((parcel) => {
    const isExpected = parcel.status === 'EXPECTED'
    const hasMoney = !!order.payment && parcel.amount > 0
    return (
      <div key={parcel.id} className="return">
        <p>
          Return: {itemsOf(parcel)}
          {isExpected && hasMoney && `, ${money(parcel.amount)} back when it arrives`}
        </p>
        {!(isExpected && hasMoney) && <p className="label">{statusLabel(parcel)}</p>}
        {isExpected && (
          <>
            <Withdraw order={order} parcel={parcel} change={change} />
            <SendTo />
          </>
        )}
      </div>
    )
  })
}

/** Asks first only if the items could not be returned again. */
function Withdraw({ order, parcel, change }: { order: Order; parcel: OrderReturn; change: ReturnChange }) {
  const label = `Withdraw return of ${itemsOf(parcel)} from order ${numberOf(order.id)}`
  const withdraw = () => change.mutate({ type: 'withdraw', orderId: order.id, id: parcel.id })

  if (isOver(order)) {
    return (
      <AskFirst
        action="Withdraw"
        label={label}
        question="Withdraw this return? The time is over, so you can't return these items again."
        yes="Yes, withdraw it"
        isPending={change.isPending}
        onYes={withdraw}
      />
    )
  }
  return (
    <button type="button" className="quiet" disabled={change.isPending} aria-label={label} onClick={withdraw}>
      Withdraw
    </button>
  )
}

const isOver = ({ returnableUntil }: Order) => !!returnableUntil && new Date(returnableUntil) < new Date()

function statusLabel({ status, amount }: OrderReturn) {
  switch (status) {
    case 'EXPECTED':
      return 'Not arrived yet'
    case 'ARRIVED':
      return 'Arrived'
    case 'REFUNDING':
      return 'Refund on its way'
    case 'REFUNDED':
      return `Refunded ${money(amount)}`
    case 'WITHDRAWN':
      return 'Withdrawn'
    case 'CLOSED':
      return 'Closed by the shop'
  }
}

function SendTo() {
  const { data: address, error, refetch } = useReturnAddress()
  if (address) return <p className="muted">Send it to: {address}</p>
  return error && <LoadError error={new Error("We can't show where to send it right now.")} onRetry={refetch} />
}

/** The way to return items, while there is time and something left. */
export function ReturnItems({ order, change }: { order: Order; change: ReturnChange }) {
  /** Null until the first click, so that the button takes the focus only when it comes back. */
  const [isOpen, setIsOpen] = useState<boolean | null>(null)
  /** The second click of a double click comes before the button is disabled, and would register another return. */
  const isSending = useRef(false)
  const label = `Return items of order ${numberOf(order.id)}`
  const items = order.items.map((item) => ({ ...item, left: item.quantity - returnedQuantity(order, item.productId) })).filter(({ left }) => left > 0)

  if (items.length === 0 || !order.returnableUntil) return null
  if (!isOpen) {
    // A form that is open stays, also when the time is over. The shop then says so.
    if (isOver(order)) return null
    return (
      <button type="button" className="secondary" aria-label={label} autoFocus={isOpen === false} onClick={() => setIsOpen(true)}>
        Return items
      </button>
    )
  }

  function register(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (isSending.current) return
    isSending.current = true
    const chosen = new FormData(event.currentTarget)
    change
      .mutateAsync({
        type: 'register',
        orderId: order.id,
        items: items
          .map(({ productId }) => ({ productId, quantity: Number(chosen.get(productId)) }))
          .filter(({ quantity }) => quantity > 0),
      })
      .then(
        () => setIsOpen(false),
        () => {}, // The page shows the error.
      )
      .finally(() => (isSending.current = false))
  }

  return (
    <form className="return-items" aria-label={label} onSubmit={register}>
      <p>
        What do you send back? {order.payment && 'You get back what you paid for them when they arrive. '}
        Choose by {dateTime(order.returnableUntil)}. The parcel may arrive later.
      </p>
      {items.map(({ productId, productTitle, left }, index) => (
        <label key={productId}>
          {productTitle}, up to {left}
          <input type="number" name={productId} defaultValue={0} min={0} max={left} required autoFocus={index === 0} />
        </label>
      ))}
      {!order.usedDiscount && <p>If you return everything, the 5% off your next purchase goes too.</p>}
      <button
        type="button"
        className="secondary"
        disabled={change.isPending}
        onClick={() => {
          setIsOpen(false)
          change.reset()
        }}
      >
        Keep everything
      </button>
      <button disabled={change.isPending}>Return these items</button>
    </form>
  )
}

/** Without the returns that ended, because their items can be returned again. */
const returnedQuantity = (order: Order, productId: string) =>
  order.returns
    .filter(({ status }) => status !== 'WITHDRAWN' && status !== 'CLOSED')
    .flatMap(({ items }) => items)
    .filter((item) => item.productId === productId)
    .reduce((sum, { quantity }) => sum + quantity, 0)
