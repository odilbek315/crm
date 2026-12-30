#!/usr/bin/env bash
# Ishga tushgan muhitni tekshiradi: frontend, sog'liq, TLS, xavfsizlik sarlavhalari, CSRF, root emasligi, Redis paroli, zaxira, antivirus.
# Ishlatish: ./smoke.sh https://crm.example.uz
#            CRM_COMPOSE=compose.prod.yml CRM_ENV_FILE=.env.prod ./smoke.sh https://crm.example.uz
set -uo pipefail
cd "$(dirname "$0")" || exit 1
url="${1:?PUBLIC_URL bering}"; url="${url%/}"; fail=0
check() { if eval "$2" >/dev/null 2>&1; then echo "OK   $1"; else echo "XATO $1"; fail=1; fi; }
warn()  { if eval "$2" >/dev/null 2>&1; then echo "OK   $1"; else echo "OGOH $1"; fi; }
# dc va has faqat eval ichida chaqiriladi
# shellcheck disable=SC2329
c() { curl -sk --max-time 10 "$@"; }
# shellcheck disable=SC2329
dc() { docker compose -f "${CRM_COMPOSE:-compose.uat.yml}" ${CRM_ENV_FILE:+--env-file "$CRM_ENV_FILE"} "$@"; }
hdr=$(c -D - -o /dev/null "$url/")
# shellcheck disable=SC2329
has() { grep -qi "^$1:" <<<"$hdr"; }

check "frontend ochiladi"                "c $url/ | grep -q 'id=\"root\"'"
check "SPA marshruti"                    "c $url/reports | grep -q 'id=\"root\"'"
check "yo'q /assets/* 404 (index.html emas)"   "[ \$(c -o /dev/null -w '%{http_code}' $url/assets/yoq-bolak-0000.js) = 404 ]"
check "sog'liq: /health/live"            "[ \$(c -o /dev/null -w '%{http_code}' $url/health/live) = 200 ]"
check "sog'liq: /health/ready"           "c $url/health/ready | grep -q '\"ready\"'"
case "$url" in
  https://*)
    check "TLS ulanish (TLS 1.2+)"       "c --tlsv1.2 -o /dev/null $url/"
    warn  "sertifikat ishonchli (internal CA bo'lsa OGOH normal)" "curl -s --max-time 10 -o /dev/null $url/" ;;
  *) echo "XATO PUBLIC_URL https emas"; fail=1 ;;
esac
check "HSTS sarlavhasi"                  "has strict-transport-security"
check "CSP sarlavhasi"                   "has content-security-policy"
check "X-Content-Type-Options"           "has x-content-type-options"
check "X-Frame-Options"                  "has x-frame-options"
check "Referrer-Policy"                  "has referrer-policy"
check "Server sarlavhasi yo'q"           "! has server"
check "autentifikatsiyasiz 401"          "[ \$(c -o /dev/null -w '%{http_code}' $url/api/v1/customers) = 401 ]"
check "CSRF'siz yozish 403"              "[ \$(c -o /dev/null -w '%{http_code}' -X POST -H 'Content-Type: application/json' -d '{}' $url/api/v1/auth/login) = 403 ]"
check "OpenAPI yopiq (production)"       "! c $url/openapi/v1.json | grep -q '\"openapi\"'"
check "API root emas"                    "[ \$(dc exec -T api id -u) != 0 ]"
check "web root emas"                    "[ \$(dc exec -T web id -u) != 0 ]"
check "Redis parolsiz javob bermaydi"    "dc exec -T -e REDISCLI_AUTH= redis redis-cli ping | grep -q NOAUTH"
check "zaxira: oxirgisi 26 soatdan yangi" "dc exec -T backup bash /usr/local/bin/backup-loop.sh health"
# Imzolar yuklanguncha (birinchi ishga tushish ~1 daqiqa) 3 daqiqagacha kutiladi; ishlamasa fayl yuklashlar 503
check "antivirus (ClamAV) javob beradi"  "( for _ in \$(seq 36); do dc exec -T clamav clamdcheck.sh && exit 0; sleep 5; done; exit 1 )"
exit $fail
