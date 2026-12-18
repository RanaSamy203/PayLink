#!/usr/bin/env bash
# Checks /health of the PayLink services and the three mock billers. Exit code 0 means all are healthy.
set -uo pipefail

check() {
  local name="$1" port="$2"
  for attempt in $(seq 1 30); do
    if curl --fail --silent --show-error "http://localhost:${port}/health" > /dev/null; then
      echo "  ${name}: healthy"
      return 0
    fi
    sleep 2
  done
  echo "  ${name}: NOT healthy"
  return 1
}



status=0
check "api" 8080 || status=1
check "notifications" 8081 || status=1
check "reconciliation" 8082 || status=1
check "electroco-mock" 8083 || status=1
check "aquaco-mock" 8092 || status=1
check "topupnet-mock" 8093 || status=1
exit $status
