#!/usr/bin/env bash
# Tiklash mashqi (oyda bir): eng so'nggi zaxirani VAQTINCHALIK konteynerga tiklaydi, tekshiradi va o'chiradi.
# Ishlayotgan baza va ilovaga TEGMAYDI (tarmoqsiz alohida postgres, port ochilmaydi).
# Ishlatish: ./restore-drill.sh [backups/crm-XXXX.dump[.age]]
#            BACKUP_AGE_IDENTITY=~/crm-backup.key ./restore-drill.sh     # shifrlangan zaxiralar uchun
# Natija: oxirida "MASHQ OK" yoki "MASHQ XATO"; jadval bo'yicha qatorlar soni chiqadi. Natijani jurnalga yozib qo'ying.
set -euo pipefail
cd "$(dirname "$0")"
# shellcheck source=deploy/lib-restore.sh
. ./lib-restore.sh
PG_IMAGE="${PG_IMAGE:-postgres:16.16}"
file="${1:-$(find backups -maxdepth 1 \( -name 'crm-*.dump' -o -name 'crm-*.dump.age' \) -printf '%T@ %p\n' 2>/dev/null | sort -rn | head -1 | cut -d' ' -f2-)}"
[ -n "$file" ] && [ -f "$file" ] || { echo "Zaxira topilmadi (backups/crm-*.dump*)"; exit 1; }
check_decryptable "$file"
echo "zaxira: $file ($(du -h "$file" | cut -f1), $(date -r "$file" '+%Y-%m-%d %H:%M'))"

c="crm-restore-drill-$$"
trap 'docker rm -f "$c" >/dev/null 2>&1 || true' EXIT
docker run -d --name "$c" --network none -e POSTGRES_PASSWORD="$(head -c 24 /dev/urandom | base64 | tr -dc A-Za-z0-9)" -e POSTGRES_DB=crm "$PG_IMAGE" >/dev/null
# TCP orqali tekshiriladi: initdb vaqtidagi vaqtinchalik server faqat soketda tinglaydi
for _ in $(seq 60); do docker exec "$c" pg_isready -q -h 127.0.0.1 -U postgres && break; sleep 1; done
q() { docker exec -i "$c" psql -X -q -v ON_ERROR_STOP=1 -U postgres -d crm "$@"; }
q -c "$CREATE_APP_ROLE"

start=$(date +%s)
dump_stream "$file" | docker exec -i "$c" pg_restore -U postgres -d crm --exit-on-error
echo "tiklandi: $(( $(date +%s) - start ))s"

ok=1
applied=$(q -At -c "select count(*) from schemaversions")
expected=$(find ../backend/db/migrations -name 'V*.sql' 2>/dev/null | wc -l)
echo "migratsiyalar: zaxirada $applied, repoda $expected"
[ "$expected" = 0 ] || [ "$applied" -le "$expected" ] || { echo "OGOHLANTIRISH: zaxira repodan yangi"; }
[ "$applied" -gt 0 ] || ok=0
echo "jadvallar (qatorlar soni):"
q -At -F $'\t' <<'SQL' | column -t -s $'\t'
select c.relname, (xpath('/row/n/text()', query_to_xml(format('select count(*) as n from %I.%I', n.nspname, c.relname), false, true, '')))[1]::text::bigint
from pg_class c join pg_namespace n on n.oid = c.relnamespace
where c.relkind in ('r','p') and n.nspname = 'public' order by 1;
SQL
orgs=$(q -At -c "select count(*) from organizations" 2>/dev/null || echo 0)
[ "$orgs" -gt 0 ] || { echo "XATO: organizations bo'sh"; ok=0; }
# audit jurnali hash zanjiri har korxona uchun butunmi (audit_verify() buzilgan birinchi yozuv id'sini qaytaradi)
if q <<'SQL'
do $$ declare o record; bad int := 0; begin
  for o in select id from organizations loop
    perform set_config('app.org_id', o.id::text, true);
    if audit_verify() is not null then bad := bad + 1; end if;
  end loop;
  if bad > 0 then raise exception 'audit zanjiri buzilgan korxonalar: %', bad; end if;
end $$;
SQL
then echo "audit zanjiri: butun"; else ok=0; fi

if [ "$ok" = 1 ]; then echo "MASHQ OK: $file"; else echo "MASHQ XATO: $file"; exit 1; fi
