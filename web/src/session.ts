import { useSyncExternalStore } from 'react'

/**
 * The API has no login, so the browser remembers which demo customer and basket it uses.
 * Other tabs share them.
 */
type Key = 'customerId' | 'basketId'

const listeners = new Set<() => void>()

export const getId = (key: Key) => localStorage.getItem(`shop.${key}`)

export function setId(key: Key, id: string | null) {
  if (id) localStorage.setItem(`shop.${key}`, id)
  else localStorage.removeItem(`shop.${key}`)
  listeners.forEach((listener) => listener())
}

export const useId = (key: Key) => useSyncExternalStore(subscribe, () => getId(key))

function subscribe(listener: () => void) {
  listeners.add(listener)
  window.addEventListener('storage', listener)
  return () => {
    listeners.delete(listener)
    window.removeEventListener('storage', listener)
  }
}
