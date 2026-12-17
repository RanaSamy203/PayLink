# Pattern note: Observer (event subscribers)

Owner: Rawan.

## 1. Problem
When a payment reaches Completed, Failed or Unknown, other parts of the system must react: the customer gets an SMS and a push message (Notifications),
and Reconciliation keeps a copy of the payment. If Payment Processing called them directly, then:
- a slow or broken SMS provider would slow down or fail the payment (hard case 5 says the payment must still complete);
- Payment Processing would have to know every module that cares about a payment, so each new one (a new channel, a new report) would change the payment code (NFR-4, hard case 8).

## 2. Code before (what we would have written without the pattern)
This is a baseline for the comparison, not code that was committed:
```csharp
// inside the payment flow, after the biller confirmed
payment.TransitionTo(PaymentStatus.Completed);
await db.SaveChangesAsync();
await smsProvider.SendAsync(customer.Phone, $"Payment {payment.Reference} completed");   // payment waits for the SMS provider
await pushProvider.SendAsync(customer.Id, "Payment completed");
await reconciliationRepository.AddAsync(payment);                                      // payment code knows Reconciliation
```

## 3. AI refactoring prompt and answer
Prompt (summary): "Payment Processing must not call Notifications or Reconciliation. Use an event bus so that they react to payment events; they must ignore duplicate events and a failed SMS must never affect the payment. Docker Compose with RabbitMQ."
Answer (summary): an `IEventBus` interface with an in-memory and a RabbitMQ version; events with an `EventId`; one subscriber class per service; a `processed_events` table to ignore repeats; a retry loop for failed messages.

## 4. Critique of the AI answer
Points found during the review (checked against the code):
- **Wrong or overclaimed:** a code comment called the retry loop the "Command" pattern. It is a polling worker, so the comment was removed.
- **Risky:** the event is published after the database commit, so if the broker is down at that moment the event is lost. Known limit, written in ADR 0002; the fix is an outbox table.
- **Risky:** delivery is at least once, so duplicates will happen. This is why every consumer stores the `EventId` it handled (tests: `TheSameEventTwice_IsHandledOnce`).
- **Risky:** events can arrive out of order; Reconciliation ignores an event older than the last one it saw (tests: `Projection_IgnoresAnEventOlderThanTheLastOne`).
- **Not verified by the AI:** the RabbitMQ client calls could not be compiled or run by the AI; I checked them with the Docker smoke test in CI (an event published by the API became notifications in the other service).
- **Unnecessary / development only:** the `/api/dev/events` endpoints exist only to demo the flow before Payment Processing publishes real events; they are mapped only in the Development environment.

## 5. Final code
| Role in the pattern | Where |
|---|---|
| Subject (publishes events) | `src/PayLink.Contracts/IEventBus.cs`, `src/PayLink.Infrastructure/Messaging/` (in-memory and RabbitMQ) |
| Event types | `src/PayLink.Contracts/Events.cs` |
| Observer 1: send messages | `src/PayLink.Notifications/Services/BackgroundServices.cs` (`PaymentEventSubscriber`), `NotificationService.cs` |
| Observer 2: keep a copy of the payments | `src/PayLink.Reconciliation/Services/BackgroundServices.cs` (`PaymentProjectionSubscriber`), `PaymentProjectionService.cs` |
| Tests | `tests/PayLink.Tests/Notifications/`, `tests/PayLink.Tests/Reconciliation/`, `tests/PayLink.Tests/Messaging/` |

Pattern-to-folder row for the team table: **Observer** -> `src/PayLink.Contracts`, `src/PayLink.Infrastructure/Messaging`, `src/PayLink.Notifications`, `src/PayLink.Reconciliation`.
