import { expect, test, vi } from 'vitest'
import { leaveTo } from './leave'

test('a page that the browser brings back after leaving is loaded again', () => {
  const location = { assign: vi.fn(), reload: vi.fn() }
  vi.stubGlobal('location', location)

  leaveTo('http://payments.test/pay/1')
  expect(location.assign).toHaveBeenCalledExactlyOnceWith('http://payments.test/pay/1')

  window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: false }))
  expect(location.reload).not.toHaveBeenCalled()
  window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }))
  expect(location.reload).toHaveBeenCalledOnce()
})
