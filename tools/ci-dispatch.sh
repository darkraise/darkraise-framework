#!/usr/bin/env bash
#
# Dispatches ci.yml on the pushed branch at HEAD with the given inputs and waits for that run through ci-wait.sh.
#
#   tools/ci-dispatch.sh [--expect-step <name>]... <input>=<value>...
#
# Exit: ci-wait.sh's code for the dispatched run, except 1 when an --expect-step names a step that concluded success
# in no job of it; 2 on bad usage, a detached HEAD, a branch whose origin copy is not HEAD, no new run within 300 s, or
# more than one new run 10 s after the first appeared (a concurrent dispatch of the same commit cannot be told apart
# from this one).
#
# CI_DISPATCH_BRANCH, when set and non-empty, names the branch to dispatch in place of the checked-out one (a local
# branch pushed under another name); origin's copy of it must still be HEAD.
#
# CI_DISPATCH_RUN_FILE, when set and non-empty, receives the chosen run's id and a newline before the wait begins.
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
    case "$input" in ?*=*) fields+=(-f "$input") ;; *) usage ;; esac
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

# gh 2.46 prints no id for a dispatched run, so the run is the one id that appears after the dispatch.
dispatch_ids() {
    gh run list --workflow ci.yml --event workflow_dispatch --commit "$sha" --json databaseId --jq '.[].databaseId' |
        sed '/^$/d' | sort
}
new_ids() { comm -13 <(printf '%s\n' "$before") <(dispatch_ids) | sed '/^$/d' | sort -n | tr '\n' ' ' | sed 's/ $//'; }
before=$(dispatch_ids) || { echo "could not list the dispatch runs of $sha" >&2; exit 2; }
gh workflow run ci.yml --ref "$branch" "${fields[@]}"
new=
for _ in $(seq 30); do
    new=$(new_ids)
    [ -n "$new" ] && break
    sleep 10
done
[ -n "$new" ] || { echo "no dispatch run appeared within 300 s" >&2; exit 2; }
# A concurrent dispatch's run can be listed before this one's, so the list is read once more before one is chosen.
sleep 10
new=$(new_ids)
case "$new" in
    '') echo "the dispatch runs of $sha could not be listed again" >&2; exit 2 ;;
    *' '*) echo "ambiguous dispatch runs: $new" >&2; exit 2 ;;
esac
if [ -n "${CI_DISPATCH_RUN_FILE:-}" ]; then printf '%s\n' "$new" >"$CI_DISPATCH_RUN_FILE"; fi

rc=0
"$(dirname "$0")/ci-wait.sh" --run "$new" "$sha" || rc=$?
if [ "$rc" -eq 0 ] && [ ${#expect[@]} -gt 0 ]; then
    succeeded=$(gh api "repos/$repo/actions/runs/$new/jobs?per_page=100" \
        --jq '.jobs[].steps[]? | select(.conclusion == "success") | .name') ||
        { echo "could not read the jobs of run https://github.com/$repo/actions/runs/$new" >&2; exit 2; }
    for name in "${expect[@]}"; do
        if ! grep -Fxq -- "$name" <<<"$succeeded"; then
            echo "step '$name' concluded success in no job of run https://github.com/$repo/actions/runs/$new" >&2
            exit 1
        fi
    done
fi
exit "$rc"
