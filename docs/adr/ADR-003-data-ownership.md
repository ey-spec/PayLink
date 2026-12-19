# ADR-003: Data Ownership — Logical Module Ownership in a Single PostgreSQL Database

- **Status:** Accepted
- **Date:** 2026-12-18
- **Decision Drivers:** Append-only ledger integrity (FR-5, D-22), atomic concurrency control (`SELECT ... FOR UPDATE` on wallets and payments, D-33), database-enforced uniqueness (D-9, D-15), and strict ownership boundaries per module.

## Context

PayLink stores 20+ relational tables across 8 modules (`accounts`, `wallets`, `ledger_entries`, `billers`, `biller_services`, `input_fields`, `fee_rules`, `promotions`, `commissions`, `config_settings`, `payments`, `payment_state_changes`, `idempotency_records`, `bill_inquiries`, `biller_calls`, `biller_callbacks`, `notifications`, `notification_templates`, `notification_attempts`, `account_blocks`, `refund_requests`, `settlement_files`, `settlement_entries`, `reconciliation_reports`, `reconciliation_items`, `audit_records`).

We must decide how tables are owned, migrated, and queried across modules.

## Options Considered

### Option A: Single PostgreSQL Database with Logical Module Ownership (Chosen)
All tables live in one PostgreSQL database managed via EF Core migrations in `Infrastructure/Persistence/Migrations/`. Each module defines its own entities and `IEntityTypeConfiguration<T>` inside `Modules/<Module>/Persistence/`, and foreign keys use `DeleteBehavior.Restrict` so financial records are never cascade-deleted.

| Module | Owned Tables (Logical Write Owner) |
|---|---|
| **Accounts** | `accounts`, `wallets`, `ledger_entries` |
| **Catalog** | `billers`, `biller_services`, `input_fields` |
| **Fees** | `fee_rules`, `promotions`, `commissions`, `config_settings` |
| **Payments** | `payments`, `payment_state_changes`, `idempotency_records`, `bill_inquiries` |
| **BillerIntegration** | `biller_calls`, `biller_callbacks` |
| **Fraud** | `account_blocks` |
| **Notifications** | `notification_templates`, `notifications`, `notification_attempts` |
| **Reconciliation** | `settlement_files`, `settlement_entries`, `reconciliation_reports`, `reconciliation_items` |
| **Audit** | `audit_records` |

- **Pros:**
  - **Strong consistency & row-level locks:** `PaymentService.HoldAsync` locks `wallets` (`FOR UPDATE`), checks `ledger_entries` and `payments`, and inserts `Hold` + `PaymentStateChange` in one ACID transaction.
  - **Database-level invariants:** Unique indexes on `(account_id, key)` (idempotency), `commissions.payment_id` (D-9), `payments.inquiry_id` (D-32), and `(payment_id, attempt_no)` (`biller_calls`) prevent duplicates even under race conditions.
  - **Simple schema evolution:** Single migration pipeline via EF Core.
- **Cons:**
  - Read-side facades like `GET /api/v1/support/payments/{reference}` query across tables directly via `PayLinkDbContext` rather than module APIs.
  - Splitting a module into a separate service later requires replacing cross-module joins with API/event projections.

### Option B: Database-per-Module (Separate Schemas/Instances + Eventual Consistency)
Each module runs its own isolated database with zero foreign keys or joins across module boundaries.

- **Pros:**
  - Complete physical storage isolation and independent database scaling.
- **Cons:**
  - Cannot enforce atomic cross-module transactions (e.g., creating a `Payment` while writing a `Hold` `LedgerEntry` and `Commission` + `FeeIncome` atomically).
  - Support timeline queries (`GET /support/payments/{reference}`) and daily admin reports would require materialized read-model replication.

### Option C: Shared Mutable Balance Columns (`wallets.balance`)
Store mutable `available_balance` and `held_balance` columns directly on `wallets` updated by multiple modules.

- **Pros:**
  - Simpler balance reads (`SELECT available_balance`).
- **Cons:**
  - Violates FR-5 ("Every balance change creates a ledger entry; balances are computed from the ledger") and risks silent drift if a code path updates balance without writing a ledger entry.

## Decision

We adopt **Option A**: one PostgreSQL database with **logical per-module write ownership**, append-only `ledger_entries` (`available_delta`, `held_delta`, D-22), `DeleteBehavior.Restrict` on all foreign keys, and explicit `SELECT ... FOR UPDATE` row locks on `wallets` and `payments` (D-33).

## Consequences

- **Positive:** Zero negative balances and zero double commissions are enforced at both application (State pattern + locks) and database (unique constraints + `Restrict` FKs) layers.
- **Discipline Rule:** Only the owning module writes to its tables (e.g., only `PaymentOutcomeService` / `WalletsController` / `RefundService` append `LedgerEntry` rows; only `Notifications` writes `NotificationAttempt` rows). Cross-module reads are permitted only in read-only Facade/reporting queries (`SupportAndReportsController`).
