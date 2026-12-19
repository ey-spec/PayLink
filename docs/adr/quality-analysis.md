# Architecture Quality Analysis (Performance, Availability & Modifiability)

This 1-page quality analysis evaluates the architectural choices documented in **ADR-001**, **ADR-002**, and **ADR-003** against PayLink's non-functional requirements (§3.3).

---

## 1. Performance (Target: 100 payments/sec sustained, fast inquiry & checkout)

- **Strengths of our choice:**
  - In-process module calls eliminate network hops and serialization overhead between `PaymentService`, `PaymentCheckChain`, `FeeCalculator`, and `PaymentOutcomeService`.
  - Read queries use `.AsNoTracking()`, and `HoldAsync` / `PaymentOutcomeService` lock only the single customer `wallet` or `payment` row (`SELECT ... FOR UPDATE`) rather than table-level locks, allowing payments for different customers to execute in parallel.
  - `HttpClient` instances for `ElectroCoGateway`, `ElectroCoV2Gateway`, `AquaCoGateway`, and `TopUpNetGateway` are managed via `AddHttpClient`, reusing pooled connections.
- **Risks & Mitigations:**
  - **Synchronous post-commit notification retries:** Because `InProcessPaymentEventPublisher` runs synchronously inside the request scope, 3 notification retries could hold an HTTP worker thread if an external SMS gateway times out slowly. *Mitigation:* Enforcing short HTTP timeouts on notification adapters and evolving Notifications to an outbox/broker worker (ADR-002) moves retry latency completely off the payment HTTP thread.
  - **Ledger aggregation (`SUM`):** Summing `ledger_entries` per transaction scales linearly with history; indexing `(wallet_id, created_at)` keeps per-wallet queries fast.

## 2. Availability & Resilience (Target: one biller outage must not stop other billers)

- **Strengths of our choice:**
  - **Bulkhead via per-caller timeouts:** `PaymentService` and `ReQueryPaymentCommand` enforce `BillerTimeoutSeconds` (10s default) via `CancellationTokenSource` on every external biller call. A slow or down biller (e.g., ElectroCo taking 12s) transitions only that payment to `Unknown`, leaving AquaCo and TopUpNet unaffected.
  - **Post-commit fault isolation:** `InProcessPaymentEventPublisher` wraps every `IPaymentEventHandler` in a `try/catch`, ensuring an SMS/Push provider outage never fails or rolls back an already-committed payment (§2.7 case 5).
  - **Restart-safe recovery:** `UnknownPaymentReQueryJob` computes due re-queries (1, 5, 15 min) from persisted `payments`, `payment_state_changes`, and `biller_calls.attempt_no`, so pending retries survive container restarts.
- **Risks & Mitigations:**
  - **Single API replica:** Running one `api` container in `docker-compose.yml` is a single point of failure for live traffic. Because `PayLink.Api` holds no in-memory payment or retry state (only PostgreSQL does), running multiple API replicas behind a load balancer is safe—unique indexes (`biller_calls (payment_id, attempt_no)`, `idempotency_records (account_id, key)`) and `FOR UPDATE` row locks prevent duplicate execution across replicas.

## 3. Modifiability (Target: adding a biller or changing ElectroCo v2 touches only BillerIntegration)

- **Strengths of our choice:**
  - **Biller Isolation (Factory + Adapter):** `PaymentService`, `InquiriesController`, and `ReQueryPaymentCommand` depend only on `IBillerGatewayFactory` and `IBillerGateway`. Supporting **ElectroCo v2** (changed JSON fields, amounts in piasters, HMAC-SHA256 request signing) was implemented purely by adding `ElectroCoV2Gateway` in `Modules/BillerIntegration/Application/Adapters/` and registering it in `Program.cs`—**zero lines changed** in Payments, Fees, Accounts, Fraud, Notifications, or Reconciliation.
  - **Pluggable Rules & Channels:**
    - New fraud check → one `PaymentCheckHandler` in `Modules/Payments/Application/Checks/`.
    - New fee rule → one `IFeeStrategy` in `Modules/Fees/Application/`.
    - New notification channel (e.g., `Email`) → one `INotificationSender` adapter in `Modules/Notifications/Application/`.
    - New settlement format → one `ISettlementFileParser` in `Modules/Reconciliation/Application/`.
- **Trade-off:**
  - Modular monolith discipline relies on code review and folder boundaries rather than separate repositories/packages, which is well-suited for a single engineering team while keeping refactoring friction low.
