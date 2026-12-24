# restore.sh va restore-drill.sh uchun umumiy funksiyalar (source qilinadi).
# shellcheck shell=bash

# Tiklashdan oldin ilova roli bo'lishi kerak (grant'lar unga tayanadi); parolni keyin `migrate` o'rnatadi.
# shellcheck disable=SC2034
CREATE_APP_ROLE="do \$\$ begin if not exists (select 1 from pg_roles where rolname='crm_app') then create role crm_app login nosuperuser nobypassrls nocreatedb nocreaterole noinherit; end if; end \$\$"

# hostda age o'rnatilmagan bo'lsa zaxira image'i ichida ochiladi (deploy/Dockerfile.backup; prod: crm-prod-backup:<tag>)
AGE_IMAGE="${AGE_IMAGE:-crm-uat-backup}"

check_decryptable() {
  case "$1" in
    *.age)
      [ -n "${BACKUP_AGE_IDENTITY:-}" ] && [ -r "$BACKUP_AGE_IDENTITY" ] \
        || { echo "Shifrlangan zaxira: BACKUP_AGE_IDENTITY=<yopiq kalit fayli> bering" >&2; exit 1; }
      if ! command -v age >/dev/null; then
        docker run --rm --entrypoint age "$AGE_IMAGE" --version >/dev/null 2>&1 \
          || { echo "age topilmadi: o'rnating (dnf/apt install age) yoki AGE_IMAGE=<zaxira image> bering" >&2; exit 1; }
      fi ;;
  esac
}

# Zaxira faylini (kerak bo'lsa ochib) stdout'ga chiqaradi: pg_restore stdin'dan o'qiydi, ochiq nusxa diskka tushmaydi.
dump_stream() {
  case "$1" in
    *.age)
      if command -v age >/dev/null; then
        age -d -i "$BACKUP_AGE_IDENTITY" "$1"
      else
        # kalit buyruq qatorida ko'rinmasin: muhit orqali, konteyner ichida faylga yozilib, konteyner bilan o'chadi
        AGE_KEY="$(cat "$BACKUP_AGE_IDENTITY")" docker run --rm -i -e AGE_KEY --entrypoint sh "$AGE_IMAGE" \
          -c 'umask 077; printf "%s\n" "$AGE_KEY" > /tmp/k && exec age -d -i /tmp/k' < "$1"
      fi ;;
    *) cat "$1" ;;
  esac
}
