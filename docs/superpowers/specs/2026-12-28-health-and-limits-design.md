# Health checks and request limits

Approved on 2026-12-28. This is the first of two parts of running the shop for real. Monitoring is the second.

## Why

I stopped parts of the stack and sent many requests, to see what happens:

| What happens | Result |
|---|---|
| The API stops | It stays down, and pages wait for more than 40 seconds without an answer |
| The API starts while the database is down | It crashes, and stays down after the database is back |
| The API starts while RabbitMQ is down | It answers nothing, and crashes after a minute |
| The stack has just started | The page is there before the API, and gets an error for the first seconds |
| One visitor registers 300 times | All succeed in 3 seconds, and the product list takes 120–340 ms instead of 5–10 ms |

A running shop already copes with a restart of the database or RabbitMQ.

## Design

One pull request, without a database change.

### Health check

`GET /health` tells how the API is doing:

```json
{ "status": "Healthy", "checks": { "database": "Healthy", "events": "Healthy" } }
```

- **database:** `Unhealthy`, with the status code 503, if the API can't reach it.
- **events:** `Degraded`, but still 200, if an event has waited for more than a minute. This is how a problem with RabbitMQ shows up. The shop can sell without RabbitMQ, so this is no reason to call it down.

It needs no sign-in and gives no reasons, only these words. Docker uses it to tell when the API is ready.

### Recovery

- All containers restart by themselves, also after the computer restarts, until someone stops them.
- The API opens without RabbitMQ and connects in the background, for as long as it takes. Events wait in the outbox.
- The UI starts when the API is ready.
- If the API can't be reached, nginx says so after 5 seconds. The page then shows its usual message with "Try again".

### Request limits

| Requests | Limit | For each |
|---|---|---|
| Signing in and registering | 20 a minute | address |
| All requests | 600 a minute | customer, or address for visitors |

- Above the limit, the API answers `429` with "Too many requests. Please try again in a minute." and a `Retry-After` header. The UI shows that message.
- Five wrong passwords still block an account for five minutes.
- Both numbers are settings under `RequestLimits`.
- The API sees every request come from nginx, so nginx tells it the visitor's address, and replaces one that the visitor made up.
- The API counts in memory. With several API containers, each would count on its own.

## Not included

- Monitoring, which is the second part.
- A server, HTTPS, real passwords and backups. They depend on where the shop would run.
- A customer who puts the whole stock in a basket. The limits don't prevent that, but the stock is back after 30 minutes.

## Approaches

- **Limits in the API (chosen):** it knows the customer, explains the error like all others, and the limits can be tested.
- **Limits in nginx:** requests are stopped earlier, but nginx knows only addresses, and customers who share one would share the limit.
- **For RabbitMQ, only restarting (not chosen):** the API would crash and start again until RabbitMQ is back, and the shop would be closed meanwhile.
