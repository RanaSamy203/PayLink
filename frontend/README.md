# PayLink frontend

React, TypeScript and Vite frontend for the PayLink backend.

## Run locally

1. Start the backend services from the repository root:

   ```powershell
   docker compose up --build
   ```

   The API, Notifications and Reconciliation services listen on ports 8080, 8081 and 8082. Their health checks are exposed at `/health`.

2. In `frontend/`, copy `.env.example` to `.env.local` if you need to change the backend URLs. The default API base is `/api`.

3. Install dependencies and start Vite:

   ```powershell
   npm install
   npm run dev
   ```

   Open the Vite URL shown in the terminal (normally `http://localhost:5173`). The dev server proxies API requests to the local services, including Notifications and Reconciliation, so browser CORS configuration is not needed.

## Build and tests

```powershell
npm run build
npm test
```

The Vitest/MSW smoke test verifies the account, wallet top-up retry/idempotency, ledger, verification, and payment UI flow against contract-shaped mock responses. It is not a substitute for running the Docker-backed integration flow.

## Backend integration notes

- The API host serves Catalog, Accounts and Wallet endpoints. Notifications and Reconciliation run as separate services and are proxied by Vite to ports 8081 and 8082.
- Payment routes are declared in `../src/PayLink.Api/Modules/Payments/PaymentEndpoints.cs`, but the API host currently does not call `MapPaymentEndpoints()`. Payment inquiry, execution, lookup, and status history therefore cannot be confirmed against the running API. The payment screen uses only the route shapes declared in source and displays backend errors.
- The payment response DTO currently omits status history, and no fee-preview endpoint exists. The screen reports the server-calculated fee after a successful payment response; it does not invent a local fee.
- Biller adapter implementations are still placeholders in the backend, so real biller inquiries and payments require implementation there.
