import { afterEach, expect, test, vi } from 'vitest'

afterEach(() => vi.unstubAllEnvs())

test.each([
  ['America/New_York', 'Dec 27, 2026, 2:15 PM'],
  ['Asia/Tokyo', 'Dec 28, 2026, 4:15 AM'],
])('in %s, a date in UTC is shown as %s', async (timeZone, expected) => {
  vi.stubEnv('TZ', timeZone)
  vi.resetModules()
  const { dateTime } = await import('./dates')

  // Some versions of Node put a narrow space before AM and PM.
  expect(dateTime('2026-12-27T19:15:00.1234567Z').replace(/\s/g, ' ')).toBe(expected)
})
