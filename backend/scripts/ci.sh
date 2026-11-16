#!/usr/bin/env bash
# Mahalliy CI: build (ogohlantirishlar xato), format, barcha testlar, zaif paketlar.
set -euo pipefail
cd "$(dirname "$0")/.."
D=./scripts/dotnet.sh
$D build -warnaserror
$D format --verify-no-changes --no-restore
$D test --no-build
out=$($D list package --vulnerable --include-transitive 2>&1 || true)
echo "$out" | grep -q "has the following vulnerable" && { echo "$out"; exit 1; } || echo "zaif paket yo'q"
