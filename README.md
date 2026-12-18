# PayLink

PayLink - Digital Wallet and Bill Payment System (CS352 Advanced Software Engineering project).

## Requirements

- [Docker Desktop](https://www.docker.com/products/docker-desktop/) (to run the API and database)
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) (to build, test and format the code locally)

## Run the system

From a clean clone:

```bash
docker compose up --build
```

This starts eight containers:

| Container | What it is | Address |
|---|---|---|
| `paylink-api` | The PayLink API: accounts, catalog, payments (Swagger UI at `/swagger`, health at `/health`) | http://localhost:8080 |
| `paylink-notifications` | Notifications service: sends SMS and push messages when it receives payment events | http://localhost:8081 (`/swagger`) |
| `paylink-reconciliation` | Reconciliation service: compares settlement files with the payments | http://localhost:8082 (`/swagger`) |
| `paylink-electroco-mock` | Mock biller ElectroCo (electricity, REST JSON, signed requests) | http://localhost:8091 (`/health`) |
| `paylink-aquaco-mock` | Mock biller AquaCo (water) | http://localhost:8092 (`/health`) |
| `paylink-topupnet-mock` | Mock biller TopUpNet (mobile top-up, can answer asynchronously with a callback) | http://localhost:8093 (`/health`) |
| `paylink-database` | SQL Server 2022 (Developer edition) | `localhost,1433`, user `sa` |
| `paylink-broker` | RabbitMQ message broker (event bus) | `localhost:5672`, management page http://localhost:15672 |

The API waits until the database and the broker pass their health checks, and the two services wait for the API, which can take up to a minute on the first start. On start it creates the `PayLink` database and applies the SQL migration scripts. When it is up, http://localhost:8080 returns `Hello World!` and http://localhost:8080/health returns `Healthy`.

Stop everything with `docker compose down`. Add `-v` to also delete the database volume.

The mock billers and their controls for the hard cases (delay, failure, repeated callback) are described in [docs/mocks.md](docs/mocks.md).

### Try the event flow

In Development the API can publish sample payment events. This sends an event and shows the messages that Notifications created:

```bash
curl -X POST http://localhost:8080/api/dev/events/payment-completed -H "Content-Type: application/json" -d '{"reference":"DEMO-1"}'
curl http://localhost:8081/api/notifications
```

### Database password

`docker-compose.yml` uses development default passwords, so a clean clone starts with no extra setup. To use your own, copy `.env.example` to `.env` and change `MSSQL_SA_PASSWORD`, `RABBITMQ_USER` and `RABBITMQ_PASSWORD`. SQL Server requires at least 8 characters with upper case, lower case, a digit and a symbol. `.env` is ignored by Git; never commit a real password.

### Run without Docker (local SQL Server)

`appsettings.Development.json` points to `Server=localhost;Database=PayLink` with Windows login. If your SQL Server is different (for example a named instance), override it in the terminal before running:

```bash
export ConnectionStrings__Default='Server=localhost\SQLEXPRESS;Database=PayLink;Trusted_Connection=True;TrustServerCertificate=True'
dotnet run --project src/PayLink.Api
```

On start the API creates the `PayLink` database if needed, applies the SQL scripts of the Catalog module and the EF migrations of the Payments module. Swagger is at `/swagger`.

## Build, test and format

```bash
dotnet restore PayLink.sln
dotnet build PayLink.sln
dotnet test PayLink.sln
dotnet format PayLink.sln --verify-no-changes --no-restore
```

The last command fails if any file is not formatted. Run `dotnet format PayLink.sln` to fix the files, then commit them.

## Continuous integration

`.github/workflows/ci.yml` runs on every push and on pull requests to `main`, in three jobs:

1. **build-and-test:** restore, format check, build, and tests.
2. **docker-smoke-test:** builds the images, starts the whole stack from a clean checkout, checks the health of every service, sends a sample payment event and checks that notifications are created, runs a reconciliation, then stops the containers.
3. **deploy:** on `main` only, when `DEPLOY_ENABLED` is set (see `docs/deployment.md`), deploys the stack on the team laptop, runs a health check and rolls back by itself if it fails.

The tests report line coverage on domain logic and the build fails below 70% (`coverlet.runsettings`, `scripts/check_coverage.py`).
A pull request should only be merged when all jobs are green and a teammate has approved it.

## Repository structure

| Path | Contents |
|---|---|
| `src/PayLink.Api` | The ASP.NET Core API. Modules live in `Modules/<Name>`; each module keeps its SQL migration scripts in `Modules/<Name>/Migrations` |
| `src/PayLink.Contracts` | Interfaces, enums and events shared by all modules (no dependencies) |
| `src/PayLink.Infrastructure` | Event bus (in-memory and RabbitMQ), SQL migration runner, health check |
| `src/PayLink.Notifications` | Notifications service (templates, delivery, retry) |
| `src/PayLink.Reconciliation` | Reconciliation service (payment copy from events, settlement files, reports) |
| `docs/adr` | Architecture decision records |
| `scripts` | Deploy, rollback, health check and coverage scripts |
| `tests/PayLink.Tests` | xUnit tests |
| `docs/design` | Design diagrams (Mermaid sources and exported PNGs) |
| `docs/prompt-log.md` | Log of every AI tool use (brief section 6) |
| `Dockerfile`, `docker-compose.yml` | Container build and local environment |
