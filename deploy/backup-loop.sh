#!/usr/bin/env bash
# Zaxira konteyneri (deploy/Dockerfile.backup). Har kuni BACKUP_HOUR da (TZ bo'yicha) pg_dump.
#  - PostgreSQL tayyor bo'lishini kutadi (pg_isready, BACKUP_PG_WAIT_SECONDS);
#  - xatoda BACKUP_RETRY_SECONDS (1 soat) dan keyin qayta urinadi, 24 soat emas;
#  - ishga tushganda oxirgi muvaffaqiyatli zaxira BACKUP_SKIP_HOURS (20) dan eski bo'lsa darhol oladi, aks holda o'tkazib yuboradi;
#  - holat: $BACKUP_DIR/.status/last_success (epoch fayl); `backup-loop.sh health` — healthcheck (BACKUP_MAX_AGE_HOURS, 26);
#  - `backup-loop.sh once` — hoziroq bitta zaxira va chiqish (deploy oldidan);
#  - ixtiyoriy: BACKUP_AGE_RECIPIENT (age bilan shifrlash), RCLONE_REMOTE (boshqa joyga nusxa), BACKUP_ALERT_URL (ping).
# Tugallanmagan fayl qoldirilmaydi (.tmp -> mv).
set -euo pipefail
umask 077

DIR="${BACKUP_DIR:-/backups}"
STATUS="$DIR/.status"
PGHOST="${PGHOST:-postgres}"; export PGHOST
PGUSER="${PGUSER:-postgres}"; export PGUSER
DB="${BACKUP_DB:-crm}"
HOUR="${BACKUP_HOUR:-02:00}"
KEEP_DAYS="${BACKUP_KEEP_DAYS:-14}"
RETRY="${BACKUP_RETRY_SECONDS:-3600}"
PG_WAIT="${BACKUP_PG_WAIT_SECONDS:-300}"
SKIP_H="${BACKUP_SKIP_HOURS:-20}"
SLOT_SKIP_H="${BACKUP_SLOT_SKIP_HOURS:-2}"   # rejali vaqtda faqat juda yangi zaxira bo'lsa o'tkaziladi (aks holda 26 soatlik health buziladi)
MAX_AGE_H="${BACKUP_MAX_AGE_HOURS:-26}"
export TZ="${TZ:-Asia/Tashkent}"

log() { echo "$(date '+%Y-%m-%d %H:%M:%S %Z') $*"; }
last_success() { cat "$STATUS/last_success" 2>/dev/null || echo 0; }

if [ "${1:-}" = "health" ]; then
  # oxirgi muvaffaqiyatli zaxira MAX_AGE_H soatdan yangi bo'lsa sog'lom
  age_s=$(( $(date +%s) - $(last_success) ))
  [ "$age_s" -lt $(( MAX_AGE_H * 3600 )) ] || { echo "oxirgi zaxira ${age_s}s oldin"; exit 1; }
  exit 0
fi

ping_alert() {  # healthchecks.io uslubi: muvaffaqiyat = URL, xato = URL/fail. Ping xatosi zaxirani buzmaydi.
  [ -n "${BACKUP_ALERT_URL:-}" ] || return 0
  local url="$BACKUP_ALERT_URL"; [ "$1" = fail ] && url="${url%/}/fail"
  curl -fsS -m 10 --retry 3 -o /dev/null "$url" || log "ogohlantirish: ping yuborilmadi ($1)" >&2
}

# BACKUP_HOUR ("2", "02", "02:30") dan keyingi vaqt (epoch), hozirdan qat'iy keyin
next_slot() {
  local hm="$HOUR" t
  [[ "$hm" == *:* ]] || hm="$hm:00"
  t=$(date -d "today $hm" +%s)
  [ "$t" -gt "$(date +%s)" ] || t=$(date -d "tomorrow $hm" +%s)
  echo "$t"
}

