import { useMe, useSendConfirmation } from './shop'
import { ChangeError } from './ui'

/** Reminds a customer whose email is not confirmed yet. They can shop anyway, but get no email about it. */
export function ConfirmEmailNote() {
  const { data: me } = useMe()
  const send = useSendConfirmation()
  if (!me || me.emailConfirmed) return null

  return (
    <aside className="notice confirm-email" aria-label="Confirm your email">
      {send.isSuccess ? (
        <p role="status">A new link is on its way to {me.email}.</p>
      ) : (
        <>
          <p>
            Please confirm your email with the link we sent to {me.email}. After that, you also get an email about every order.
          </p>
          <button type="button" className="secondary" disabled={send.isPending} onClick={() => send.mutate()}>
            Send it again
          </button>
        </>
      )}
      <ChangeError error={send.error} />
    </aside>
  )
}
