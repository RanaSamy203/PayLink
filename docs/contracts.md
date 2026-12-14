# Module contracts

These are the agreed public interfaces between the three members. Code lives in `src/PayLink.Contracts`.
Change a contract only through a pull request that the other two members review.

## Biller Catalog (owner: Member 3, used by Member 2)

```csharp
public interface IBillerCatalog
{
    Task<IReadOnlyList<BillerServiceInfo>> GetActiveServicesAsync(CancellationToken ct = default);
    Task<BillerServiceInfo?> GetServiceAsync(Guid serviceId, CancellationToken ct = default);
}
```

- `GetServiceAsync` returns `null` when the service does not exist, is disabled, or belongs to a disabled biller.
  The payment flow must then reject the request (US-07, exceptional scenario).
- `BillerServiceInfo` carries everything the Biller Integration needs: biller code, protocol, base URL, timeout,
  min and max amount, whether a live inquiry exists, the required input fields and the `FeeRuleId` for the Fees module.
- Seed data (fixed ids): billers `A1000000-...-0001` ElectroCo, `...0002` AquaCo, `...0003` TopUpNet;
  services `B1000000-...-0001` electricity, `...0002` water, `...0003` mobile top-up.

## Events (Contracts/Events.cs)

| Event | Published by | Consumed by | Meaning |
|---|---|---|---|
| `PaymentCompletedEvent` | Payment Processing (Member 2) | Notifications, Reconciliation | Payment reached Completed |
| `PaymentFailedEvent` | Payment Processing (Member 2) | Notifications, Reconciliation | Payment reached Failed (reason inside) |
| `PaymentUnknownEvent` | Payment Processing (Member 2) | Notifications, Reconciliation | Biller timeout, payment is Unknown |
| `PaymentReconciledEvent` | Reconciliation (Member 3) | Payment Processing (Member 2) | Settlement file resolved an Unknown payment to Completed or Failed |
| `AdminActionPerformedEvent` | Catalog admin, Accounts, Fees | Audit log (Member 1) | Who did what, when and why (FR-25) |

Rules for every event:

1. `EventId` is unique. Delivery is **at least once**, so a consumer stores the `EventId` it handled and ignores a repeat.
2. Amounts are `decimal` in EGP with 2 decimals. Never use `double` or `float`.
3. Publish **after** the database change is committed. Never publish from inside a transaction that can still roll back.
4. The routing key is the event type name. Each subscriber (`notifications`, `reconciliation`, `payments`, `audit`) gets its own queue.

## Event bus

`IEventBus.PublishAsync` and `IEventBus.SubscribeAsync`. Set `Messaging:Provider` to `InMemory` (default, one process, used in tests)
or `RabbitMq` (docker compose). A message whose handler throws is retried once and then goes to the `paylink.dead-letter` queue.

## Database rules

- Every module owns its tables and is the only one that writes to them. Other modules use the module's interface or its events.
- Schema changes are SQL scripts named `V001__description.sql` in `Modules/<Name>/Migrations`, applied once at start-up
  and recorded in `schema_migrations`.

## Notifications and Reconciliation services (owner: Member 3)

- **Notifications** subscribes to `PaymentCompletedEvent`, `PaymentFailedEvent` and `PaymentUnknownEvent` and sends an SMS and a push message
  for each (templates in `message_templates`). A failed delivery is tried again up to 3 more times, then marked `UNDELIVERED`.
  `GET /api/notifications?paymentId=...` shows what was sent for a payment (support, FR-20).
- **Reconciliation** subscribes to the same three events and keeps a copy of every payment. Each night (02:00 Cairo time) it compares the files in
  `/data/settlements` (named `BILLERCODE_yyyy-MM-dd.csv`, columns `reference,amount,status,date`) with that copy. An Unknown payment found in the file
  as SUCCESS becomes Completed, otherwise Failed, and Reconciliation publishes `PaymentReconciledEvent`.
  **Member 2:** Payment Processing must subscribe to `PaymentReconciledEvent` and apply the result to the Unknown payment (Unknown to Completed, or Unknown to Failed, then the normal refund).
- Both services expose `/health` and Swagger.
