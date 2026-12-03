#!/usr/bin/env bash
set -euo pipefail

url=${1:?usage: wake-grafana.sh <grafana-url>}
deadline=$((SECONDS + 180))

until [[ $(curl -s -o /dev/null -w '%{http_code}' --max-time 10 "$url/api/health") == 200 ]]; do
  if ((SECONDS >= deadline)); then
    echo "::error::$url did not wake within 3 minutes"
    exit 1
  fi
  curl -s -o /dev/null --max-time 10 "$url/login" || true
  sleep 5
done
