import { useState } from 'react'
import { tileOf } from './tile'

export function Loading() {
  return (
    <p className="muted" role="status">
      Loading…
    </p>
  )
}

export function LoadError({ error, onRetry }: { error: Error; onRetry: () => void }) {
  return (
    <div className="notice error" role="alert">
      <p>{error.message}</p>
      <button type="button" className="secondary" onClick={onRetry}>
        Try again
      </button>
    </div>
  )
}

export function ChangeError({ error }: { error: Error | null }) {
  return (
    error && (
      <p className="notice error" role="alert">
        {error.message}
      </p>
    )
  )
}

/** For a page that opens from an email, when the program that opened it left out a part of the address. */
export function IncompleteLink() {
  return <p>This link is not complete. Please open it from the email again, or copy all of it.</p>
}

/** The picture is free text in the API, so it may not be an image. The product's initial takes its place then. */
export function ProductPicture({ title, picture }: { title: string; picture: string }) {
  // The address that failed, because the admin can change it. A product without an address counts as failed.
  const [failed, setFailed] = useState('')
  return (
    <span className="picture" data-tile={tileOf(title)} aria-hidden="true">
      {picture === failed ? title.slice(0, 1) : <img src={picture} alt="" onError={() => setFailed(picture)} />}
    </span>
  )
}
