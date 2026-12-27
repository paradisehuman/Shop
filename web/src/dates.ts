const format = new Intl.DateTimeFormat('en-US', { dateStyle: 'medium', timeStyle: 'short' })

/** Shows a date from the API in the visitor's own time zone. */
export const dateTime = (iso: string) => format.format(new Date(iso))
