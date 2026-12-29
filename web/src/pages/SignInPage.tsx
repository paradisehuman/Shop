import type { FormEvent } from 'react'
import { Link, Navigate, useLocation } from 'react-router'
import { useMe, useSignIn } from '../shop'
import { ChangeError } from '../ui'

/** Signing in and registering. A visitor who chose an item gets it into their basket right after, or an email when it is back. */
export function SignInPage({ isNew = false }: { isNew?: boolean }) {
  const { state } = useLocation()
  const { data: me } = useMe()
  const signIn = useSignIn()
  const title = isNew ? 'Create an account' : 'Sign in'

  if (me && signIn.isIdle) return <Navigate to={state?.from ?? '/'} replace />

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const field = (name: string) => String(form.get(name))
    signIn.mutate({
      firstName: isNew ? field('firstName') : undefined,
      email: field('email'),
      password: field('password'),
      product: state?.product,
      remind: state?.remind,
      from: state?.from,
    })
  }

  return (
    <>
      <title>{`${title} · Shop`}</title>
      <div className="card sign-in">
        <h1>{title}</h1>
        {state?.product && (
          <p>
            {state.remind
              ? `${title} to get an email when ${state.product.title} is back.`
              : `${title} to add ${state.product.title} to your basket.`}
          </p>
        )}
        <form onSubmit={submit}>
          {isNew && (
            <label>
              First name
              <input name="firstName" autoComplete="given-name" required />
            </label>
          )}
          <label>
            Email
            <input name="email" type="email" autoComplete="username" maxLength={256} required />
          </label>
          <label>
            Password
            <input
              name="password"
              type="password"
              autoComplete={isNew ? 'new-password' : 'current-password'}
              minLength={isNew ? 8 : undefined}
              maxLength={128}
              aria-describedby={isNew ? 'password-hint' : undefined}
              required
            />
          </label>
          {isNew && (
            <p id="password-hint" className="muted">
              At least 8 characters.
            </p>
          )}
          <ChangeError error={signIn.error} />
          <button type="submit" disabled={signIn.isPending || signIn.isSuccess}>
            {isNew ? 'Create account' : 'Sign in'}
          </button>
        </form>
        {!isNew && <Link to="/forgot-password">Forgot your password?</Link>}
        {isNew ? (
          <p>
            Already have an account?{' '}
            <Link to="/sign-in" state={state}>
              Sign in
            </Link>
          </p>
        ) : (
          <p>
            New here?{' '}
            <Link to="/register" state={state}>
              Create an account
            </Link>
          </p>
        )}
      </div>
    </>
  )
}
