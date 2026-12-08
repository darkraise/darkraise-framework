#!/usr/bin/env bash
# Checks the artifacts of one attempt of a "Remote crypto spike" run, downloading them first when absent.
#
# Usage: check-run.sh <run id> <attempt> reference
#        check-run.sh <run id> spread
# Exit: 0 `check-run: ok` (or the `spread:` line); 1 a download or an assertion failed; 2 usage;
#       3 the two attempts' sftp medians differ by more than 20%.
set -euo pipefail

usage() {
  printf '%s\n' "usage: check-run.sh <run id> <attempt> reference" "       check-run.sh <run id> spread" >&2
  exit 2
}

here=$(cd "$(dirname "$0")" && pwd)
results=$(cd "$here/.." && pwd)/results
cd "$here"

python=python3
command -v "$python" >/dev/null 2>&1 || python=python

[ $# -ge 2 ] || usage
run=$1
[[ $run =~ ^[0-9]+$ ]] || usage

if [ "$2" = spread ]; then
  [ $# -eq 2 ] || usage
  for attempt in 1 2; do
    [ -f "$results/$run-$attempt/reference.json" ] || {
      echo "check-run: no $results/$run-$attempt/reference.json (run mode reference for attempt $attempt first)" >&2
      exit 1
    }
  done
  "$python" - "$results/$run-1/reference.json" "$results/$run-2/reference.json" <<'PY'
import json
import sys

first, second = (json.load(open(path, encoding="utf-8")) for path in sys.argv[1:3])


def spread(key):
    a, b = first[key]["median"], second[key]["median"]
    return abs(a - b) / min(a, b) * 100


download, upload = spread("sftpDownloadMiBs"), spread("sftpUploadMiBs")
print(f"spread: download {download:.1f}% upload {upload:.1f}%")
sys.exit(3 if max(download, upload) > 20 else 0)
PY
  exit $?
fi

[ $# -eq 3 ] || usage
attempt=$2
mode=$3
[[ $attempt =~ ^[0-9]+$ ]] || usage
[ "$mode" = reference ] || usage

dir=$results/$run-$attempt
if [ ! -d "$dir" ]; then
  mkdir -p "$dir"
  if ! gh run download "$run" -n "remote-crypto-spike-$attempt" -n "remote-crypto-spike-macos-$attempt" -D "$dir"; then
    rm -rf "$dir"
    echo "check-run: could not download the artifacts of run $run attempt $attempt" >&2
    exit 1
  fi
  # gh writes one subdirectory per artifact when more than one name is given.
  for sub in "$dir"/*/; do
    [ -d "$sub" ] || continue
    find "$sub" -type f -exec mv {} "$dir"/ \;
    rm -rf "$sub"
  done
fi

sha=$(gh run view "$run" --json headSha -q .headSha)
workflows=$(gh run list --commit "$sha" --json workflowName -q '.[].workflowName')

"$python" - "$dir" "$workflows" <<'PY'
import json
import os
import sys

directory, workflows = sys.argv[1], sys.argv[2].splitlines()
missing = []

reference = os.path.join(directory, "reference.json")
if not os.path.isfile(reference):
    missing.append("reference.json")
else:
    data = json.load(open(reference, encoding="utf-8"))
    for key, count in (("sshMs", 30), ("sftpDownloadMiBs", 5), ("sftpUploadMiBs", 5)):
        samples = data.get(key, {}).get("samples")
        if not isinstance(samples, list) or len(samples) != count:
            found = len(samples) if isinstance(samples, list) else "no"
            missing.append(f"reference.json {key}.samples: {found} samples, expected {count}")

if not os.path.isfile(os.path.join(directory, "host.txt")):
    missing.append("host.txt")

probe = os.path.join(directory, "probe-macos.txt")
if not os.path.isfile(probe):
    missing.append("probe-macos.txt")
elif not any(line.startswith("MLKem=") for line in open(probe, encoding="utf-8")):
    missing.append("probe-macos.txt: no MLKem= line")

if "Remote crypto spike" not in workflows:
    missing.append("a `Remote crypto spike` run on the head commit")
if "CI" in workflows:
    missing.append("no `CI` run on the head commit (one ran)")

for item in missing:
    print(f"check-run: missing {item}", file=sys.stderr)
if missing:
    sys.exit(1)
print("check-run: ok")
PY
