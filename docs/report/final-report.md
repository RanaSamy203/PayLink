# PayLink: Final Report (Phase 2)

Course project: CS352 Advanced Software Engineering. Repository tag: `final`.
**Page budget: 15 pages maximum.** The number after each heading is the page budget for that section.

> How to use this file: every **[TO FILL: who]** is a gap that only that person can fill with real facts
> (names, commit links, numbers from their own work). Do not invent text for another member's part.
> Export to PDF at the end (see the last section) and read the page count.

---

## 0. Team and roles (0.5 page)

The brief asks the report to say who led what. Roles rotated between phases.

| Member | Main modules and work | Phase 2 lead role |
|---|---|---|
| **[TO FILL: name]** (A) | Payment core: payment flow, idempotency, hold, timeout, Unknown, retries, refund | **[TO FILL]** |
| **[TO FILL: name]** (B) | Biller integration: adapters, factory, TopUpNet callback, ElectroCo v2 | **[TO FILL]** |
| **[TO FILL: name]** (C) | Finance, fraud checks, fees, audit log | **[TO FILL]** |
| Rawan (D) | DevOps, docs and QA: mocks and Docker, CI/CD, Notifications and Reconciliation services, ADRs, report | **[TO FILL: for example "Quality and DevOps lead"]** |

## 1. Introduction (0.5 page)

PayLink is a bill-payment and wallet backend for Egypt. Customers pay electricity, water and mobile bills from a wallet.
Because the system holds customers' money, the design goal is correctness first: no double charge, no negative balance,
and every money movement written to an audit log.

**[TO FILL: one paragraph in the team's own words: what was built, what is not built (for example NetCo batch,
the outbox table), and how to run it: `docker compose up --build`.]**

## 2. Architecture overview (2.5 pages)

PayLink is a modular monolith for the money core (`PayLink.Api`: accounts and wallet, catalog, payments, billers, fees)
plus two separate services that only react to events: **Notifications** and **Reconciliation**.
They talk through RabbitMQ (ADR 0001 and 0002). Each table has one owner and the services have no foreign keys
to each other's tables (ADR 0003).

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

**Why this shape.** A payment must never wait for an SMS provider, and a new consumer of payment events must not change
the payment code. **Cost:** a broker, event contracts, and care about duplicate and lost events
(known limit: there is no outbox table yet, so an event published after a commit can be lost if the broker is down).

### 2.1 Modules

| Module | Responsibility | Where |
|---|---|---|
| Accounts and Wallet | Customers, wallets, ledger, holds, top-ups, refunds | `src/PayLink.Api/Modules/Finance/` |
| Biller Catalog | Billers, services, input fields, limits | `src/PayLink.Api/Modules/Catalog/` |
| Payment Processing | Life cycle, idempotency, orchestration | `src/PayLink.Api/Modules/Payments/` |
| Biller Integration | One adapter per biller, timeout, retry, callback | `src/PayLink.Api/Modules/BillerIntegration/` |
| Fees and Commissions | Fee strategies, promotion, agent commission | `src/PayLink.Api/Modules/Finance/Fees.cs` |
| Fraud Checks | Chain of rules before the hold | `src/PayLink.Api/Modules/Finance/FraudChecks.cs` |
| Notifications | SMS and push with retry (separate service) | `src/PayLink.Notifications/` |
| Reconciliation | Nightly comparison with settlement files (separate service) | `src/PayLink.Reconciliation/` |

### 2.2 Architecture decisions

| ADR | Decision | Alternatives compared |
|---|---|---|
| 0001 Architecture style | **[TO FILL: one line from `docs/adr/0001-architecture-style.md`]** | **[TO FILL]** |
| 0002 How modules communicate | **[TO FILL: one line from `docs/adr/0002-module-communication.md`]** | **[TO FILL]** |
| 0003 Who owns which data | **[TO FILL: one line from `docs/adr/0003-data-ownership.md`]** | **[TO FILL]** |

Performance, availability and modifiability analysis: see `docs/architecture-analysis.md` (one page).
**[TO FILL: two sentences summarising its conclusion.]**

## 3. Design pattern catalogue (2.5 pages)

