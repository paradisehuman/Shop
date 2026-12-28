import type { FormEvent } from 'react'
import { useForgotPassword } from '../shop'
import { ChangeError } from '../ui'

export function ForgotPasswordPage() {
  const send = useForgotPassword()

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    send.mutate(String(new FormData(event.currentTarget).get('email')))
  }

  return (
    <>
      <title>Forgot your password? · Shop</title>
      <div className="card sign-in">
        <h1>Forgot your password?</h1>
        {send.isSuccess ? (
          // The same for every email, so that nobody can find out who has an account.
          <div role="status">
            <p>If {send.variables} has an account, a link is on its way.</p>
            <p className="muted">
              Nothing there after five minutes? Look in your spam folder, or check the spelling and ask again.
            </p>
          </div>
        ) : (
          <form onSubmit={submit}>
            <p>We can email you a link for choosing a new one.</p>
            <label>
              Email
              <input name="email" type="email" autoComplete="username" maxLength={256} required />
            </label>
            <ChangeError error={send.error} />
            <button type="submit" disabled={send.isPending}>
              Send link
            </button>
          </form>
        )}
      </div>
    </>
  )
}
