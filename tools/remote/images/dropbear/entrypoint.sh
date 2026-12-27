#!/bin/sh
set -eu
: "${DARKRAISE_PASSWORD:?DARKRAISE_PASSWORD is not set}"
echo "darkraise:${DARKRAISE_PASSWORD}" | chpasswd
keys=/etc/dropbear
# An old release knows fewer types of key, and an old device has a short one, so a service may name the types and the bits.
for type in ${DARKRAISE_HOST_KEYS:-ed25519 ecdsa rsa}; do
  case "$type" in
    ecdsa) bits=256 ;;
    rsa) bits="${DARKRAISE_RSA_BITS:-3072}" ;;
    *) bits= ;;
  esac
  [ -f "$keys/dropbear_${type}_host_key" ] \
    || /opt/dropbear/bin/dropbearkey -t "$type" ${bits:+-s "$bits"} -f "$keys/dropbear_${type}_host_key" >/dev/null
done
exec /opt/dropbear/sbin/dropbear -F -E -p 22
