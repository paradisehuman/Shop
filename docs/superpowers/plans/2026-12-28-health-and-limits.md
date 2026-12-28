# Health Checks and Request Limits

**Goal:** The shop recovers by itself when a part fails, tells how it is doing, and one visitor can't slow it down for all.

**Architecture:** `EventBus` replaces `AddRebus` and connects to RabbitMQ in the background. ASP.NET Core's own health checks and rate limiter do the rest. The Dockerfile has the health check, so `compose.yaml` and `infra` share it.

**Spec:** `docs/superpowers/specs/2026-12-28-health-and-limits-design.md`

## Global Constraints

- RabbitMQ never decides whether the shop is up.
- `compose.yaml` and `infra` change together.
- The health check itself is never limited, and gives no details.

## Review Focus

- Events that were waiting while the API started without RabbitMQ must arrive afterwards, and once.
- The app must still stop quickly while it waits for RabbitMQ, and leave no connection behind that takes events.
- A visitor must not get a new limit by sending a made-up address.
- The UI must show the message about too many requests for reads too, which go through GraphQL.

### Task 1: Start without RabbitMQ

**Files:** `Infrastructure/EventBus.cs`, `Infrastructure/RabbitMqDomainEventDispatcher.cs`, `Program.cs`; test in `Api/RecoveryTests.cs`

Also stop the other background services quietly when a cancelled query ends with an ordinary error. Test in `BackgroundServiceTests.cs`.

### Task 2: The health check

**Files:** `Infrastructure/Health/DatabaseHealthCheck.cs`, `Infrastructure/Health/EventsHealthCheck.cs`, `Infrastructure/Health/HealthResponse.cs`, `Program.cs`; tests in `EventsHealthCheckTests.cs`, `Api/RecoveryTests.cs`

### Task 3: The limits

**Files:** `Infrastructure/RequestLimits.cs`, `Infrastructure/Options/RequestLimitsOptions.cs`, `AccountController.cs`, `Program.cs`, `appsettings.json`, `web/src/api.ts`; tests in `Api/RequestLimitTests.cs`, `web/src/App.test.tsx`

### Task 4: The containers

**Files:** `Shop/Dockerfile`, `compose.yaml`, `infra/main.tf`, `web/nginx.conf`

### Task 5: Docs and the smoke test

**Files:** `README.md`, `CLAUDE.md`, `docs/adr/adr.md`, `scripts/smoke-test.sh`

- The smoke test also restarts the API while RabbitMQ is down, and goes over the limit for sign-ins.
- [x] Run all tests, repeat the failures from the design note, and apply the Terraform stack