The table below is also in `docs/patterns/README.md`. Each pattern has its own note (problem, code before,
AI refactoring prompt and answer, critique, final code) in `docs/patterns/`.

| Pattern | Used for | Folders | Note | Owner |
|---|---|---|---|---|
| State | Payment life cycle | `src/PayLink.Api/Modules/Payments/Domain/` | `state.md` | **[TO FILL]** |
| Adapter | One class per biller hides its protocol | `src/PayLink.Api/Modules/BillerIntegration/Adapters/` | `adapter-factory.md` | **[TO FILL]** |
| Factory | Chooses the adapter for a biller | `src/PayLink.Api/Modules/BillerIntegration/BillerAdapterFactory.cs` | `adapter-factory.md` | **[TO FILL]** |
| Strategy | Fee calculation | `src/PayLink.Api/Modules/Finance/Fees.cs` | `strategy.md` | **[TO FILL]** |
| Chain of Responsibility | Fraud checks | `src/PayLink.Api/Modules/Finance/FraudChecks.cs` | `chain-of-responsibility.md` | **[TO FILL]** |
| Observer | Notifications and Reconciliation react to events | `src/PayLink.Contracts/`, `src/PayLink.Infrastructure/Messaging/`, `src/PayLink.Notifications/`, `src/PayLink.Reconciliation/` | `observer-event-subscribers.md` | Rawan |

**[TO FILL by each owner: two sentences on the main finding from their critique of the AI refactoring.]**

## 4. Change request: ElectroCo API v2 (1 page)

ElectroCo announced a new API: new field names, amounts in piasters instead of pounds, and signed requests
(HMAC-SHA256 of the body, headers `X-ElectroCo-KeyId` and `X-ElectroCo-Signature`).
The brief requires that only the ElectroCo integration changes.

**[TO FILL by B: the exact list of files changed, with the commit link.]**

| File | Why it changed |
|---|---|
| **[TO FILL]** | **[TO FILL]** |

Proof that the other modules did not change (run on the repository and paste the output):

```bash
git diff --stat <commit-before-v2> <commit-after-v2>
```

**[TO FILL by B: paste the output. Every changed path should be under `BillerIntegration/` or in configuration.]**

## 5. Tests and coverage (1.5 pages)

### 5.1 Hard cases

One automated test for each of the 8 hard cases of brief section 2.7.

| # | Situation | Test (class and method) | Owner |
|---|---|---|---|
| 1 | The same payment is sent twice | **[TO FILL: A]** | A |
| 2 | ElectroCo takes 12 seconds, the payment becomes Unknown and money stays held | **[TO FILL: A]** (the mock supports `X-Simulate-Delay-Seconds`, see `docs/mocks.md`) | A |
| 3 | AquaCo refuses with an error code | **[TO FILL: B]** | B |
| 4 | Two payments at the same moment, balance covers one | **[TO FILL: C]** | C |
| 5 | The SMS provider is down when a payment completes | `NotificationServiceTests`: `SmsProviderDown_SmsIsPendingForRetryAndPushStillGoesOut`, `AfterThreeFailedRetries_TheMessageIsUndelivered`, `WhenTheProviderComesBack_TheRetryDelivers` | Rawan |
| 6 | TopUpNet calls the callback twice | **[TO FILL: B]** (the mock can send repeated callbacks, see `docs/mocks.md`) | B |
| 7 | The settlement file lists a payment PayLink has as Failed | `ReconciliationServiceTests`: `Reconcile_FlagsAPaymentThatPaylinkHasAsFailed`; `ReconciliationEngineTests`: `PaymentFailedAtPaylinkButPaidAtBiller_IsAStatusMismatch` | Rawan |
| 8 | A new biller is added | **[TO FILL: B]** | B |

### 5.2 Coverage

The pipeline fails the build below 70% line coverage on domain logic (`scripts/check_coverage.py`).
Excluded from the measure: migrations, database mappings, `Program.cs`, HTTP endpoints, DI modules, background loops
and the RabbitMQ adapter.

| Measure | Value |
|---|---|
| Line coverage on domain logic (latest pipeline run) | **[TO FILL: copy the number from the final green run of the `build-and-test` job]** (it was 90.1%, 566 of 628 lines, when both services were added) |
| Number of tests | **[TO FILL: from the final run]** (92 on 17 December, before the Payments tests were added) |

