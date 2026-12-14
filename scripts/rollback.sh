#!/usr/bin/env bash
# Puts the previous version back: the images tagged :previous by deploy.sh become :latest and the stack restarts
# without building. The database is not touched (migrations only add tables and columns).
set -euo pipefail
cd "$(dirname "$0")/.."

for image in paylink/api paylink/notifications paylink/reconciliation; do
  if docker image inspect "$image:previous" > /dev/null 2>&1; then
    docker tag "$image:previous" "$image:latest"
  else
    echo "No previous image for $image. Nothing to roll back to."
    exit 1
  fi
done

docker compose up --detach --no-build --wait --wait-timeout 300
bash scripts/health-check.sh
echo "==> Rolled back to the previous version"
