# Monitoring

Approved on 2026-12-28. This is the second of two parts of running the shop for real. [Health checks and request limits](2026-12-28-health-and-limits-design.md) are the first.

## Why

`/health` tells that something is wrong, but not what. To find out why a page is slow or fails, someone has to read the logs of the container, and they don't say how long a request or a query took.

## Design

One pull request, without a database change.

### What the API reports

The API uses OpenTelemetry, a standard that many monitoring tools understand.

- **Traces:** one for each request, with the queries inside it and how long each took. GraphQL requests have the name of their query, such as `POST /graphql Products`, because they all have the same address. An event has its own trace, from sending to the end of its consumers.
- **Metrics:** the number, duration and errors of requests and queries, refused requests, memory, and `shop.events.waiting`, the number of events in the outbox.
- **Logs:** the same as in the container, linked to the request they belong to.

Left out on purpose:

- **Health checks and the queries of background jobs.** The outbox alone asks the database every second, which would bury the requests of customers. Errors of these jobs are in the logs, and their queries still count in the metrics.
- **Personal data.** Traces have the text of a query, but not its values. There are no emails, passwords or addresses of visitors.

### Where it goes

- The API sends it to the address in `OTEL_EXPORTER_OTLP_ENDPOINT`. Without that setting, it reports nothing.
- Both stacks get one more container, the Aspire dashboard, on http://localhost:18888. Opening it, sending to it and reading its API need a token, like the other services need a password.
- The dashboard keeps everything in memory, up to a limit, and forgets it on a restart.
- The shop doesn't depend on it. Without the dashboard, the API goes on and drops what it can't send.

## Not included

- Alerts and history. Another tool can take over from the dashboard with the one setting above.
- Errors in the browser.
- A link from a purchase to the events it caused. The outbox would have to store it, which needs a migration.

## Approaches

- **OpenTelemetry with the Aspire dashboard (chosen):** one more container, nothing to configure in it, and the API doesn't know which tool receives the data.
- **Prometheus and Grafana:** keep history and can send alerts, but are two more services, with dashboards to maintain, and show no single requests without a third one.
- **Only better logs:** nothing new to run, but no durations and no charts.
