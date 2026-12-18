# ADR-002: Inter-Module Communication — Synchronous Interfaces + In-Process Observer Events

- **Status:** Accepted
- **Date:** 2026-12-18
- **Decision Drivers:** Decoupling Payment Processing from Notifications and Biller Implementations (§2.7 cases 5 & 8), surviving provider outages without rolling back committed payments, and supporting a clean evolution path to an external message broker (§3.4).

## Context

Modules inside PayLink need to collaborate in two distinct ways:
1. **Request-path orchestration (synchronous):** `PaymentService` must validate fraud rules, quote fees, hold funds, and call a biller adapter within the same user request.
2. **Post-commit reactions (asynchronous / decoupled):** Once a payment reaches `Completed`, `Failed`, or `Unknown`, Notifications must send SMS and Push alerts (with 3 retries) without risking or delaying the payment transaction (§2.7 case 5). Similarly, `Unknown` re-queries and settlement reconciliation must trigger the exact same outcome logic.

## Options Considered

### Option A: Synchronous Application Interfaces + In-Process Observer (`IPaymentEventPublisher`) (Chosen)
- Synchronous steps use explicit interfaces and application services (`IBillerGatewayFactory`, `FeeQuoteService`, `PaymentOutcomeService`).
- Post-commit notifications use the **Observer pattern**: `PaymentOutcomeService` publishes `PaymentCompleted`, `PaymentFailed`, and `PaymentUnknown` via `IPaymentEventPublisher` **after** `tx.CommitAsync()`. `InProcessPaymentEventPublisher` catches and logs any subscriber error so a failing SMS provider never affects the payment.
- Background re-queries use the **Command pattern** (`UnknownPaymentReQueryJob` + `ReQueryPaymentCommand`) polling persisted `Unknown` state.

- **Pros:**
  - Zero external broker infrastructure required during early delivery while keeping strict decoupling (`Payments` never references `Notifications`).
  - `PaymentOutcomeService` commits the database transaction *before* events fire, preserving money correctness even if a subscriber fails.
  - Swapping `InProcessPaymentEventPublisher` for a RabbitMQ/Kafka/Service Bus publisher requires changing only one DI registration in `Program.cs`.
- **Cons:**
  - In-process event dispatch runs inside the API process; if the container crashes mid-notification retry, that in-flight notification is not automatically re-queued unless backed by an outbox or broker.

### Option B: External Message Broker (RabbitMQ / Kafka) + Outbox from Day 1
Every module communicates over a persistent message broker with an outbox table in PostgreSQL.

- **Pros:**
  - Full durable queuing, backpressure, and independent consumer scaling for Notifications and Reconciliation.
  - Survives process crashes between payment commit and notification delivery.
- **Cons:**
  - Adds broker container management, dead-letter queue configuration, serialization contracts, and integration test complexity up front.

### Option C: Direct Method Calls Everywhere (Tight Coupling)
`PaymentOutcomeService` directly calls `NotificationDispatcher` and specific biller classes (`ElectroCoGateway`, `AquaCoGateway`).

- **Pros:**
  - Fewer interfaces.
- **Cons:**
  - Violates NFR-4 and §2.7 cases 5 & 8: an unhandled exception in notification code could abort payment processing, and adding a biller or notification channel forces edits inside `Payments`.

## Decision

We choose **Option A** for the current release, explicitly designed around `IPaymentEventPublisher` / `IPaymentEventHandler` and `IBillerGatewayFactory` so that **Notifications** and **Reconciliation** can evolve to an external message broker (Option B) in the next step without modifying any payment domain or application code.

## Consequences

- **Positive:** `Payments` has zero compile-time dependency on `Notifications` or any biller protocol. All 3 outcome entry points (`PaymentService`, `TopUpNetCallbackService`, `ReQueryPaymentCommand`, and `ReconciliationService`) share `PaymentOutcomeService`.
- **Evolution Plan:** Introduce an `OutboxMessages` table + RabbitMQ consumer worker for `PaymentNotificationHandler` and async `ReconciliationService` file processing when moving from single-node compose to multi-instance deployment.
