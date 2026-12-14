# ADR 0001: Architecture style

Status: proposed (needs review by all three members). Date: 2026-12-12. Deciders: Members 1, 2 and 3.

## Context
PayLink must be correct with money, easy to extend with new billers, and handle the busiest day of the month.
The brief asks for a layered or hexagonal modular monolith first, then Notifications and Reconciliation in an
event-driven or service-based style, running in Docker Compose. We have one week and three people.

## Options
| Option | For | Against |
|---|---|---|
| A. One modular monolith only | Simplest to build, test and deploy. One transaction for money movements. | Does not meet the brief (no event-driven evolution). A slow SMS provider shares the process with payments. |
| B. Full microservices (one service per module) | Strongest isolation and independent scaling. | Money movements (wallet, hold, payment) would need distributed transactions. Too much work for one week and three people. |
| C. Modular monolith for the money core + two separate services (Notifications, Reconciliation) fed by events | Payments, wallet and ledger stay in one database transaction. The parts that can lag (messages, nightly comparison) are decoupled, so an SMS outage cannot fail a payment. Meets the brief. | Needs a broker, event contracts and care about duplicate events. Two more containers. |

## Decision
Option C. `PayLink.Api` is the modular monolith (Accounts and Wallet, Biller Catalog, Payment Processing,
Biller Integration, Fees, Fraud). `PayLink.Notifications` and `PayLink.Reconciliation` are separate services that
only read events from RabbitMQ and have their own endpoints and tables.

## Consequences
- A payment never waits for a notification: Payment Processing publishes an event and moves on.
- Every consumer must ignore a repeated event (the event id is stored in `processed_events`).
- Docker Compose has more services, and the health check must cover all of them.
- Later, other modules can be extracted the same way, because they already talk through interfaces and events.
