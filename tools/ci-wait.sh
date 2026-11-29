#!/usr/bin/env bash
#
# Waits for the CI workflow run of a pushed commit and prints where each of its jobs ran.
#
#   tools/ci-wait.sh [--until-started] [--event <push|workflow_dispatch>] [--run <id>] [<sha>]     (default sha: HEAD)
#
# --event reads only that event's newest run of the commit; --run waits for that run and skips the lookup.
#
# Exit: 0 every job succeeded or was skipped and none was hosted; 1 a job concluded otherwise, or the run has no jobs;
# 3 a push run has a hosted job (any job not skipped whose labels lack self-hosted, a job refused for billing
# included); 2 bad usage, no run appeared, or a job still had no conclusion 600 s after the watch ended. With
# --until-started it returns 0 as soon as a job of the run is in progress. A red run prints its failed steps' log.
set -euo pipefail

usage() { echo "usage: tools/ci-wait.sh [--until-started] [--event <push|workflow_dispatch>] [--run <id>] [<sha>]" >&2; exit 2; }
until_started=
event_filter=()
run=
while [ $# -gt 0 ]; do
    case "$1" in
        --until-started) until_started=1; shift ;;
        --event)
            case "${2:-}" in push | workflow_dispatch) event_filter=(--event "$2") ;; *) usage ;; esac
            shift 2 ;;
        --run)
            case "${2:-}" in '' | *[!0-9]*) usage ;; esac
            run=$2; shift 2 ;;
        -*) usage ;;
        *) break ;;
    esac
done
[ $# -le 1 ] || usage
sha=$(git rev-parse "${1:-HEAD}") || exit 2
repo=$(gh repo view --json nameWithOwner --jq .nameWithOwner) || exit 2

if [ -z "$run" ]; then
    for _ in $(seq 30); do
        run=$(gh run list --workflow ci.yml --commit "$sha" ${event_filter[@]+"${event_filter[@]}"} --limit 1 --json databaseId \
            --jq '.[0].databaseId // empty' || true)
        [ -n "$run" ] && break
        sleep 10
    done
    [ -n "$run" ] || { echo "no CI run for $sha within 300 s" >&2; exit 2; }
fi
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
# The watch returns on a transient error too, and a run can read completed while a job's conclusion is still null.
settled=
for _ in $(seq 60); do
    pending=$(gh api "repos/$repo/actions/runs/$run/jobs?per_page=100" \
        --jq '[.jobs[] | select(.status != "completed" or .conclusion == null)] | length' || echo unknown)
    status=$(gh api "repos/$repo/actions/runs/$run" --jq .status || echo unknown)
    if [ "$status" = completed ] && [ "$pending" = 0 ]; then settled=1; break; fi
    sleep 10
done
[ -n "$settled" ] || { echo "run $url has jobs without a conclusion after 600 s" >&2; exit 2; }
event=$(gh api "repos/$repo/actions/runs/$run" --jq .event)
gh api "repos/$repo/actions/runs/$run/jobs?per_page=100" \
    --jq '.jobs[] | "\(.name) | \(.conclusion) | \(.runner_name // "-") | \(.labels | join(","))"'
echo "$url"

hosted=$(gh api "repos/$repo/actions/runs/$run/jobs?per_page=100" \
    --jq '[.jobs[] | select(.conclusion != "skipped" and ((.labels | index("self-hosted")) | not))] | length')
failed=$(gh api "repos/$repo/actions/runs/$run/jobs?per_page=100" \
    --jq '[.jobs[] | select(.conclusion != "success" and .conclusion != "skipped")] | length')
if [ "$event" = push ] && [ "$hosted" -gt 0 ]; then exit 3; fi
jobs=$(gh api "repos/$repo/actions/runs/$run/jobs?per_page=100" --jq '.jobs | length')
[ "$jobs" -gt 0 ] || { echo "run $url has no jobs" >&2; exit 1; }
if [ "$failed" -ne 0 ]; then
    log=$(gh run view "$run" --log-failed || true)
    if [ -n "$log" ]; then
        printf '%s\n' "$log"
    else
        # gh 2.46 prints nothing for some runs' --log-failed while the jobs API serves the job log, so each failed
        # step's lines are cut from it by the step's start and end second.
        gh api "repos/$repo/actions/runs/$run/jobs?per_page=100" \
            --jq '.jobs[] | .id as $id | .steps[]? | select(.conclusion == "failure") | "\($id)\t\(.started_at)\t\(.completed_at)\t\(.name)"' |
            while IFS=$'\t' read -r id start end name; do
                echo "--- failed step: $name (job $id)"
                gh api "repos/$repo/actions/jobs/$id/logs" | tr -d '\r' |
                    START=${start:0:19} END=${end:0:19} awk \
                        'substr($0, 1, 19) >= ENVIRON["START"] && substr($0, 1, 19) <= ENVIRON["END"]' | tail -n 200
            done || true
    fi
    exit 1
fi
