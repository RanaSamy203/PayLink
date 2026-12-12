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

This starts three containers:

| Container | What it is | Address |
|---|---|---|
| `paylink-api` | The PayLink API (Swagger UI at `/swagger`, health check at `/health`) | http://localhost:8080 |
| `paylink-database` | SQL Server 2022 (Developer edition) | `localhost,1433`, user `sa` |
| `paylink-broker` | RabbitMQ message broker (event bus) | `localhost:5672`, management page http://localhost:15672 |

The API waits until the database and the broker pass their health checks, which can take up to a minute on the first start. On start it creates the `PayLink` database and applies the SQL migration scripts. When it is up, http://localhost:8080 returns `Hello World!` and http://localhost:8080/health returns `Healthy`.

Stop everything with `docker compose down`. Add `-v` to also delete the database volume.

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

`.github/workflows/ci.yml` runs on every push and on pull requests to `main`, in two jobs:

1. **build-and-test:** restore, format check, build, and tests.
2. **docker-smoke-test:** runs `docker compose up --build --wait` from a clean checkout, checks that http://localhost:8080 answers, then stops the containers.

A pull request should only be merged when both jobs are green.

## Repository structure

| Path | Contents |
|---|---|
| `src/PayLink.Api` | The ASP.NET Core API. Modules live in `Modules/<Name>`; each module keeps its SQL migration scripts in `Modules/<Name>/Migrations` |
| `src/PayLink.Contracts` | Interfaces, enums and events shared by all modules (no dependencies) |
| `src/PayLink.Infrastructure` | Event bus (in-memory and RabbitMQ), SQL migration runner, health check |
| `tests/PayLink.Tests` | xUnit tests |
| `docs/design` | Design diagrams (Mermaid sources and exported PNGs) |
| `docs/prompt-log.md` | Log of every AI tool use (brief section 6) |
| `Dockerfile`, `docker-compose.yml` | Container build and local environment |
