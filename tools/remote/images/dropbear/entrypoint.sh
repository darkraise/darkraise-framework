#!/bin/sh
set -eu
: "${DARKRAISE_PASSWORD:?DARKRAISE_PASSWORD is not set}"
echo "darkraise:${DARKRAISE_PASSWORD}" | chpasswd
keys=/etc/dropbear
[ -f "$keys/dropbear_ed25519_host_key" ] || /opt/dropbear/bin/dropbearkey -t ed25519 -f "$keys/dropbear_ed25519_host_key" >/dev/null
[ -f "$keys/dropbear_ecdsa_host_key" ] || /opt/dropbear/bin/dropbearkey -t ecdsa -s 256 -f "$keys/dropbear_ecdsa_host_key" >/dev/null
[ -f "$keys/dropbear_rsa_host_key" ] || /opt/dropbear/bin/dropbearkey -t rsa -s 3072 -f "$keys/dropbear_rsa_host_key" >/dev/null
exec /opt/dropbear/sbin/dropbear -F -E -p 22
