# Mock billers

Three mock servers stand in for the billers in `docker compose`. Each one validates the request signature
(HMAC-SHA256 of the body, hex, in `X-<Biller>-Signature` with `X-<Biller>-KeyId`) and keeps what it accepted in memory,
so a repeated `paymentRef` returns the first result (idempotency).

| Mock | Compose service | Host port | Container address (used by the API) | Signing secret variable |
|---|---|---|---|---|
| ElectroCo | `electroco-mock` | 8083 | `http://electroco-mock:8080` | `ELECTROCO_SIGNING_SECRET` |
| AquaCo | `aquaco-mock` | 8092 | `http://aquaco-mock:8080` | `AQUACO_SIGNING_SECRET` |
| TopUpNet | `topupnet-mock` | 8093 | `http://topupnet-mock:8080` | `TOPUPNET_SIGNING_SECRET` |

ElectroCo test meters:

- `12345` — Sara Hassan, 350.00 EGP
- `67890` — Omar Ali, 125.50 EGP
- `123456` — Sara Hassan, 350.00 EGP
- `678901` — Omar Ali, 125.50 EGP

The container addresses and the 10 second timeout are stored in the catalog (`V002__seed_billers.sql`); the compose file
only passes the signing key and secret to the API (`Billers__<Biller>__KeyId` and `Billers__<Biller>__Secret`).
Every mock answers `GET /health`.

## Controls for the hard cases

Send these headers on `POST /api/v2/payments`:

| Header | Mock | Effect | Hard case |
|---|---|---|---|
| `X-Simulate-Failure: true` | all | The biller refuses the payment (`Failed` with its own error code) | 3 |
| `X-Simulate-Delay-Seconds: 12` | all | The payment is recorded, then the answer is delayed (1 to 60 seconds). A caller with a 10 second timeout gives up; asking again with the same `paymentRef` returns the recorded result | 2 |
| `X-Simulate-Async: true` | TopUpNet | Answers `Accepted` now and sends the final result to the callback URL later | 6 |
| `X-Callback-Url: <url>` | TopUpNet | Where the callback goes (default: `Simulate__CallbackUrl`) | 6 |
| `X-Simulate-Callback-Count: 2` | TopUpNet | Sends the same callback 2 times (1 to 5) | 6 |
| `X-Simulate-Callback-Delay-Seconds: 1` | TopUpNet | Delay before the callback (default 2) | 6 |

The callback is a signed `POST` with the same fields as a payment answer (`paymentRef`, `status`, `providerReference`, `message`).
After it is sent, asking for the same `paymentRef` returns the final status, so a retry of an `Unknown` payment can find it.

To make **every** TopUpNet payment asynchronous (as in the brief), start compose with `TOPUPNET_ASYNC=true`
and `TOPUPNET_CALLBACK_COUNT=1` (or `2` to test duplicates). Leave it off until the API has its callback endpoint
(`TOPUPNET_CALLBACK_URL`, default `http://paylink-api:8080/api/callbacks/topupnet`).

## Try it

```bash
docker compose up --build
curl http://localhost:8083/health
```