do_backup() {
  local stamp f tmp
  log "PostgreSQL kutilmoqda ($PGHOST, ${PG_WAIT}s gacha)"
  local deadline=$(( $(date +%s) + PG_WAIT ))
  until pg_isready -q -h "$PGHOST" -U "$PGUSER" -d "$DB"; do
    [ "$(date +%s)" -lt "$deadline" ] || { log "PostgreSQL tayyor emas" >&2; return 1; }
    sleep 2
  done
  stamp=$(date -u +%Y%m%d-%H%M%S)
  if [ -n "${BACKUP_AGE_RECIPIENT:-}" ]; then
    f="$DIR/crm-$stamp.dump.age"; tmp="$f.tmp"
    # oqim bilan shifrlanadi: diskka ochiq nusxa tushmaydi
    pg_dump -Fc -d "$DB" | age -r "$BACKUP_AGE_RECIPIENT" -o "$tmp" || { rm -f "$tmp"; return 1; }
  else
    f="$DIR/crm-$stamp.dump"; tmp="$f.tmp"
    pg_dump -Fc -d "$DB" -f "$tmp" || { rm -f "$tmp"; return 1; }
    pg_restore -l "$tmp" >/dev/null || { log "zaxira fayli o'qilmadi" >&2; rm -f "$tmp"; return 1; }
  fi
  [ -s "$tmp" ] || { rm -f "$tmp"; return 1; }
  mv "$tmp" "$f" || return 1
  date +%s > "$STATUS/last_success.tmp" && mv "$STATUS/last_success.tmp" "$STATUS/last_success" || return 1
  basename "$f" > "$STATUS/last_file"
  log "zaxira: $f ($(du -h "$f" | cut -f1))"

  # Hujjat fayllari (Storage__Provider=local): /files volume'i faqat o'qish uchun ulangan bo'lsa — alohida arxiv
  ff=""
  if [ -d /files ] && [ -n "$(ls -A /files 2>/dev/null)" ]; then
    if [ -n "${BACKUP_AGE_RECIPIENT:-}" ]; then
      ff="$DIR/crm-files-$stamp.tgz.age"
      tar czf - -C /files --exclude=./_tmp . | age -r "$BACKUP_AGE_RECIPIENT" -o "$ff.tmp" || { rm -f "$ff.tmp"; log "XATO: fayllar arxivi" >&2; return 1; }
    else
      ff="$DIR/crm-files-$stamp.tgz"
      tar czf "$ff.tmp" -C /files --exclude=./_tmp . || { rm -f "$ff.tmp"; log "XATO: fayllar arxivi" >&2; return 1; }
    fi
    mv "$ff.tmp" "$ff" && log "fayllar: $ff ($(du -h "$ff" | cut -f1))"
  fi

  # saqlash muddati (shifrlangan fayllar ham), eski chala fayllar
  find "$DIR" -maxdepth 1 \( -name 'crm-*.dump' -o -name 'crm-*.dump.age' -o -name 'crm-files-*.tgz' -o -name 'crm-files-*.tgz.age' \) -mtime +"$KEEP_DAYS" -delete
  find "$DIR" -maxdepth 1 -name 'crm-*.tmp' -mtime +1 -delete

  if [ -n "${RCLONE_REMOTE:-}" ]; then
    # boshqa joyga nusxa: xato bo'lsa zaxira muvaffaqiyatli qoladi, lekin ogohlantirish yuboriladi
    if rclone copy --no-traverse "$f" "$RCLONE_REMOTE" && { [ -z "$ff" ] || rclone copy --no-traverse "$ff" "$RCLONE_REMOTE"; }; then
      log "nusxa: $RCLONE_REMOTE"
    else
      log "XATO: boshqa joyga nusxa ($RCLONE_REMOTE)" >&2; ping_alert fail; return 0
    fi
  fi
  ping_alert ok
}

mkdir -p "$STATUS"
if [ "${1:-}" = "once" ]; then   # deploy oldidan bitta zaxira (20 soat qoidasiz): `run --rm --no-deps backup once`
  if do_backup; then exit 0; else ping_alert fail; exit 1; fi
fi
stop=0; trap 'stop=1; [ -n "${sleeper:-}" ] && kill "$sleeper" 2>/dev/null; true' TERM INT

# Ishga tushganda: oxirgi muvaffaqiyat SKIP_H soatdan eski bo'lsa — hoziroq, aks holda keyingi BACKUP_HOUR da
if [ $(( $(date +%s) - $(last_success) )) -ge $(( SKIP_H * 3600 )) ]; then next=$(date +%s); else next=$(next_slot); fi
log "zaxira tsikli: har kuni $HOUR ($TZ), keyingisi $(date -d "@$next" '+%Y-%m-%d %H:%M')"

while [ "$stop" = 0 ]; do
  now=$(date +%s)
  if [ "$now" -lt "$next" ]; then
    # uzun uyqu bo'laklarga bo'linadi: soat/vaqt o'zgarsa ham kechikmaydi; TERM darhol to'xtatadi
    wait_s=$(( next - now )); [ "$wait_s" -le 300 ] || wait_s=300
    sleep "$wait_s" & sleeper=$!; wait "$sleeper" || true; sleeper=
    continue
  fi
  if [ $(( now - $(last_success) )) -lt $(( SLOT_SKIP_H * 3600 )) ]; then
    log "so'nggi ${SLOT_SKIP_H} soatda zaxira bor — o'tkazildi"
    next=$(next_slot)
  elif do_backup; then
    next=$(next_slot)
  else
    log "ZAXIRA XATOSI — ${RETRY}s dan keyin qayta urinish" >&2
    ping_alert fail
    next=$(( $(date +%s) + RETRY ))
  fi
  log "keyingi urinish: $(date -d "@$next" '+%Y-%m-%d %H:%M')"
done
log "to'xtatildi"
