#!/usr/bin/env bash
# tool_check.sh MODULE[.CLASS]...: tool tests side by side on the Windows PC, from the repository's root in Git Bash, with what
# this PC lacks for them: a python3, PyYAML and Git's bash. The environment is made once, in .superpowers/run/py.
# Exit 0 when no test is red but the two that cannot run here and are green in the push run.
set -uo pipefail
known='test_captures_step_checks_the_manifest|test_core_runs_both_assemblies'
py=.superpowers/run/py
if [ ! -x "$py/Scripts/python3.exe" ]; then
    python -m venv "$py" && "$py/Scripts/python" -m pip install -q --disable-pip-version-check pyyaml || exit 2
    cp "$py/Scripts/python.exe" "$py/Scripts/python3.exe" || exit 2
fi
export PATH="$(cygpath -u "$PWD")/$py/Scripts:$PATH"
python3 -c "import yaml" || { echo "no python3 with PyYAML in $py" >&2; exit 2; }
out=.superpowers/run/tool-check
mkdir -p "$out"
pids=()
for module in "$@"; do
    timeout 110 python docs/dforge/work/2026-12-25-2243-remote-ci-time/evidence/gitbash_tests.py "$module" > "$out/$module.txt" 2>&1 &
    pids+=("$!")
done
rc=0
i=0
for module in "$@"; do
    wait "${pids[$i]}"; code=$?; i=$((i + 1))
    echo "$module: exit $code, $(grep -aE '^Ran ' "$out/$module.txt")"
    [ "$code" -eq 0 ] && continue
    red=$(grep -aE '^(FAIL|ERROR):' "$out/$module.txt" | sort -u)
    printf '%s\n' "$red" | head -20
    if [ -z "$red" ] || grep -qvE "$known" <<<"$red"; then rc=1; else echo "    known on this PC"; fi
done
exit "$rc"
