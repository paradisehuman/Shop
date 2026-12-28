import { useLocation } from 'react-router'

/** What an emailed link carries after its #. The browser keeps that part to itself, so it is in no log. */
export function useEmailedLink() {
  const values = new URLSearchParams(useLocation().hash.slice(1))
  const accountId = values.get('account')
  const token = values.get('token')
  return accountId && token ? { accountId, token } : null
}
