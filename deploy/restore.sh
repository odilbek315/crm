#!/usr/bin/env bash
# Zaxiradan tiklash. DIQQAT: joriy baza o'chiriladi (avval o'zidan nusxa olinadi).
# Ishlatish: ./restore.sh backups/crm-XXXX.dump --yes
set -euo pipefail
cd "$(dirname "$0")"
file="${1:?zaxira faylini bering}"
[ "${2:-}" = "--yes" ] || { echo "Joriy baza o'chiriladi. Tasdiqlash uchun --yes qo'shing."; exit 1; }
[ -f "$file" ] || { echo "Fayl yo'q: $file"; exit 1; }
dc() { docker compose -f compose.uat.yml "$@"; }
psql() { dc exec -T postgres psql -v ON_ERROR_STOP=1 -U postgres "$@"; }

dc stop api web
safety="backups/before-restore-$(date -u +%Y%m%d-%H%M%S).dump"
( umask 077; dc exec -T postgres pg_dump -U postgres -Fc -d crm > "$safety" )
echo "joriy holat saqlandi: $safety"
psql -d postgres -c "drop database crm with (force)" -c "create database crm"
# yangi serverda ham grant'lar ishlashi uchun ilova roli oldindan bo'lishi kerak (parolni migrate qo'yadi)
psql -d crm -c "do \$\$ begin if not exists (select 1 from pg_roles where rolname='crm_app') then create role crm_app login nosuperuser nobypassrls nocreatedb nocreaterole noinherit; end if; end \$\$"
dc exec -T postgres pg_restore -U postgres -d crm --exit-on-error < "$file"
dc run --rm migrate
dc up -d api web
echo "tiklandi: $file"
