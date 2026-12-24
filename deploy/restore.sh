#!/usr/bin/env bash
# Zaxiradan tiklash. DIQQAT: joriy baza o'chiriladi (avval o'zidan nusxa olinadi).
# Ishlatish: ./restore.sh backups/crm-XXXX.dump --yes
#            BACKUP_AGE_IDENTITY=~/crm-backup.key ./restore.sh backups/crm-XXXX.dump.age --yes   # shifrlangan
#            CRM_COMPOSE=compose.prod.yml CRM_ENV_FILE=.env.prod ./restore.sh ...                 # prod stack
# Shifrlangan zaxira uchun yopiq kalit (age-keygen fayli) SERVERDA SAQLANMAYDI: tiklash vaqtida olib kelinadi.
set -euo pipefail
cd "$(dirname "$0")"
file="${1:?zaxira faylini bering}"
[ "${2:-}" = "--yes" ] || { echo "Joriy baza o'chiriladi. Tasdiqlash uchun --yes qo'shing."; exit 1; }
[ -f "$file" ] || { echo "Fayl yo'q: $file"; exit 1; }
# shellcheck source=deploy/lib-restore.sh
. ./lib-restore.sh
dc() { docker compose -f "${CRM_COMPOSE:-compose.uat.yml}" ${CRM_ENV_FILE:+--env-file "$CRM_ENV_FILE"} "$@"; }
psql() { dc exec -T postgres psql -v ON_ERROR_STOP=1 -U postgres "$@"; }

check_decryptable "$file"
dc stop api web
mkdir -p backups
safety="backups/before-restore-$(date -u +%Y%m%d-%H%M%S).dump"
( umask 077; dc exec -T postgres pg_dump -U postgres -Fc -d crm > "$safety" )
echo "joriy holat saqlandi: $safety"
psql -d postgres -c "drop database crm with (force)" -c "create database crm"
# yangi serverda ham grant'lar ishlashi uchun ilova roli oldindan bo'lishi kerak (parolni migrate qo'yadi)
psql -d crm -c "$CREATE_APP_ROLE"
dump_stream "$file" | dc exec -T postgres pg_restore -U postgres -d crm --exit-on-error
dc run --rm migrate
dc up -d api web
echo "tiklandi: $file"
