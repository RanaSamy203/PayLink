# Design patterns in PayLink

Each pattern has a short note (problem, code before, AI refactoring prompt and answer, critique, final code).
This table maps every pattern to the folders of the repository.

| Pattern | Used for | Folders in the repository | Note |
|---|---|---|---|
| State | Payment life cycle (brief section 2.5) | `src/PayLink.Api/Modules/Payments/Domain/` (`Payment.cs`, `States/`), tests in `tests/PayLink.Tests/Payments/Domain/` | [state.md](state.md) |
| Adapter | One class per biller hides its protocol | `src/PayLink.Api/Modules/BillerIntegration/Adapters/`, `.../BillerIntegration/Contracts/` | [adapter-factory.md](adapter-factory.md) |
| Factory | Chooses the adapter for a biller | `src/PayLink.Api/Modules/BillerIntegration/BillerAdapterFactory.cs` | [adapter-factory.md](adapter-factory.md) |
| Strategy | Fee calculation (fixed, percentage, tiered, promotion) | `src/PayLink.Api/Modules/Finance/Fees.cs`, tests in `tests/PayLink.Tests/Finance/` | [strategy.md](strategy.md) |
| Chain of Responsibility | Fraud checks before the money is held | `src/PayLink.Api/Modules/Finance/FraudChecks.cs`, tests in `tests/PayLink.Tests/Finance/` | [chain-of-responsibility.md](chain-of-responsibility.md) |
| Observer | Notifications and Reconciliation react to payment events | `src/PayLink.Contracts/`, `src/PayLink.Infrastructure/Messaging/`, `src/PayLink.Notifications/`, `src/PayLink.Reconciliation/` | [observer-event-subscribers.md](observer-event-subscribers.md) |

Command (retries) is only listed here if its note is added to this folder.
