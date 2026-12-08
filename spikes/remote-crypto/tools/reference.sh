#!/usr/bin/env bash
# Times OpenSSH against a loopback sshd run as the current user: the connection (key exchange, host key check and
# public-key authentication) and sftp throughput with chacha20-poly1305@openssh.com. Linux only.
#
# Usage: reference.sh <out.json>
set -euo pipefail

out=${1:?usage: reference.sh <out.json>}
port=2222
payload_mib=1024
src=/dev/shm/spike-src
dst=/dev/shm/spike-dst

sshd_bin=$(command -v sshd || true)
[ -n "$sshd_bin" ] || sshd_bin=/usr/sbin/sshd
[ -x "$sshd_bin" ] || { echo "reference: no sshd" >&2; exit 1; }

work=$(mktemp -d)
pidfile=$work/sshd.pid

cleanup() {
  status=$?
  if [ -f "$pidfile" ]; then
    kill "$(cat "$pidfile")" 2>/dev/null || true
  fi
  if [ "$status" -ne 0 ] && [ -f "$work/sshd.log" ]; then
    echo "reference: failed; sshd log follows" >&2
    cat "$work/sshd.log" >&2
  fi
  rm -rf "$work" "$src" "$dst"
}
trap cleanup EXIT

ssh-keygen -q -t ed25519 -N '' -f "$work/host_key"
ssh-keygen -q -t ed25519 -N '' -f "$work/user_key"
cp "$work/user_key.pub" "$work/authorized_keys"
printf '[127.0.0.1]:%s %s\n' "$port" "$(cut -d' ' -f1,2 "$work/host_key.pub")" > "$work/known_hosts"

cat > "$work/sshd_config" <<EOF
Port $port
ListenAddress 127.0.0.1
HostKey $work/host_key
AuthorizedKeysFile $work/authorized_keys
PubkeyAuthentication yes
PasswordAuthentication no
UsePAM no
StrictModes no
PidFile $pidfile
Subsystem sftp internal-sftp
EOF

"$sshd_bin" -f "$work/sshd_config" -E "$work/sshd.log"

opts=(
  -o BatchMode=yes
  -o StrictHostKeyChecking=yes
  -o "UserKnownHostsFile=$work/known_hosts"
  -o KexAlgorithms=curve25519-sha256
  -o HostKeyAlgorithms=ssh-ed25519
  -o PubkeyAcceptedAlgorithms=ssh-ed25519
  -i "$work/user_key"
)

connect() { ssh -p "$port" "${opts[@]}" 127.0.0.1 true; }

ready=0
for _ in $(seq 1 50); do
  if connect 2>/dev/null; then ready=1; break; fi
  sleep 0.2
done
[ "$ready" -eq 1 ] || { echo "reference: sshd did not accept a connection" >&2; connect; exit 1; }

# Prints the wall time of a command in nanoseconds.
elapsed() {
  local start end
  start=$(date +%s%N)
  "$@" >/dev/null
  end=$(date +%s%N)
  echo $((end - start))
}

for _ in 1 2 3; do connect; done
: > "$work/ssh.ns"
for _ in $(seq 1 30); do elapsed connect >> "$work/ssh.ns"; done

head -c $((payload_mib * 1024 * 1024)) /dev/urandom > "$src"
printf 'put %s %s\n' "$src" "$dst" > "$work/put.batch"

download() { sftp -P "$port" -c chacha20-poly1305@openssh.com "${opts[@]}" "127.0.0.1:$src" /dev/null; }
upload() { sftp -P "$port" -c chacha20-poly1305@openssh.com "${opts[@]}" -b "$work/put.batch" 127.0.0.1; }

: > "$work/download.ns"
for _ in 1 2 3 4 5; do elapsed download >> "$work/download.ns"; done
: > "$work/upload.ns"
for _ in 1 2 3 4 5; do
  elapsed upload >> "$work/upload.ns"
  [ "$(stat -c %s "$dst")" -eq $((payload_mib * 1024 * 1024)) ] || { echo "reference: upload wrote a short file" >&2; exit 1; }
done

mkdir -p "$(dirname "$out")"
python3 - "$out" "$(ssh -V 2>&1)" "$payload_mib" "$work/ssh.ns" "$work/download.ns" "$work/upload.ns" <<'PY'
import json
import statistics
import sys

out, version, payload_mib = sys.argv[1], sys.argv[2], int(sys.argv[3])
ssh_ns, download_ns, upload_ns = ([int(line) for line in open(path)] for path in sys.argv[4:7])

ssh_ms = [round(ns / 1e6, 3) for ns in ssh_ns]
ssh_median_s = statistics.median(ssh_ns) / 1e9


def rates(samples):
    # A transfer's wall time includes one connection; the rate is the payload over the rest.
    values = [round(payload_mib / (ns / 1e9 - ssh_median_s), 2) for ns in samples]
    return {"median": statistics.median(values), "samples": values}


reference = {
    "sshVersion": version,
    "sshMs": {"median": round(statistics.median(ssh_ms), 3), "min": min(ssh_ms), "max": max(ssh_ms), "samples": ssh_ms},
    "sftpDownloadMiBs": rates(download_ns),
    "sftpUploadMiBs": rates(upload_ns),
}
with open(out, "w", encoding="utf-8") as handle:
    json.dump(reference, handle, indent=2)
    handle.write("\n")
print(json.dumps(reference))
PY
