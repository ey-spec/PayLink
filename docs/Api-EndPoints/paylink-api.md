# PayLink API Reference

Implemented REST API contract (**38 endpoints**: 37 under `/api/v1` + `/health`).

## Common rules
- All paths except `/health` start with `/api/v1`.
- Role and account id come from the JWT Bearer token (`JwtAuthenticationHandler`). A wrong role gets `403`, a missing/invalid token `401`.
- Money is an exact `decimal` with 2 places. Times are UTC; the daily limit calendar day is `Africa/Cairo`.
- Errors use RFC 7807 Problem Details (`400` invalid input, `404` not found, `409` conflict, `422` valid input refused by a business rule, `502` biller inquiry failure).
- Every money movement and admin action writes an `audit_records` row (US-36).

## 1. Login and accounts

### POST /auth/register (Public)
- Takes `phone`, `name`, `password`.
- Creates a Customer account (level Basic) and its wallet (0.00 available, 0.00 held).
- Returns 201 with the account id. 409 if the phone is already registered.
- Agents cannot register customers for them (D-8).

### POST /auth/login (Public, D-20)
- Takes `phone`, `password`. Returns a token carrying account id and role. 401 on wrong credentials.

### GET /me (Any authenticated user, D-20)
- Returns own id, name, phone, role and level.

### PATCH /admin/accounts/{id}/level (Admin)
- Upgrades Basic to Verified, so the daily limit goes from 5,000 to 30,000 EGP.
- Already Verified: 200, nothing changes, and the response says so.

## 2. Wallet

### GET /wallets/me (Customer, Agent)
- Returns `available` and `held`, both summed from ledger entries.

### GET /wallets/me/transactions?page&size (Customer, Agent)
- Returns ledger entries newest first: type, amount changes, date, payment reference. Empty list if none.

### POST /wallets/me/topups/card (Customer)
- Takes a simulated card token and `amount`.
- Success: writes a TOPUP entry and returns the new balance.
- Declined: 422 with the reason; no ledger entry.

### POST /agent/topups (Agent)
- Takes `customerPhone`, `amount`, after the agent receives the cash.
- Writes a TOPUP entry on the customer's wallet, recording the agent as the source. 404 unknown customer.

## 3. Biller catalog

### GET /billers (Customer, Agent)
- Lists active billers with their active services and required input fields.

### GET /billers/{id} (Customer, Agent)
- One biller with services, fields, minimum and maximum amounts. 404 if disabled or missing.

### POST /admin/billers (Admin)
- Takes `code`, `name`, `category`. Creates the biller. 409 if the code exists.

### PUT /admin/billers/{id} (Admin)
- Edits biller details. Applies to new payments.

### POST /admin/billers/{id}/services (Admin)
- Takes `name`, `inputFields`, `minAmount`, `maxAmount`. 400 if minimum is above maximum; nothing is saved.

### PUT /admin/services/{id} (Admin)
- Edits fields and amount limits, with the same validation.

### PATCH /admin/billers/{id}/status (Admin)
- Takes `active`. Disabling hides the biller and rejects new payments. Payments in progress continue.

### PATCH /admin/services/{id}/status (Admin)
- Same as above, for one service.

## 4. Fees and settings

### GET /admin/settings (Admin)
- Returns limits, timeout, retry times, commission rate and settlement safety margin.

### PUT /admin/settings/{key} (Admin)
- Takes `value`. Applies to new payments without redeploying. Audits old and new values. 400 if invalid.

### PUT /admin/services/{id}/fee-rule (Admin)
- Takes `type` (Fixed, Percentage, Tiered) and `params`. Replaces the service's rule.

### GET /admin/promotions (Admin)
- Lists promotion periods.

### POST /admin/promotions (Admin)
- Takes `billerId`, `startDate`, `endDate`. Fee is 0 for that biller in the period. 400 if the end is before the start.

## 5. Payments

