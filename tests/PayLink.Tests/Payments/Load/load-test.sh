#!/usr/bin/env bash
set -euo pipefail

BASE_URL="${BASE_URL:-http://localhost:8080}"
DURATION_SECONDS="${DURATION_SECONDS:-60}"
RATE="${RATE:-100}"

echo "PayLink load test: ${RATE} payments/s for ${DURATION_SECONDS}s against ${BASE_URL}"
python3 -c 'import sys,time,json,urllib.request,urllib.error,uuid,threading
base=sys.argv[1]; rate=int(sys.argv[2]); duration=int(sys.argv[3])
started=time.time(); count=0; errors=0
while time.time()-started < duration:
    key=str(uuid.uuid4())
    body=json.dumps({"customerId":"00000000-0000-0000-0000-000000000001","serviceId":"C1000000-0000-0000-0000-000000000001","billAccountRef":"123456","amount":1,"agentId":None}).encode()
    req=urllib.request.Request(base+"/api/payments",data=body,method="POST",headers={"Content-Type":"application/json","Idempotency-Key":key})
    try:
        with urllib.request.urlopen(req,timeout=10) as r: r.read()
    except Exception:
        errors+=1
    count+=1
    time.sleep(1.0/rate)
elapsed=time.time()-started
print(json.dumps({"payments":count,"errors":errors,"elapsed_seconds":round(elapsed,3),"requests_per_second":round(count/elapsed,2)}))
' "$BASE_URL" "$RATE" "$DURATION_SECONDS"
