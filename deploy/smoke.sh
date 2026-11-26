#!/usr/bin/env bash
# Ishga tushgan muhitni tekshiradi: TLS, sarlavhalar, sog'liq, CSRF, yopiq portlar, root emasligi.
# Ishlatish: ./smoke.sh https://crm.example.uz
set -uo pipefail
cd "$(dirname "$0")"
url="${1:?PUBLIC_URL bering}"; fail=0
check() { if eval "$2" >/dev/null 2>&1; then echo "OK   $1"; else echo "XATO $1"; fail=1; fi; }
c() { curl -sk --max-time 10 "$@"; }
dc() { docker compose -f compose.uat.yml "$@"; }
check "sog'liq (/health/ready)"          "c $url/health/ready | grep -q ready"
check "frontend ochiladi"                "c $url/ | grep -q 'id=\"root\"'"
check "SPA marshruti"                    "c $url/reports | grep -q 'id=\"root\"'"
check "HSTS sarlavhasi"                  "c -D - -o /dev/null $url/ | grep -qi strict-transport-security"
check "CSP sarlavhasi"                   "c -D - -o /dev/null $url/ | grep -qi content-security-policy"
check "autentifikatsiyasiz 401"          "[ \$(c -o /dev/null -w '%{http_code}' $url/api/v1/customers) = 401 ]"
check "CSRF'siz yozish 403"              "[ \$(c -o /dev/null -w '%{http_code}' -X POST -H 'Content-Type: application/json' -d '{}' $url/api/v1/auth/login) = 403 ]"
check "OpenAPI yopiq (production)"       "! c $url/openapi/v1.json | grep -q '\"openapi\"'"
check "API root emas"                    "[ \$(dc exec -T api id -u) != 0 ]"
check "web root emas"                    "[ \$(dc exec -T web id -u) != 0 ]"
check "baza porti tashqariga ochilmagan" "[ -z \"\$(dc port postgres 5432 2>/dev/null | grep -v ':0$')\" ]"
exit $fail
