#!/usr/bin/env bash
#
# Dispatches ci.yml on the pushed branch at HEAD with the given inputs and waits for that run through ci-wait.sh.
#
#   tools/ci-dispatch.sh [--expect-step <name>]... <input>=<value>...
#
# Exit: ci-wait.sh's code for the dispatched run, except 1 when an --expect-step names a step that concluded success
# in no job of it; 2 on bad usage, a detached HEAD, a branch whose origin copy is not HEAD, or a dispatch that GitHub
# refused or did not answer with the run's id, when a run may have started all the same.
#
# Dispatches of one commit may be started together: each waits for its own run.
#
# CI_DISPATCH_BRANCH, when set and non-empty, names the branch to dispatch in place of the checked-out one (a local
# branch pushed under another name); origin's copy of it must still be HEAD.
#
# CI_DISPATCH_RUN_FILE, when set and non-empty, receives the run's id and a newline before the wait begins.
set -euo pipefail

usage() { echo "usage: tools/ci-dispatch.sh [--expect-step <name>]... <input>=<value>..." >&2; exit 2; }
expect=()
while [ "${1:-}" = --expect-step ]; do
    [ $# -ge 2 ] || usage
    expect+=("$2")
    shift 2
done
[ $# -ge 1 ] || usage
fields=()
for input in "$@"; do
    case "$input" in ?*=*) fields+=(-f "inputs[${input%%=*}]=${input#*=}") ;; *) usage ;; esac
done

if [ -n "${CI_DISPATCH_BRANCH:-}" ]; then
    branch=$CI_DISPATCH_BRANCH
else
    branch=$(git symbolic-ref --quiet --short HEAD) || { echo "HEAD is detached; dispatch runs on a branch" >&2; exit 2; }
fi
sha=$(git rev-parse HEAD)
pushed=$(git ls-remote origin "refs/heads/$branch" | cut -f1)
[ "$pushed" = "$sha" ] || { echo "origin's $branch is not HEAD ($sha); push it first" >&2; exit 2; }
repo=$(gh repo view --json nameWithOwner --jq .nameWithOwner) || exit 2

# GitHub answers with the new run's id, so another dispatch of the same commit is never taken for this one.
run=$(gh api "repos/$repo/actions/workflows/ci.yml/dispatches" --method POST -f "ref=$branch" "${fields[@]}" \
    -F return_run_details=true --jq '.workflow_run_id // empty') || run=
case "$run" in
    '' | *[!0-9]*)
        echo "the dispatch was not answered with a run's id; unless it was refused, a run may have started:" \
            "https://github.com/$repo/actions/workflows/ci.yml" >&2
        exit 2 ;;
esac
if [ -n "${CI_DISPATCH_RUN_FILE:-}" ]; then printf '%s\n' "$run" >"$CI_DISPATCH_RUN_FILE"; fi

rc=0
"$(dirname "$0")/ci-wait.sh" --run "$run" "$sha" || rc=$?
if [ "$rc" -eq 0 ] && [ ${#expect[@]} -gt 0 ]; then
    succeeded=$(gh api "repos/$repo/actions/runs/$run/jobs?per_page=100" \
        --jq '.jobs[].steps[]? | select(.conclusion == "success") | .name') ||
        { echo "could not read the jobs of run https://github.com/$repo/actions/runs/$run" >&2; exit 2; }
    for name in "${expect[@]}"; do
        if ! grep -Fxq -- "$name" <<<"$succeeded"; then
            echo "step '$name' concluded success in no job of run https://github.com/$repo/actions/runs/$run" >&2
            exit 1
        fi
    done
fi
exit "$rc"
