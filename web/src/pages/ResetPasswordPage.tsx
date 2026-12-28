import type { FormEvent } from 'react'
import { Link } from 'react-router'
import { useEmailedLink } from '../emailedLink'
import { useResetPassword } from '../shop'
import { ChangeError, IncompleteLink } from '../ui'

/** Opens from the link in an email. */
export function ResetPasswordPage() {
  const link = useEmailedLink()
  const reset = useResetPassword()

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    reset.mutate({ ...link!, password: String(new FormData(event.currentTarget).get('password')) })
  }

  return (
    <>
      <title>Choose a new password · Shop</title>
      <div className="card sign-in">
        <h1>Choose a new password</h1>
        {reset.isSuccess ? (
          <>
            <p role="status">Your password is changed. Your other devices are signed out within a minute.</p>
            <Link to="/sign-in">Sign in</Link>
          </>
        ) : (
          <>
            {link ? (
              <form onSubmit={submit}>
                <label>
                  New password
                  <input
                    name="password"
                    type="password"
                    autoComplete="new-password"
                    minLength={8}
                    maxLength={128}
                    aria-describedby="password-hint"
                    required
                  />
                </label>
                <p id="password-hint" className="muted">
                  At least 8 characters.
                </p>
                <ChangeError error={reset.error} />
                <button type="submit" disabled={reset.isPending}>
                  Save password
                </button>
              </form>
            ) : (
              <IncompleteLink />
            )}
            {(!link || reset.isError) && <Link to="/forgot-password">Ask for a new link</Link>}
          </>
        )}
      </div>
    </>
  )
}
