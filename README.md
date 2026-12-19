# PayLink

PayLink is a utility bill-payment and digital-wallet backend built with **.NET 10 (ASP.NET Core)**, **Entity Framework Core**, and **PostgreSQL**. It supports customers and agents paying bills through isolated biller adapters (`ElectroCo`, `ElectroCoV2`, `AquaCo`, `TopUpNet`) with append-only ledger accounting, fraud checks, asynchronous callbacks, background re-queries, notifications, and daily reconciliation.

---

## Quick Start (Two Commands)

**Prerequisites:** [Docker Desktop](https://www.docker.com/products/docker-desktop/) (with Docker Compose) and optionally the [.NET 10 SDK](https://dotnet.microsoft.com/download) for running tests locally.

1. **Start the full stack** (PostgreSQL, `PayLink.Api`, and the 3 `PayLink.MockBillers` containers):
   ```bash
   docker compose up --build
   ```
   - PayLink API: `http://localhost:8080` (health check: `http://localhost:8080/health`)
   - PostgreSQL: `localhost:5432`
   - Mock Billers: ElectroCo (`:8081`), AquaCo (`:8082`), TopUpNet (`:8083`)

2. **Run the automated test suite** (including all 8 §2.7 hard-case tests):
   ```bash
   dotnet test PayLink.slnx
   ```

### Rollback (Local Deployment)
If a deployment to `main` fails or introduces a regression, roll back to the previous working commit/tag and restart the containers:
```bash
git checkout <previous-commit-or-tag>
docker compose up -d --build
curl -fsS http://localhost:8080/health
```

---

## Architecture & Modules

PayLink is structured as a **Layered Modular Monolith** (see [docs/adr/](docs/adr/)):

| Module | Path | Responsibility |
|---|---|---|
| **Accounts** | `src/PayLink.Api/Modules/Accounts/` | Accounts, verification levels (`Basic`/`Verified`), wallets, append-only `ledger_entries` |
| **Catalog** | `src/PayLink.Api/Modules/Catalog/` | Billers, services, required input fields, amount limits |
| **Fees** | `src/PayLink.Api/Modules/Fees/` | Fee calculation strategies (`Fixed`, `Percentage`, `Tiered`), promotions, agent commissions |
| **Payments** | `src/PayLink.Api/Modules/Payments/` | Payment lifecycle (`State`), fraud checks (`Chain of Responsibility`), idempotency, holds, refunds |
| **BillerIntegration** | `src/PayLink.Api/Modules/BillerIntegration/` | `Factory + Adapter` (`ElectroCoGateway`, `ElectroCoV2Gateway`, `AquaCoGateway`, `TopUpNetGateway`), callbacks, `Command` re-query job |
| **Fraud** | `src/PayLink.Api/Modules/Fraud/` | Velocity & support account blocks |
| **Notifications** | `src/PayLink.Api/Modules/Notifications/` | `Observer` subscriber (`PaymentNotificationHandler`), channel `Adapter`s, 3-retry dispatcher |
| **Reconciliation** | `src/PayLink.Api/Modules/Reconciliation/` | CSV/JSON settlement file `Strategy` parsers, discrepancy flagging (`StateConflict`, `AmountDifferent`, etc.) |
| **Audit** | `src/PayLink.Api/Modules/Audit/` | Immutable audit trail for money movements and admin/support actions |

---

## Design Patterns Used

- **State:** `Modules/Payments/Domain/PaymentStates.cs`, `Payment.cs`
- **Chain of Responsibility:** `Modules/Payments/Application/Checks/`
- **Factory + Adapter (Billers):** `Modules/BillerIntegration/Application/` & `Adapters/` (`ElectroCoGateway`, `ElectroCoV2Gateway`, `AquaCoGateway`, `TopUpNetGateway`)
- **Strategy:** `Modules/Fees/Application/` (`IFeeStrategy`) & `Modules/Reconciliation/Application/` (`ISettlementFileParser`)
- **Observer:** `Modules/Payments/Application/Events/` & `Modules/Notifications/Application/PaymentNotificationHandler.cs`
- **Command:** `Modules/BillerIntegration/Application/Commands/` (`IBillerCommand`, `ReQueryPaymentCommand`, `UnknownPaymentReQueryJob`)
- **Adapter (Notifications):** `Modules/Notifications/Application/INotificationSender.cs`
- **Facade:** `Controllers/SupportAndReportsController.cs` (`GET /api/v1/support/payments/{reference}`)

---

## Documentation

- [Requirements & Decisions](docs/requirements.md)
- [API Reference](docs/Api-EndPoints/paylink-api.md) ([HTML view](docs/Api-EndPoints/paylink-api.html))
- [Architecture Decision Records & Quality Analysis](docs/adr/)
- [Design Diagrams](docs/Design/)
- [User Stories](docs/User_Stories/)
- [Prompt Log](docs/prompt-log.md)
