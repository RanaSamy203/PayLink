# Deployment and rollback

## What the pipeline does (`.github/workflows/ci.yml`)
1. **build-and-test** (every push): restore, format check, build, tests with coverage, 70% line-coverage gate on domain logic.
2. **docker-smoke-test** (every push): builds the 3 images, starts the whole stack with `docker compose up --wait`, checks `/health` of every service,
   publishes a sample payment event and checks that notifications appear (event-driven check), and runs a reconciliation on the sample settlement file.
3. **deploy** (only on `main`, only if the repository variable `DEPLOY_ENABLED` is `true`): runs `scripts/deploy.sh` on the self-hosted runner.

## One-time setup of the self-hosted runner (team laptop)
1. Install Docker Desktop and Git on the laptop.
2. In GitHub: Settings, Actions, Runners, **New self-hosted runner**, and follow the steps on that page.
3. In GitHub: Settings, Secrets and variables, Actions, **Variables**: add `DEPLOY_ENABLED` = `true`.

## Deploy by hand
```bash
bash scripts/deploy.sh
```
It tags the running images as `:previous`, builds and starts the new ones, and runs `scripts/health-check.sh`.
If the health check fails, it calls `scripts/rollback.sh` by itself.

## Rollback by hand
```bash
bash scripts/rollback.sh
```
The `:previous` images become `:latest` and the stack restarts without building. The database is not changed back:
migrations only add tables and columns, so the previous version still works with the newer schema.

## Where to look when something fails
- `docker compose ps` shows which container is unhealthy; `docker compose logs <service>` shows why.
- RabbitMQ management page: http://localhost:15672 (user and password from `.env`, default `paylink` / `PayLink_Rabbit_Dev1`). Queue `paylink.dead-letter` holds events that failed twice.
