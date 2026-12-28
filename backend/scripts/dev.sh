#!/usr/bin/env bash
# Lokal ishlab chiqish: PostgreSQL/Redis/Mailpit (docker), migratsiya, API (http://127.0.0.1:5000).
# Sirlar backend/.dev-secrets da (git'ga tushmaydi), birinchi ishga tushirishda yaratiladi.
set -euo pipefail
cd "$(dirname "$0")/.."
D=./scripts/dotnet.sh
SECRETS=.dev-secrets
if [ ! -f "$SECRETS" ]; then
  umask 077
  {
    echo "APP_PW=$(head -c 24 /dev/urandom | base64 | tr -dc 'A-Za-z0-9' | head -c 32)"
    echo "SIGNING_KEY=$(head -c 48 /dev/urandom | base64 | tr -dc 'A-Za-z0-9' | head -c 48)"
    echo "DATA_KEY=$(head -c 48 /dev/urandom | base64 | tr -dc 'A-Za-z0-9' | head -c 48)"
  } > "$SECRETS"
fi
# shellcheck disable=SC1090
source "$SECRETS"

docker compose -f docker-compose.dev.yml up -d
until docker compose -f docker-compose.dev.yml exec -T postgres pg_isready -U postgres >/dev/null 2>&1; do sleep 1; done

export ConnectionStrings__Migrator="Host=127.0.0.1;Port=5440;Username=postgres;Password=dev_postgres;Database=crm"
export ConnectionStrings__App="Host=127.0.0.1;Port=5440;Username=crm_app;Password=$APP_PW;Database=crm"
export ConnectionStrings__Redis="127.0.0.1:6390"
export Auth__AppRolePassword="$APP_PW" Auth__SigningKey="$SIGNING_KEY" Auth__DataKey="$DATA_KEY"
export Auth__AllowedOrigins__0="http://localhost:5173" Auth__AppBaseUrl="http://localhost:5173"
export Email__Host="127.0.0.1" Email__Port="1025"
export Migrations__Dir="$(pwd)/db/migrations"
export Storage__Local__Root="$(pwd)/.dev-files"   # hujjat fayllari (gitignore)
# Antivirus: standart o'chiq (appsettings.Development.json). Yoqish: --profile av bilan clamav, keyin ANTIVIRUS_MODE=required
export Antivirus__Mode="${ANTIVIRUS_MODE:-off}" Antivirus__Host="127.0.0.1"
export ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS="http://127.0.0.1:5000"

$D run --project src/Crm.Api -- migrate
exec $D run --project src/Crm.Api --no-launch-profile
