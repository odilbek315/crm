#!/usr/bin/env bash
# Konteyner ichida: darhol bitta zaxira, keyin har 24 soatda. Tugallanmagan fayl qoldirilmaydi.
set -euo pipefail
umask 077
while true; do
  f="/backups/crm-$(date -u +%Y%m%d-%H%M%S).dump"
  if pg_dump -h postgres -U postgres -Fc -d crm -f "$f.tmp"; then
    mv "$f.tmp" "$f"; echo "zaxira: $f"
    find /backups -name 'crm-*.dump' -mtime +"${BACKUP_KEEP_DAYS:-14}" -delete
  else
    rm -f "$f.tmp"; echo "ZAXIRA XATOSI" >&2
  fi
  sleep 86400
done
