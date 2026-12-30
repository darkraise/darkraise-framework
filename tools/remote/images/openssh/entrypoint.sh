#!/bin/sh
set -eu
: "${DARKRAISE_PASSWORD:?DARKRAISE_PASSWORD is not set}"
echo "darkraise:${DARKRAISE_PASSWORD}" | chpasswd
keys=/opt/openssh/etc
[ -f "$keys/ssh_host_ed25519_key" ] || /opt/openssh/bin/ssh-keygen -q -N '' -t ed25519 -f "$keys/ssh_host_ed25519_key"
[ -f "$keys/ssh_host_ecdsa_key" ] || /opt/openssh/bin/ssh-keygen -q -N '' -t ecdsa -b 256 -f "$keys/ssh_host_ecdsa_key"
[ -f "$keys/ssh_host_rsa_key" ] || /opt/openssh/bin/ssh-keygen -q -N '' -t rsa -b 3072 -f "$keys/ssh_host_rsa_key"
# An authority, and its certificate over each host key for the address at which the server is published.
[ -f "$keys/host_ca" ] || /opt/openssh/bin/ssh-keygen -q -N '' -t ed25519 -f "$keys/host_ca"
for type in ed25519 ecdsa rsa; do
  [ -f "$keys/ssh_host_${type}_key-cert.pub" ] || /opt/openssh/bin/ssh-keygen -q -s "$keys/host_ca" -h -I "$type" \
    -n 127.0.0.1 -V always:forever "$keys/ssh_host_${type}_key.pub"
done
# The log goes to the container's output and to a file that the tests' user can read: it alone says why a login was refused. It
# goes through a pipe with a name, so that sshd stays the container's first process and gets its signals.
log=/var/log/darkraise/sshd.log
pipe=/run/sshd-log
install -d -m 0755 "${log%/*}"
: > "$log"
chmod 0644 "$log"
[ -p "$pipe" ] || mkfifo -m 0600 "$pipe"
tee -a "$log" < "$pipe" >&2 &
# DARKRAISE_SSHD_OPTIONS holds several arguments, so it stands without quotes and the shell splits it.
exec /opt/openssh/sbin/sshd -D -e \
  -o "HostCertificate=$keys/ssh_host_ed25519_key-cert.pub" \
  -o "HostCertificate=$keys/ssh_host_ecdsa_key-cert.pub" \
  -o "HostCertificate=$keys/ssh_host_rsa_key-cert.pub" \
  ${DARKRAISE_SSHD_OPTIONS:-} \
  2> "$pipe"
