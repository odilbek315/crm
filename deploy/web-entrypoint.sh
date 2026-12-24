#!/bin/sh
# Caddy'ni ishga tushiradi. CADDY_TLS berilmasa SITE_ADDRESS'dan aniqlanadi:
#   http://... yoki :port (mavjud proksi ortida, TLS'ni u tugatadi) -> tls yo'q
#   boshqasi (domen/IP)                                            -> "tls $TLS_MODE" (internal yoki email)
set -eu
if [ -z "${CADDY_TLS+x}" ]; then
  case "${SITE_ADDRESS:-}" in
    http://*|:*) CADDY_TLS="" ;;
    *) CADDY_TLS="tls ${TLS_MODE:-internal}" ;;
  esac
  export CADDY_TLS
fi
exec caddy run --config /etc/caddy/Caddyfile --adapter caddyfile
