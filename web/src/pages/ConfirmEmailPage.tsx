import { Link } from 'react-router'
import { ConfirmEmailNote } from '../ConfirmEmailNote'
import { useEmailedLink } from '../emailedLink'
import { useConfirmEmail, useMe } from '../shop'
import { ChangeError, IncompleteLink } from '../ui'

/** Opens from the link in an email. It has a button, because some email programs open links by themselves. */
export function ConfirmEmailPage() {
  const link = useEmailedLink()
  const confirm = useConfirmEmail()
  const { data: me } = useMe()

  return (
    <>
      <title>Confirm your email · Shop</title>
      <div className="card sign-in">
        <h1>Confirm your email</h1>
        {confirm.isSuccess ? (
          <>
            <p role="status">Thank you, your email is confirmed.</p>
            <Link to="/">See the products</Link>
          </>
        ) : (
          <>
            {link ? (
              <>
                <ChangeError error={confirm.error} />
                <button type="button" disabled={confirm.isPending} onClick={() => confirm.mutate(link)}>
                  Confirm my email
                </button>
              </>
            ) : (
              <IncompleteLink />
            )}
            {(!link || confirm.isError) && (me ? <ConfirmEmailNote /> : <Link to="/sign-in">Sign in to ask for a new link</Link>)}
          </>
        )}
      </div>
    </>
  )
}
