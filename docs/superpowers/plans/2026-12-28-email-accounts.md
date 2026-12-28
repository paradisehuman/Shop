# Email for accounts

**Goal:** Customers can choose a new password and confirm their email.

**Architecture:** `AccountEmails` writes an email with a link into the `Emails` table. `EmailBackgroundService` runs `EmailSender`, which sends it with MailKit and deletes the row. The confirmation of a new customer is written by the consumer of `CustomerCreatedEvent`, so registering stays one save.

**Spec:** `docs/superpowers/specs/2026-12-28-email-design.md`, part 1

## Global Constraints

- Shopping never waits for a confirmed email or for the email server.
- No email addresses in logs or traces.
- One save per request.
- `compose.yaml` and `infra` change together, and so do the GraphQL schema and its copy in `web`.

## Review Focus

- Ten requests at once for the same account must send one email.
- An address that the email server refuses must not hold up the others.
- A link must not work twice, or for another account.
- Asking for a password must look the same for an unknown email.
- The link must not follow a made-up `Host` header.

### Task 1: Save and send emails

**Files:** `Infrastructure/Email/EmailMessage.cs`, `EmailSender.cs`, `EmailBackgroundService.cs`, `Infrastructure/Options/EmailOptions.cs`, `Infrastructure/Health/EmailHealthCheck.cs`, `ShopDbContext.cs`, a migration, `Program.cs`, `appsettings.json`; tests in `EmailSenderTests.cs`, `EmailHealthCheckTests.cs`, `BackgroundServiceTests.cs`, `Api/EmailTests.cs`

### Task 2: Reset passwords and confirm emails

**Files:** `Domain/Contracts/IAccountEmails.cs`, `Infrastructure/Identity/AccountEmails.cs`, `AccountService.cs`, `Account.cs`, `AdminSetup.cs`, `AccountController.cs`, `Requests.cs`, `CustomerCreatedEventConsumer.cs`, `Views.cs`, `Query.cs`; tests in `Api/AccountEmailTests.cs`, `Api/MonitoringTests.cs`

### Task 3: The UI

**Files:** `web/schema.graphql`, `web/src/shop.ts`, `App.tsx`, `pages/SignInPage.tsx`, `pages/ForgotPasswordPage.tsx`, `pages/ResetPasswordPage.tsx`, `pages/ConfirmEmailPage.tsx`; tests in `App.test.tsx`

### Task 4: Mailpit, the docs and the smoke test

**Files:** `compose.yaml`, `infra/main.tf`, `infra/variables.tf`, `infra/outputs.tf`, `README.md`, `CLAUDE.md`, `docs/adr/adr.md`, `scripts/smoke-test.sh`

- [x] Run all tests, go through the pages by hand, stop Mailpit while the shop runs, and apply the Terraform stack
