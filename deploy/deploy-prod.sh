#!/usr/bin/env bash
# Production yangilash (deyarli to'xtashsiz). Ishlatish:
#   ./deploy-prod.sh <teg> --build    # shu checkout'dan image'larni <teg> bilan quradi (teg = git SHA)
#   ./deploy-prod.sh <teg>            # image'lar oldindan bor (CI yoki boshqa joyda qurilgan)
#   ./deploy-prod.sh "$(cat .prod-release.prev)"   # orqaga qaytish (oldingi teg)
# Tartib: image -> zaxira -> migratsiya (bir martalik konteyner) -> yangi API (eski bilan yonma-yon) -> sog'liq ->
#         eskisi o'chiriladi -> web/backup -> smoke. Xato bo'lsa eski API ishlashda davom etadi.
# Muhit: deploy/.env.prod (CRM_ENV_FILE bilan boshqasi). Serverdagi boshqa dasturlarga tegmaydi: faqat crm-prod project.
set -euo pipefail
cd "$(dirname "$0")"
tag="${1:?teg (git SHA) bering}"; mode="${2:-}"
env_file="${CRM_ENV_FILE:-.env.prod}"
[ -f "$env_file" ] || { echo "$env_file yo'q (namuna: env.prod.example)"; exit 1; }
export CRM_IMAGE_TAG="$tag"
dc() { docker compose -f compose.prod.yml --env-file "$env_file" "$@"; }
log() { echo "== $*"; }
health() { docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}' "$1" 2>/dev/null || echo gone; }

dc config -q   # majburiy sirlar yo'q bo'lsa shu yerda to'xtaydi

if [ "$mode" = "--build" ]; then
  head=$(git rev-parse --short=12 HEAD 2>/dev/null || echo "?")
  [ "$head" = "$tag" ] || echo "OGOHLANTIRISH: teg ($tag) joriy commit ($head) emas"
  [ -z "$(git status --porcelain 2>/dev/null)" ] || echo "OGOHLANTIRISH: checkout'da commit qilinmagan o'zgarishlar bor"
  log "image'lar quriladi: $tag"
  dc build api web backup
fi
prefix=$(sed -n 's/^CRM_IMAGE_PREFIX=//p' "$env_file" | tr -d '"')
for i in api web backup; do
  docker image inspect "${prefix}crm-$i:$tag" >/dev/null 2>&1 || { echo "image yo'q: ${prefix}crm-$i:$tag (--build bering yoki docker pull)"; exit 1; }
done

log "baza va redis"
dc up -d --wait postgres redis

log "antivirus (ClamAV) — sog'lomligi kutilmaydi (imzolar yuklanguncha yuklashlar 503, smoke tekshiradi)"
dc up -d clamav

log "zaxira (deploydan oldin)"
dc run --rm --no-deps backup once

log "migratsiya"
dc run --rm migrate

log "API almashtirish"
old=$(dc ps -q api)
if [ -z "$old" ]; then
  dc up -d --no-deps --wait api
else
  # yangi API eski bilan yonma-yon ko'tariladi; Caddy ikkalasiga ham yuboradi, so'ng eskisi o'chiriladi
  dc up -d --no-deps --no-recreate --scale api=2 api
  new=$(comm -13 <(echo "$old" | sort) <(dc ps -q api | sort))
  [ -n "$new" ] || { echo "yangi API konteyneri topilmadi"; exit 1; }
  for _ in $(seq 90); do
    s=$(health "$new"); [ "$s" = healthy ] && break
    [ "$s" = unhealthy ] || [ "$s" = gone ] && break
    sleep 2
  done
  if [ "$(health "$new")" != healthy ]; then
    echo "YANGI API SOG'LOM EMAS — o'chirilmoqda, eski API ishlashda davom etadi"
    docker logs --tail 50 "$new" || true
    docker rm -f "$new" >/dev/null
    exit 1
  fi
  for c in $old; do docker stop -t 30 "$c" >/dev/null && docker rm "$c" >/dev/null; done
fi

log "web va backup"
dc up -d --no-deps --wait web
dc up -d --no-deps backup

if [ -f .prod-release ] && [ "$(cat .prod-release)" != "$tag" ]; then cp .prod-release .prod-release.prev; fi
echo "$tag" > .prod-release

log "smoke"
url=$(sed -n 's/^PUBLIC_URL=//p' "$env_file" | tr -d '"')
if CRM_COMPOSE=compose.prod.yml CRM_ENV_FILE="$env_file" ./smoke.sh "$url"; then
  log "TAYYOR: $tag"
else
  echo "SMOKE XATO. Orqaga qaytish: ./deploy-prod.sh $(cat .prod-release.prev 2>/dev/null || echo '<oldingi-teg>')"
  exit 1
fi
