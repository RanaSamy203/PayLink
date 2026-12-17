# ADR 0003: Who owns which data

Status: accepted (approved by the team in the pull request that contains this file). Date: 2026-12-12.

## Context
All modules use one SQL Server database. Without a rule, any module could write any table and the services could not be separated later.

## Options
| Option | For | Against |
|---|---|---|
| A. Shared tables, any module may read and write | Fastest to write. | Hidden coupling; one change breaks several modules; cannot split into services. |
| B. One database per service | Strongest isolation. | More containers and connections; harder to run on a laptop; cross-service reports need copies anyway. |
| C. One database, but every table has one owner. Only the owner writes it. Others use the owner's interface or its events | Easy to run and back up. Ownership is clear and can be checked in review. | Needs discipline; nothing in the database enforces it. |

## Decision
Option C.

| Owner | Tables |
|---|---|
| Accounts and Wallet (Member 1) | wallets, customers, agents, staff_users, verification_requests, ledger_entries, holds, top_ups, audit_logs |
| Fees and Commissions (Member 1) | fee_rules, fee_tiers, promotions, commissions, system_settings |
| Payment Processing (Member 2) | payments, payment_status_changes, bill_inquiries, biller_calls, biller_callbacks, refund_requests |
| Biller Catalog (Member 3) | billers, biller_services, service_input_fields |
| Notifications (Member 3) | message_templates, notifications |
| Reconciliation (Member 3) | reconciliation_payments, settlement_files, settlement_records, reconciliation_reports, reconciliation_differences |
| Shared helper | processed_events (one row per consumer and event), schema_migrations |

Rules:
1. A service never has a foreign key to a table it does not own. Notifications refers to `payment_id`, and Reconciliation to
   `payment_reference` and `biller_code`, as plain values.
2. Reconciliation keeps its own copy of the payments (`reconciliation_payments`), built from the payment events, instead of reading `payments`.
3. Each module owns its migrations: SQL scripts in `Modules/<Name>/Migrations` (or `Migrations` in a service), applied at start-up.
   (Payments uses EF Core migrations. Both kinds can live in the same database because the tables do not overlap.)

## Consequences
- Differences from `docs/design/er-diagram.mmd`: `notifications.payment_id` has no foreign key; `reconciliation_differences` uses
  `payment_reference` instead of `payment_id`; `settlement_files` uses `biller_code` instead of `biller_id`; new table `reconciliation_payments`,
  new table `processed_events`, new column `reconciliation_reports.error_message`.
- `biller_services.fee_rule_id` has no foreign key yet; the Fees module adds it in its own migration.
