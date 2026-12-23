#!/bin/sh
set -eu
: "${DARKRAISE_PASSWORD:?DARKRAISE_PASSWORD is not set}"
echo "darkraise:${DARKRAISE_PASSWORD}" | chpasswd
keys=/opt/openssh/etc
[ -f "$keys/ssh_host_ed25519_key" ] || /opt/openssh/bin/ssh-keygen -q -N '' -t ed25519 -f "$keys/ssh_host_ed25519_key"
[ -f "$keys/ssh_host_ecdsa_key" ] || /opt/openssh/bin/ssh-keygen -q -N '' -t ecdsa -b 256 -f "$keys/ssh_host_ecdsa_key"
[ -f "$keys/ssh_host_rsa_key" ] || /opt/openssh/bin/ssh-keygen -q -N '' -t rsa -b 3072 -f "$keys/ssh_host_rsa_key"
# DARKRAISE_SSHD_OPTIONS holds several arguments, so it stands without quotes and the shell splits it.
exec /opt/openssh/sbin/sshd -D -e ${DARKRAISE_SSHD_OPTIONS:-}
