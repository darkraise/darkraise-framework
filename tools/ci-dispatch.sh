#!/usr/bin/env bash
#
# Dispatches ci.yml on the pushed branch at HEAD with the given inputs and waits for that run through ci-wait.sh.
#
#   tools/ci-dispatch.sh [--expect-step <name>] <input>=<value>...
#
# Exit: ci-wait.sh's code for the dispatched run, except 1 when --expect-step names a step that concluded success in
# no job of it; 2 on bad usage, a detached HEAD, a branch whose origin copy is not HEAD, no new run within 300 s, or
# more than one new run (a concurrent dispatch of the same commit cannot be told apart from this one).
set -euo pipefail

usage() { echo "usage: tools/ci-dispatch.sh [--expect-step <name>] <input>=<value>..." >&2; exit 2; }
expect=
if [ "${1:-}" = --expect-step ]; then
    [ $# -ge 2 ] || usage
    expect=$2
    shift 2
fi
[ $# -ge 1 ] || usage
fields=()
for input in "$@"; do
    case "$input" in ?*=*) fields+=(-f "$input") ;; *) usage ;; esac
done

branch=$(git symbolic-ref --quiet --short HEAD) || { echo "HEAD is detached; dispatch runs on a branch" >&2; exit 2; }
sha=$(git rev-parse HEAD)
pushed=$(git ls-remote origin "refs/heads/$branch" | cut -f1)
[ "$pushed" = "$sha" ] || { echo "origin's $branch is not HEAD ($sha); push it first" >&2; exit 2; }
repo=$(gh repo view --json nameWithOwner --jq .nameWithOwner) || exit 2

# gh 2.46 prints no id for a dispatched run, so the run is the one id that appears after the dispatch.
dispatch_ids() {
    gh run list --workflow ci.yml --event workflow_dispatch --commit "$sha" --json databaseId --jq '.[].databaseId' |
        sed '/^$/d' | sort
}
before=$(dispatch_ids)
gh workflow run ci.yml --ref "$branch" "${fields[@]}"
new=
for _ in $(seq 30); do
    new=$(comm -13 <(printf '%s\n' "$before") <(dispatch_ids) | sed '/^$/d' | sort -n | tr '\n' ' ' | sed 's/ $//')
    [ -n "$new" ] && break
    sleep 10
done
[ -n "$new" ] || { echo "no dispatch run appeared within 300 s" >&2; exit 2; }
case "$new" in *' '*) echo "ambiguous dispatch runs: $new" >&2; exit 2 ;; esac

rc=0
"$(dirname "$0")/ci-wait.sh" --run "$new" "$sha" || rc=$?
if [ "$rc" -eq 0 ] && [ -n "$expect" ]; then
    if ! gh api "repos/$repo/actions/runs/$new/jobs?per_page=100" \
        --jq '.jobs[].steps[]? | select(.conclusion == "success") | .name' | grep -Fxq -- "$expect"; then
        echo "step '$expect' concluded success in no job of run https://github.com/$repo/actions/runs/$new" >&2
        exit 1
    fi
fi
exit "$rc"