### 5.3 TDD evidence

For at least 3 features the commit history shows the failing test first, then the code, then the cleanup.

| Feature | Failing test commit | Code commit | Cleanup commit |
|---|---|---|---|
| **[TO FILL]** | **[TO FILL: link]** | **[TO FILL: link]** | **[TO FILL: link]** |
| **[TO FILL]** | | | |
| **[TO FILL]** | | | |

## 6. Pipeline and local deployment (1.5 pages)

GitHub Actions workflow `.github/workflows/ci.yml`:

1. **build-and-test:** restore, format check (`dotnet format --verify-no-changes`), build, tests with coverage,
   and the 70% gate. The report is uploaded as an artifact.
2. **docker-smoke-test:** builds all images (API, Notifications, Reconciliation and the three mock billers),
   starts the whole stack with `docker compose up --wait`, checks `/health` of every service with `scripts/health-check.sh`,
   sends a sample payment event and checks that notifications appear (proves the event flow), and runs a reconciliation.
3. **deploy (main only):** `scripts/deploy.sh` on the self-hosted runner: keeps the running images as `:previous`,
   builds, starts, health-checks, and rolls back by itself on failure (`scripts/rollback.sh`).

**Rollback step (documented):** `bash scripts/rollback.sh` restores the `:previous` images. See `docs/deployment.md`.

**Deployment comparison:** local Docker Compose against a cloud virtual machine and a managed container service
(cost, scaling, risk): see `docs/deployment-comparison.md` (one page).

## 7. Lessons about AI (1.5 pages)

Numbers come from `docs/prompt-log.md`. Update them on the day of submission, after every member added their entries.

| | Phase 1 | Phase 2 |
|---|---|---|
| Entries in the prompt log | 9 | **[TO FILL: recount; 8 at the time of writing, all by Rawan]** |
| First answer accepted | 4 | **[TO FILL; 3 at the time of writing]** |
| Fixed or rejected after the first answer | 5 | **[TO FILL; 5 at the time of writing]** |

Examples from our own log (Rawan's entries; add one or two from each other member):

- **Where it helped:** it wrote the first version of Notifications and Reconciliation with their tests, the three ADRs
  and the deploy scripts. After one fix, the build and the tests passed.
- **Where it failed:** it forgot the Swagger package in two projects (6 build errors); it called a polling loop a
  "Command" pattern in a comment (we removed the wording and claim only Observer); it proposed a second set of mock billers
  while the team already had its own in `mocks/` (rejected); on 18 December its first compose draft added biller
  URLs and timeouts to the API settings, although they already live in the catalog seed
  (`V002__seed_billers.sql`), which would have created two sources of truth (fixed).
- **It could not compile or run .NET or Docker** in most sessions, so everything had to be built and tested by us
  or by the pipeline.
- **Rule we used:** nothing is trusted until the build, the tests and the pipeline have run.

**[TO FILL by A, B, C: one failure and one success each, with the date of the prompt-log row.]**

## 8. Conclusion and known limits (0.5 page)

**[TO FILL: three or four honest sentences. Candidates from the project: no outbox table (events can be lost if the
broker is down), NetCo batch biller not built, AquaCo mock speaks JSON and not SOAP-style XML, cloud prices are
orders of magnitude only.]**

---

## Before submitting: checklist for this report

- [ ] Every **[TO FILL]** is replaced (search the file for `TO FILL`).
- [ ] Coverage and test numbers come from the final green pipeline run on the `final` tag.
- [ ] `docs/deployment-comparison.md` says 8 containers (it still says 5).
- [ ] The prompt-log numbers in section 7 match `docs/prompt-log.md`.
- [ ] Page count is 15 or less.

### Export to PDF

```bash
# with pandoc installed (check with: pandoc --version)
pandoc docs/report/final-report.md -o docs/report/final-report.pdf
```

If pandoc is not installed: open the `.md` in VS Code (Markdown Preview) or on GitHub, and print to PDF from the browser.
Mermaid diagrams render on GitHub; if the PDF export does not draw them, take a screenshot of the diagram and add it.
