#!/usr/bin/env bash
# Deploys the full stack on this machine and rolls back by itself if the health check fails.
# Used by the "deploy" job of .github/workflows/ci.yml (self-hosted runner on the team laptop), and by hand.
set -euo pipefail
cd "$(dirname "$0")/.."

IMAGES="paylink/api paylink/notifications paylink/reconciliation"
SERVICES="paylink-api notifications reconciliation"

echo "==> Keeping the running images as :previous (for rollback)"
for image in $IMAGES; do
  if docker image inspect "$image:latest" > /dev/null 2>&1; then
    docker tag "$image:latest" "$image:previous"
  fi
done

echo "==> Building and starting the stack"
docker compose up --build --detach --wait --wait-timeout 300

echo "==> Health check"
if bash scripts/health-check.sh; then
  echo "==> Deployment succeeded"
else
  echo "==> Health check FAILED, rolling back"
  bash scripts/rollback.sh
  exit 1
fi
