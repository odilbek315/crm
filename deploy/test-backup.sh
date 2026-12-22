#!/usr/bin/env bash
# Zaxira konteynerining sinovi (ishlab turgan stack'ka TEGMAYDI): vaqtinchalik tarmoq/volume/postgres bilan.
#  1) zaxira tsikli postgres'dan OLDIN ishga tushadi -> xato -> qisqa vaqtdan keyin qayta urinadi (24 soat emas);
#  2) postgres tayyor bo'lgach zaxira olinadi, fayl to'g'ri (pg_restore -l), healthcheck sog'lom;
#  3) qayta ishga tushganda 20 soat ichida zaxira bor -> yangisi olinmaydi;
#  4) age bilan shifrlangan zaxira ochiladi; ping URL ishlamasa ham zaxira muvaffaqiyatli;
#  5) zaxirasiz holatda healthcheck xato beradi.
# Ishlatish: deploy/test-backup.sh
set -euo pipefail
cd "$(dirname "$0")/.."
id="crmbt-$$"; img="$id-img"; net="$id-net"; pg="$id-pg"
fail() { echo "XATO: $*" >&2; docker logs "$id-b1" 2>&1 | tail -20 >&2 || true; exit 1; }
cleanup() {
  docker rm -f "$pg" "$id-b1" "$id-b2" "$id-b3" >/dev/null 2>&1 || true
  docker volume rm "$id-v1" "$id-v2" "$id-v3" >/dev/null 2>&1 || true
  docker network rm "$net" >/dev/null 2>&1 || true
  docker rmi "$img" >/dev/null 2>&1 || true
}
trap cleanup EXIT
wait_for() {  # wait_for <soniya> <buyruq...>
  local t=$1; shift
  for _ in $(seq "$t"); do "$@" >/dev/null 2>&1 && return 0; sleep 1; done
  return 1
}
backup() {  # backup <nom> <volume> [qo'shimcha -e ...]
  local name=$1 vol=$2; shift 2
  docker run -d --name "$name" --network "$net" -v "$vol:/backups" \
    -e PGHOST="$pg" -e PGPASSWORD=test -e BACKUP_PG_WAIT_SECONDS=3 -e BACKUP_RETRY_SECONDS=5 "$@" "$img" >/dev/null
}
files() { docker exec "$1" sh -c "ls /backups | grep -E '^crm-.*\\.dump(\\.age)?\$'" ; }

echo "image quriladi..."
docker build -q -f deploy/Dockerfile.backup -t "$img" . >/dev/null
docker network create "$net" >/dev/null

echo "1) postgres'siz ishga tushadi"
backup "$id-b1" "$id-v1"
wait_for 20 sh -c "docker logs $id-b1 2>&1 | grep -q 'qayta urinish'" || fail "xato qayd etilmadi"
grep -q "ZAXIRA XATOSI — 5s" <<<"$(docker logs "$id-b1" 2>&1)" || fail "qayta urinish oralig'i noto'g'ri"
echo "   OK: xato -> 5s dan keyin qayta urinish"

echo "2) postgres ko'tariladi"
docker create --name "$pg" --network "$net" -e POSTGRES_PASSWORD=test -e POSTGRES_DB=crm postgres:16.16 >/dev/null
sql=$(mktemp); chmod 644 "$sql"; printf 'create table smoke(id int); insert into smoke select generate_series(1,100);\n' > "$sql"
docker cp "$sql" "$pg:/docker-entrypoint-initdb.d/01.sql"; rm -f "$sql"
docker start "$pg" >/dev/null
wait_for 90 sh -c "docker exec $id-b1 ls /backups | grep -qE '^crm-.*\\.dump\$'" || fail "zaxira paydo bo'lmadi"
f=$(files "$id-b1" | head -1)
grep -q "TABLE DATA public smoke" <<<"$(docker exec "$id-b1" pg_restore -l "/backups/$f")" || fail "zaxirada jadval yo'q"
docker exec "$id-b1" bash /usr/local/bin/backup-loop.sh health || fail "healthcheck sog'lom emas"
docker exec "$id-b1" sh -c 'ls /backups | grep -q "\.tmp$"' && fail "chala .tmp fayl qolgan"
echo "   OK: $f, healthcheck sog'lom"

echo "3) qayta ishga tushirish: 20 soat ichida zaxira bor"
docker restart "$id-b1" >/dev/null; sleep 6
[ "$(files "$id-b1" | wc -l)" = 1 ] || fail "keraksiz qo'shimcha zaxira olindi"
grep -q "keyingisi" <<<"$(docker logs --since 10s "$id-b1" 2>&1)" || fail "jadval logi yo'q"
echo "   OK: yangi zaxira olinmadi, keyingisi BACKUP_HOUR da"

echo "4) age shifrlash + ishlamaydigan ping URL"
key=$(docker run --rm --entrypoint age-keygen "$img" 2>/dev/null)
pub=$(echo "$key" | sed -n 's/^# public key: //p')
backup "$id-b2" "$id-v2" -e BACKUP_AGE_RECIPIENT="$pub" -e BACKUP_ALERT_URL=http://ping.invalid/x
wait_for 60 sh -c "docker exec $id-b2 ls /backups | grep -qE '^crm-.*\\.dump\\.age\$'" || fail "shifrlangan zaxira yo'q"
fa=$(files "$id-b2" | head -1)
grep -q "age-encryption.org" <<<"$(docker exec "$id-b2" sh -c "head -c 21 /backups/$fa")" || fail "fayl shifrlanmagan"
echo "$key" | docker exec -i "$id-b2" sh -c "cat > /tmp/k && age -d -i /tmp/k /backups/$fa | pg_restore -l | grep -q 'TABLE DATA public smoke'" \
  || fail "shifrlangan zaxira ochilmadi"
docker exec "$id-b2" bash /usr/local/bin/backup-loop.sh health || fail "healthcheck (age) sog'lom emas"
wait_for 60 sh -c "docker logs $id-b2 2>&1 | grep -q 'ping yuborilmadi (ok)'" || fail "ping xatosi qayd etilmadi"
echo "   OK: $fa ochildi; ping xatosi zaxirani buzmadi"

echo "5) zaxirasiz healthcheck"
docker run -d --name "$id-b3" --network "$net" -v "$id-v3:/backups" -e PGHOST=nobody.invalid -e BACKUP_PG_WAIT_SECONDS=1 "$img" >/dev/null
sleep 2
docker exec "$id-b3" bash /usr/local/bin/backup-loop.sh health >/dev/null && fail "zaxirasiz healthcheck sog'lom chiqdi"
echo "   OK: unhealthy"
echo "HAMMASI OK"
