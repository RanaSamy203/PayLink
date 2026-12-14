# Quality analysis of the architecture (one page)

Choice: modular monolith for the money core, plus Notifications and Reconciliation as event-driven services (ADR 0001 to 0003).

## Performance (target: 100 payments per second for 1 minute, NFR-2)
- The payment path is one process and one database transaction for hold and ledger entries, so there is no network hop between wallet and payment.
- Notifications and Reconciliation are off the payment path: the API only publishes an event (a few milliseconds, one broker call).
- Risks: the single SQL Server is the bottleneck (the ledger and holds are hot tables); AquaCo answers in 2 to 4 seconds, so a request thread waits for it.
  Mitigations: short transactions, indexes on `payments(reference)` and `(customer_id, idempotency_key)`, async biller calls, and a load test with k6 or Locust before the demo.

## Availability (target: a biller outage does not stop other billers, NFR-3)
- Each biller has its own adapter and timeout (10 seconds), so a failing biller affects only its own payments, which become Unknown and are re-queried.
- If a notification provider is down, the payment is still Completed; messages are retried 3 times and then marked undelivered.
- If RabbitMQ is down, payments still work but events are lost (known gap: no outbox yet). If Notifications or Reconciliation is down, RabbitMQ keeps the events in their queues until the service is back.
- Single points of failure in the local deployment: one SQL Server, one broker, one API container.

## Modifiability (target: a new biller touches only Biller Integration and configuration, NFR-4)
- A biller is a row in the catalog plus one adapter class chosen by a factory. The ElectroCo v2 change touches only its adapter.
- A new notification channel is one provider class and one template row. A new event consumer is one new subscriber and does not change the publisher.
- Cost: the event contracts are shared, so changing an event needs all three members to agree.

## Summary
| Quality | Strength | Main risk |
|---|---|---|
| Performance | Short payment path, work moved off it | One database; slow biller (AquaCo) |
| Availability | Failures stay inside one biller or one service | No outbox, so events can be lost if the broker is down at publish time |
| Modifiability | Clear interfaces, one owner per table | Shared event contracts need coordination |
