# Monitoring

**Goal:** See which requests are slow or fail, and why, without reading the logs of a container.

**Architecture:** `ShopMonitoring` sets up OpenTelemetry for the API. It is off unless `OTEL_EXPORTER_OTLP_ENDPOINT` is set, which both stacks do. The Aspire dashboard receives and shows everything.

**Spec:** `docs/superpowers/specs/2026-12-28-monitoring-design.md`

## Global Constraints

- The shop never depends on the dashboard.
- No personal data in traces, metrics or logs.
- `compose.yaml` and `infra` change together.

## Review Focus

- The shop must start and sell while the dashboard is down.
- An idle shop must leave no traces.
- A visitor must not be able to hide a request from the traces with a header.
- Registering and signing in must not leave an email or password anywhere.

### Task 1: The API reports

**Files:** `Infrastructure/Monitoring/ShopMonitoring.cs`, `Infrastructure/Monitoring/ShopMetrics.cs`, `EventBus.cs`, `RabbitMqDomainEventDispatcher.cs`, `Program.cs`, `Shop.csproj`; tests in `Api/MonitoringTests.cs`

### Task 2: The dashboard

**Files:** `compose.yaml`, `infra/main.tf`, `infra/variables.tf`, `infra/outputs.tf`

### Task 3: Docs and the smoke test

**Files:** `README.md`, `CLAUDE.md`, `docs/adr/adr.md`, `scripts/smoke-test.sh`

- [x] Run all tests, look at the dashboard, stop it while the shop runs, and apply the Terraform stack
