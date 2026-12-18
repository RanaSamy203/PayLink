# Deployment comparison (one page)

We compare the local Docker Compose deployment (what the brief requires) with two cloud options. Prices change often,
so the figures are only orders of magnitude: check the provider's pricing page before using them.

| | Local (team laptop, Docker Compose, self-hosted runner) | Cloud option 1: one virtual machine running Docker Compose | Cloud option 2: managed container service + managed SQL |
|---|---|---|---|
| What runs | The 8 containers on one laptop | The same compose file on one VM | API, Notifications, Reconciliation as containers; managed SQL database; managed message queue |
| Cost | Zero extra (our own laptop and electricity) | Low and predictable: one small VM, roughly tens of dollars per month | Higher: pay per container, database and queue; roughly 100 dollars per month or more for a small production setup |
| Scaling | None: one machine; limited by laptop RAM (SQL Server needs about 2 GB) | Vertical (bigger VM). Horizontal needs manual work | Horizontal: more container copies on demand; database can scale up and have replicas |
| Risk | Laptop off or lost means no service; no backups; no real security boundary | One machine is a single point of failure; we do patching and backups ourselves | Provider outages and vendor lock-in; cost surprises if traffic grows; more settings to learn |
| Rollback | `scripts/rollback.sh` (previous images tagged `:previous`) | Same script on the VM | Built in: redeploy the previous image version |
| Best for | Course demo and development | A small pilot with real users | Real production with the busiest day of the month |

Recommendation: keep Docker Compose locally for the course. For a real launch use option 2, because the busiest day of the month
needs scaling and managed backups for the database that holds customers' money.
