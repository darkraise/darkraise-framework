#!/usr/bin/env bash
# Checks the artifacts of one attempt of a "Remote crypto spike" run, downloading them first when absent.
#
# Usage: check-run.sh <run id> <attempt> reference|full
#        check-run.sh <run id> spread
#
# reference: the OpenSSH reference files and the macOS probe. full: those, and the vector, probe, cost and
# throughput files of L-JIT, L-AOT and L-AOT-v3, the cold cost, the two listings and the scan.
# Exit: 0 `check-run: ok` (or the `spread:` line); 1 a download or an assertion failed; 2 usage;
#       3 the two attempts' sftp medians differ by more than 20%.
set -euo pipefail

usage() {
  printf '%s\n' "usage: check-run.sh <run id> <attempt> reference|full""       check-run.sh <run id> spread" >&2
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
[ "$mode" = reference ] || [ "$mode" = full ] || usage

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

"$python" - "$dir" "$workflows" "$mode" "$here/../entries.txt" <<'PY'
import json
import os
import sys

directory, workflows, mode, entries = sys.argv[1], sys.argv[2].splitlines(), sys.argv[3], sys.argv[4]
missing = []

COST_OPS = [f"{kernel}.{op}" for kernel in ("x25519-51", "x25519-26") for op in ("keygen", "agree")]
COST_OPS += ["ed25519.sign", "ed25519.verify", "mlkem768.keygen", "mlkem768.encap", "mlkem768.decap"]


def text_of(name, may_be_empty=False):
    """The file's text, or None after recording it as missing."""
    path = os.path.join(directory, name)
    if not os.path.isfile(path) or not (may_be_empty or os.path.getsize(path)):
        missing.append(name)
        return None
    with open(path, encoding="utf-8", errors="replace") as handle:
        return handle.read()


def json_of(name):
    text = text_of(name)
    try:
        return None if text is None else json.loads(text)
    except ValueError:
        missing.append(f"{name}: not JSON")
        return None


def check_cost(name):
    data = json_of(name)
    if data is not None:
        found = {op.get("op") for op in data.get("ops", [])}
        missing.extend(f"{name}: no op {op}" for op in COST_OPS if op not in found)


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

if mode == "full":
    for environment in ("L-JIT", "L-AOT", "L-AOT-v3"):
        vectors = text_of(f"vectors-{environment}.txt")
        if vectors is not None and vectors.splitlines()[-1].strip() != "vectors: ok":
            missing.append(f"vectors-{environment}.txt: does not end in `vectors: ok`")
        text_of(f"probe-{environment}.txt")
        check_cost(f"cost-{environment}.json")
        throughput = json_of(f"throughput-{environment}.json")
        if throughput is not None and throughput.get("platform") != "unsupported":
            if not any(row.get("combo") == "platform" for row in throughput.get("rows", [])):
                missing.append(f"throughput-{environment}.json: no platform row")

    check_cost("cost-cold-L-JIT.json")
    text_of("jit-linux-x64.txt")
    text_of("jit-linux-x64.txt.r2r0.txt", may_be_empty=True)
    text_of("aot-linux-x64.txt")

    scan = text_of("scan-linux-x64.tsv")
    if scan is not None:
        rows = [line.split("\t") for line in scan.splitlines()]
        listed = {(row[0], row[1]) for row in rows if len(row) == 7 and row[5] == "listed"}
        with open(entries, encoding="utf-8") as handle:
            for entry in filter(None, (line.strip() for line in handle)):
                for compiler in ("jit", "aot"):
                    if (entry, compiler) not in listed:
                        missing.append(f"scan-linux-x64.tsv: no listed row for {entry} under {compiler}")

for item in missing:
    print(f"check-run: missing {item}", file=sys.stderr)
if missing:
    sys.exit(1)
print("check-run: ok")
PY