### POST /inquiries (Customer, Agent)
- Takes `serviceId`, input values (for example meter number), and `customerPhone` when an agent asks.
- Asks the biller for the amount, calculates the fee, saves the quote.
- Returns `inquiryId`, `billAmount`, `fee`, `total`, `expiresAt`. No money moves. 502 if the biller fails; 400 for billers without live inquiry (e.g., TopUpNet).

### POST /payments (Customer, Agent)
- Takes the `Idempotency-Key` header and `inquiryId`, or `serviceId` and `amount` where there is no bill.
- Steps, in order:
  1. Look up (account, key). Same request again: return the current or first result. Different amount or biller: 409.
  2. Create the payment as Initiated with a unique reference.
  3. Check blocks, velocity, amount range, daily limit and disabled biller.
  4. In one transaction, check the limit and balance and hold the total.
  5. Call the biller with the reference.
- Results:
  - **Completed:** charge the hold, record fee income, credit 40% commission if an agent paid.
  - **Failed:** release the full hold, move to Refunded, notify with the reason.
  - **Unknown** (no answer in 10 s): keep the hold, re-query after 1, 5 and 15 minutes.
  - **SentToBiller** (TopUpNet accepted): wait for the callback.
  - **Rejected:** no money held; the reason is returned.
- Returns 201 for a new payment and 200 for a repeat, with `id`, `reference`, `state`, `reason`.

### GET /payments/{id} (the customer, or the agent who made it)
- Returns state, amounts and reference. 404 for anyone else.

## 6. Refunds of completed payments

A failed payment is refunded automatically and needs no endpoint.

### POST /payments/{id}/refund-requests (Customer)
- Takes `reason`. Creates a Pending request. 409 if not Completed or already refunded.

### GET /support/refund-requests?status (Support)
- Lists requests.

### POST /support/refund-requests/{id}/approve (Support)
- Returns the bill amount to the wallet through REFUND entries, paid by PayLink's SYSTEM wallet.
- Fee and commission are kept. The payment stays Completed. 409 if already decided.

### POST /support/refund-requests/{id}/reject (Support)
- Takes `reason`. Marks it Rejected; no money moves.

## 7. Account blocks

### GET /support/accounts?phone (Support)
- Finds an account and returns its active blocks.

### POST /support/accounts/{id}/blocks (Support)
- Takes `reason`. Adds a support block with no expiry. Payments in progress continue.

### DELETE /support/accounts/{id}/blocks (Support)
- Takes `reason`. Lifts all active blocks, velocity included, and audits each one.

## 8. Biller callbacks

### POST /callbacks/topupnet (TopUpNet)
- Takes `reference`, `status` (success or failed). Every call is logged.
- success: Sent or Unknown becomes Completed, once.
- failed: becomes Failed, hold released, then Refunded.
- Duplicate or final state: 200, ignored and logged. Unknown reference: 404.

## 9. Support, reconciliation, reports

### GET /support/payments/{reference} (Support)
- Returns the payment, agent, state changes, ledger entries, biller calls, retries and notification attempts.

### POST /support/reconciliations (Support)
- Uploads a settlement file with `billerId` and the covered period.
- Marks each item Matched, MissingInPaylink, MissingInFile, AmountDifferent or StateConflict.
- Unknown and listed as paid: Completed. Unknown, not listed and outside the safety margin: Failed, then Refunded.
- Failed or Refunded but listed as paid: flagged only; nothing changes.
- The same file again changes nothing. A bad file gets 400 and changes nothing.

### GET /support/reconciliations?date&billerId (Support)
- Lists reports.

### GET /support/reconciliations/{id} (Support)
- Returns the report's items, with both amounts and states.

### GET /admin/reports/daily?date (Admin)
- Returns payment count and amount, fees, commissions and failures per biller. Zeros for an empty day.

### GET /health (Public)
- Returns 200 while the application is running.

## Security note
- `POST /api/v1/callbacks/topupnet` is currently `[AllowAnonymous]` per D-23; callback shared-secret verification is planned before production deployment.
