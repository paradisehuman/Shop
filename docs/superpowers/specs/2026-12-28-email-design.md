# Email

Approved on 2026-12-28, with shopping allowed before an email is confirmed.

## Why

The shop can't send email. A customer who forgets their password can't get back into their account, nobody knows whether an address belongs to the person who registered it, and there is no receipt for a purchase.

## Design

Two pull requests: sending email with what accounts need, then order confirmations.

### 1. Sending email, for accounts

**Sending**

- An email is saved in the database first. A background job sends it and deletes the row.
- Without an answer from the email server, everything waits and the job tries again every 30 seconds. If the server refuses one email, only that one waits, for five minutes at first and then longer each time. After a day, the job gives up, because the link in it has expired by then.
- An email can arrive twice if the app stops right after sending it. Several copies of the API never send the same email at the same time.
- Emails are plain text.

**Forgotten password**

- The sign-in page links to a page that asks for the email and always gives the same answer, so it doesn't tell whether an email has an account.
- The emailed link works once, for one day.
- A new password unblocks an account that was blocked by wrong ones, signs out other devices within a minute, and confirms the email, because the link came through it.

**Confirming an email**

- New customers get a link that works for one day. The page behind it has a button, because some email programs open links by themselves.
- Until then, a note in the shop offers to send the link again. Everything else works as before.
- The admin's email comes from the settings and counts as confirmed.

**Safety**

- One email of each kind for a customer every five minutes, so nobody can flood an inbox.
- The address in a link comes from the settings, never from the request, which a stranger could change.
- The secret in a link comes after a `#`, which browsers keep to themselves, so it is in no log.
- Emails don't contain the first name. Someone could register a stranger's email with an advert as their name.
- No addresses in logs or in the monitoring.

**Running it**

- Both stacks get one more container, Mailpit, on http://localhost:8025. It catches all emails and shows them, so nothing reaches real people. A real email service needs only other settings.
- `/health` says `Degraded` when emails wait for more than five minutes.

### 2. Order confirmations

After a purchase, the customer gets an email with the items, the prices and what they paid. It goes only to confirmed addresses, because a typo would show the purchase to a stranger.

## Not included

- Changing an email address, and newsletters.
- A real email service. It depends on where the shop would run.
- Hiding in the registration form whether an email has an account. It has to say why it refuses one.

## Approaches

- **Save, then send in the background (chosen):** a failure delays an email but doesn't lose it, and no page waits for the email server.
- **Send from the event consumers:** less code, but a consumer that fails is tried five times within a moment, and then the event stays in an error queue that nothing reads.
- **Send during the request:** the simplest, but the page waits for the email server, and an email is lost if sending fails.
- **Confirm before shopping:** every customer would have a working address, but some would leave before they buy.
