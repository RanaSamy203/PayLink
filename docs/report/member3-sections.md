# Report sections written by Rawan

## A. Architecture overview (event-driven part)
PayLink is a modular monolith for the money core (`PayLink.Api`: accounts and wallet, catalog, payments, billers, fees) plus two separate services that only react to events:
**Notifications** and **Reconciliation**. They talk through RabbitMQ (ADR 0001 and 0002). Each table has one owner; services have no foreign keys to each other's tables (ADR 0003).

```mermaid
flowchart LR
    API["PayLink.Api (modular monolith)"] -- "PaymentCompleted / Failed / Unknown" --> MQ[(RabbitMQ)]
    MQ --> N["Notifications service"]
    MQ --> R["Reconciliation service"]
    R -- "PaymentReconciledEvent" --> MQ
    MQ --> API
    API --> DB[(SQL Server)]
    N --> DB
    R --> DB
    API --> B1["ElectroCo mock"]
    API --> B2["AquaCo mock"]
    API --> B3["TopUpNet mock"]
    F["Settlement files (CSV)"] --> R
```

Why: the payment must never wait for an SMS provider, and a new consumer of payment events must not change the payment code. Cost: a broker, event contracts, and care about duplicate and lost events (known limit: no outbox yet).

## B. Notifications
- Subscribes to the three payment events and creates an SMS and a push message from templates stored in `message_templates`.
- A failed delivery is retried up to 3 more times (4 attempts) with a configurable delay, then marked `UNDELIVERED`; the payment is never changed (hard case 5).
- A repeated event is ignored by its `EventId` (`processed_events`).
- Tests: 8 test methods in `NotificationServiceTests` and 2 in `TemplateRendererTests`, including the provider-down, retry and repeated-event cases.

## C. Reconciliation
- Keeps its own copy of the payments, built from the events (no access to the Payment tables).
- Each night (02:00 Cairo time) it reads the settlement files, compares them with the payments and writes a report with the four difference types:
  missing at PayLink, missing at the biller, amount mismatch, status mismatch (hard case 7).
- A payment that was Unknown becomes Completed if the file lists it as paid, otherwise Failed, and a `PaymentReconciledEvent` is published for Payment Processing.
- A missing, empty or malformed file gives an INCOMPLETE report and changes nothing; it can be run again.
- Tests: 9 test methods in `ReconciliationEngineTests`, 7 in `SettlementCsvParserTests` and 10 in `ReconciliationServiceTests`.

## D. Pipeline (GitHub Actions)
1. **build-and-test:** restore, format check, build, tests with coverage. The build fails below 70% line coverage on domain logic. When both services were added, the result was **90.1% (566/628 lines)**.
   Excluded from the measure: migrations, database mappings, `Program.cs`, HTTP endpoints, DI modules, background loops and the RabbitMQ adapter.
2. **docker-smoke-test:** builds the images, starts all containers with `docker compose up --wait`, checks `/health` of every service, sends a sample payment event and checks that notifications appear (proves the event flow), and runs a reconciliation.
3. **deploy (main only):** `scripts/deploy.sh` on the self-hosted runner: keeps the running images as `:previous`, builds, starts, health-checks, and rolls back by itself on failure (`scripts/rollback.sh`).

## E. Deployment comparison
See `docs/deployment-comparison.md` (one page: local Docker Compose, one cloud VM, managed container service).

## F. Lessons about AI 
- Where it helped: it wrote the first version of both services with their tests, the three ADRs and the deploy scripts. After one fix (below), the build and the tests passed, and on 17 December the whole solution passed its 92 tests (`dotnet test`).
- Where it failed: in our prompt log, 5 of the 8 Phase 2 entries were fixed or rejected after the first answer. For example, it forgot the Swagger package in two projects (6 build errors), it called a polling loop a "Command" pattern in a comment, the coverage table first grouped everything as "other", and it proposed a second set of mock billers while the team already had its own in `mocks/` (rejected). It also could not compile or run .NET or Docker, so everything had to be built and tested by us or by the pipeline.
- Rule we used: nothing is trusted until the build, the tests and the pipeline have run.
