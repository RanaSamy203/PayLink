# ADR 0002: How modules communicate

Status: accepted (approved by the team in the pull request that contains this file). Date: 2026-12-12.

## Context
Some calls need an answer now (Payment Processing needs the biller configuration to send a request).
Others only announce a fact (a payment completed) and the receiver can work later.

## Options
| Option | For | Against |
|---|---|---|
| A. Direct calls only | Simple, immediate. | Notifications and Reconciliation would be tied to the payment request: a slow or down provider slows or fails a payment. |
| B. HTTP between services | Familiar, each call is visible. | The caller waits and must handle the other side being down. Needs retries on both sides. |
| C. Events on a message broker (RabbitMQ) | The sender does not wait. Several services can receive the same event. Messages are kept while a receiver is down. | At-least-once delivery means duplicates. Harder to follow a flow. Needs a broker. |
| D. Kafka | Very high throughput, replay. | Heavy for this size. More to learn and run. |

## Decision
- **Inside the monolith:** direct calls through the interfaces in `PayLink.Contracts` (for example `IBillerCatalog`).
- **Between the monolith and the two services:** events on RabbitMQ (option C), through the `IEventBus` interface.
  `IEventBus` has an in-memory version (tests, and the first step of Phase 2) and a RabbitMQ version.
- One topic exchange `paylink.events`; the routing key is the event type name; each service has its own durable queue per event type;
  a message that fails twice goes to the dead-letter queue `paylink.dead-letter`.
- Events carry an `EventId`. Consumers store the ids they handled and ignore repeats.

## Consequences
- The event contracts (`docs/contracts.md`) are now a public interface: change them only by pull request reviewed by the other members.
- Known gap: an event is published after the database commit; if the broker is down at that moment the event is lost.
  The fix is an outbox table (write the event in the same transaction, publish it from a background job). Not done in Phase 2.
- Events can arrive out of order, so Reconciliation keeps the time of the last event per payment and ignores older ones.
