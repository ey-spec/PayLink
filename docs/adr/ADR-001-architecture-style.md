# ADR-001: Architecture Style — Layered Modular Monolith

- **Status:** Accepted
- **Date:** 2026-12-18
- **Decision Drivers:** Correctness with money (ACID transactions across wallet/ledger/payments), modifiability when adding billers or changing ElectroCo v2 (NFR-4), delivery within a 3-week Phase 2 window, and clear module boundaries (§3.1).

## Context

PayLink must orchestrate a single bill payment across multiple business capabilities—Accounts & Wallet, Fraud Checks, Fees & Commissions, Payment Processing, Biller Integration, Notifications, Audit, and Reconciliation—while guaranteeing zero double charges and zero negative balances under concurrency (§2.7 case 4, NFR-1).

We need an architecture style that enforces strict module separation and testability without introducing distributed transaction complexity too early.

## Options Considered

### Option A: Layered Modular Monolith (Chosen)
A single ASP.NET Core deployable (`PayLink.Api`) divided into cohesive domain modules under `Modules/<ModuleName>/{Domain, Application, Persistence}` plus thin HTTP `Controllers/` and shared `Infrastructure/`.

- **Pros:**
  - **Single-database ACID transactions:** Fraud limit checks, wallet row locking (`SELECT ... FOR UPDATE`), ledger `Hold` entries, and `Payment` state transitions execute inside one PostgreSQL transaction.
  - **Strong internal boundaries:** Each module encapsulates its own domain entities, application services, and EF Core `IEntityTypeConfiguration` classes, communicating via clear C# interfaces (`IBillerGatewayFactory`, `IPaymentEventPublisher`, `PaymentOutcomeService`).
  - **Low operational overhead:** One API container + mock billers + PostgreSQL in `docker-compose.yml`, fast local CI/CD, and straightforward debugging.
- **Cons:**
  - Modules scale together inside one process rather than independently.
  - Requires team discipline (and tests) so modules do not bypass interfaces and couple directly to another module's internals.

### Option B: Microservices per Module
Split Accounts, Payments, Biller Integration, Notifications, and Reconciliation into independent HTTP/gRPC services with separate deployables.

- **Pros:**
  - Independent scaling and deployment per module.
  - Physical enforcement of module boundaries.
- **Cons:**
  - **Distributed money correctness:** Holding funds in Accounts while creating a Payment and recording a Commission would require Saga orchestration or 2PC, increasing failure modes and risking inconsistent balances.
  - **High Phase 2 overhead:** 6–8 extra Dockerfiles, service discovery, inter-service auth, and distributed tracing inside a 3-week schedule.

### Option C: Traditional Technical 3-Tier Monolith (Controllers → Services → Repositories)
Organize the entire codebase strictly by technical layer (`Models/`, `Services/`, `Repositories/`) rather than business modules.

- **Pros:**
  - Familiar structure for small CRUD apps.
- **Cons:**
  - Poor domain cohesion: wallet, biller, fee, and reconciliation classes mix together, making it harder to satisfy §3.1 ("Each module has its own package or service, its own tests and a clear public interface").

## Decision

We adopt a **Layered Modular Monolith** (Option A) for `PayLink.Api`, alongside standalone containerized mock biller servers (`PayLink.MockBillers`).

Each module owns its `Domain`, `Application`, and `Persistence` folders, while cross-cutting concerns (`Auth`, `Persistence`, `Time`) reside in `Infrastructure/`.

## Consequences

- **Positive:** Atomic wallet holds, state transitions, and ledger entries are guaranteed by PostgreSQL transactions without distributed locking. Adding a new biller (`ElectroCoV2Gateway`) or fee rule affects only one module.
- **Negative / Evolution Path:** If Notifications or Reconciliation later need independent scaling or asynchronous worker isolation, their Observer/Command boundaries (`IPaymentEventHandler`, `IReQueryCommandStore`) already allow extracting them into standalone workers/services over a message broker (see ADR-002).
