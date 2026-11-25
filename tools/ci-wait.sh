#!/usr/bin/env bash
#
# Waits for the CI workflow run of a pushed commit and prints where each of its jobs ran.
#
#   tools/ci-wait.sh [--until-started] [<sha>]     (default sha: HEAD)
#
# Exit: 0 every job succeeded or was skipped and none was hosted; 1 a job concluded otherwise; 3 a push run has a
# hosted job (any job not skipped whose labels lack self-hosted, a job refused for billing included); 2 bad usage or
# no run appeared. With --until-started it returns 0 as soon as a job of the run is in progress.
set -euo pipefail

until_started=
if [ "${1:-}" = --until-started ]; then until_started=1; shift; fi
[ $# -le 1 ] || { echo "usage: tools/ci-wait.sh [--until-started] [<sha>]" >&2; exit 2; }
sha=$(git rev-parse "${1:-HEAD}") || exit 2
repo=$(gh repo view --json nameWithOwner --jq .nameWithOwner) || exit 2

run=
for _ in $(seq 30); do
    run=$(gh run list --workflow ci.yml --commit "$sha" --limit 1 --json databaseId --jq '.[0].databaseId // empty' || true)
    [ -n "$run" ] && break
    sleep 10
done
[ -n "$run" ] || { echo "no CI run for $sha within 300 s" >&2; exit 2; }
url="https://github.com/$repo/actions/runs/$run"

if [ -n "$until_started" ]; then
    for _ in $(seq 180); do
        if [ -n "$(gh api "repos/$repo/actions/runs/$run/jobs" --jq '.jobs[] | select(.status == "in_progress") | .id' || true)" ]; then
            echo "started: $url"
            exit 0
        fi
        sleep 10
    done
    echo "run $url did not start within 1800 s" >&2
    exit 2
fi

gh run watch "$run" --interval 30 > /dev/null 2>&1 || true
event=$(gh api "repos/$repo/actions/runs/$run" --jq .event)
gh api "repos/$repo/actions/runs/$run/jobs?per_page=100" \
    --jq '.jobs[] | "\(.name) | \(.conclusion) | \(.runner_name // "-") | \(.labels | join(","))"'
echo "$url"

hosted=$(gh api "repos/$repo/actions/runs/$run/jobs?per_page=100" \
    --jq '[.jobs[] | select(.conclusion != "skipped" and ((.labels | index("self-hosted")) | not))] | length')
failed=$(gh api "repos/$repo/actions/runs/$run/jobs?per_page=100" \
    --jq '[.jobs[] | select(.conclusion != "success" and .conclusion != "skipped")] | length')
if [ "$event" = push ] && [ "$hosted" -gt 0 ]; then exit 3; fi
[ "$failed" -eq 0 ] || exit 1
