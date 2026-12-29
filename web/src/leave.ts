/** Leaves the shop for the payment page. */
export function leaveTo(url: string) {
  // The browser's "Back" can bring this page back exactly as it was left, still saying that it is leaving.
  window.addEventListener('pageshow', (event) => {
    if (event.persisted) window.location.reload()
  })
  window.location.assign(url)
}
