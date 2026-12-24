#!/usr/bin/env bash
# deploy/.env ni tasodifiy sirlar bilan yaratadi. Mavjud faylga tegmaydi.
# Ishlatish: ./init-env.sh <host yoki IP> [tls: internal|email]
set -euo pipefail
cd "$(dirname "$0")"
[ -f .env ] && { echo ".env allaqachon bor, o'zgartirilmadi"; exit 1; }
host="${1:?host yoki IP bering, masalan: ./init-env.sh crm.example.uz admin@example.uz}"
tls="${2:-internal}"
rnd() { head -c 64 /dev/urandom | base64 | tr -dc 'A-Za-z0-9' | head -c "$1"; }
umask 077
mkdir -p backups   # docker yaratsa root egaligida bo'lib qoladi
cat > .env <<ENV
SITE_ADDRESS=$host
PUBLIC_URL=https://$host
TLS_MODE=$tls
HTTP_PORT=80
HTTPS_PORT=443
TIME_ZONE=Asia/Tashkent
POSTGRES_PASSWORD=$(rnd 32)
APP_DB_PASSWORD=$(rnd 32)
REDIS_PASSWORD=$(rnd 32)
SIGNING_KEY=$(rnd 48)
# DATA_KEY yo'qolsa MFA va chat xabarlari o'qilmaydi: bazadan ALOHIDA joyda saqlang
DATA_KEY=$(rnd 48)
SMTP_HOST=mailpit
SMTP_PORT=1025
SMTP_TLS=false
SMTP_USER=
SMTP_PASSWORD=
SMTP_FROM="CRM <no-reply@$host>"
MAILPIT_PORT=8025
GEMINI_API_KEY=
BACKUP_KEEP_DAYS=14
BACKUP_HOUR=02:00
# ixtiyoriy: ping URL (healthchecks.io), age ochiq kaliti (shifrlash), rclone remote (boshqa joyga nusxa) — README
BACKUP_ALERT_URL=
BACKUP_AGE_RECIPIENT=
RCLONE_REMOTE=
BACKUP_UID=$(id -u)
BACKUP_GID=$(id -g)
ENV
echo "deploy/.env yaratildi. Standart bo'lmagan port bo'lsa HTTPS_PORT va PUBLIC_URL ni birga o'zgartiring."
