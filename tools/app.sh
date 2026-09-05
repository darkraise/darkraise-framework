#!/usr/bin/env bash
# Start, stop and inspect the two desktop apps this repo is developed against, with the PID recorded
# so the session-end hook can stop whatever a session left running.
#
#   tools/app.sh demo start [--no-build]     Win32UI demo (samples/Darkraise.Win32UIDemo)
#   tools/app.sh modder start [--no-build]   darkraise-modder (sibling repo, source-references this one)
#   tools/app.sh <app> stop | status | log
# The modder's Diag.Log writes to %TEMP%\darkraise-modder.log, never to stdout; `log` tails it.
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

APP="${1:-}"; CMD="${2:-}"; OPT="${3:-}"
case "$APP" in
  demo) PROJ="$DEMO_PROJ"; EXE="$DEMO_EXE"; LOGF="" ;;
  modder) PROJ="$MODDER_PROJ"; EXE="$MODDER_EXE"; LOGF="$MODDER_LOG" ;;
  *) sed -n '2,9p' "$0"; exit 2 ;;
esac
PIDFILE="$RUN_DIR/$APP.pid"

case "$CMD" in
  start)
    if [ -f "$PIDFILE" ] && pid_alive "$(cat "$PIDFILE")"; then echo "$APP already running (pid $(cat "$PIDFILE"))"; exit 0; fi
    if [ "$OPT" != "--no-build" ]; then
      "$ROOT/tools/build.sh" "$PROJ" >"$RUN_DIR/$APP-build.log" 2>&1 || { tail -30 "$RUN_DIR/$APP-build.log"; echo "$APP build failed"; exit 1; }
    fi
    [ -n "$LOGF" ] && rm -f "$LOGF"
    PID=$(pwsh -NoProfile -Command "(Start-Process -FilePath '$(winpath "$EXE")' -WorkingDirectory '$(winpath "$(dirname "$EXE")")' -PassThru).Id")
    echo "$PID" >"$PIDFILE"
    echo "$APP started, pid $PID" ;;
  stop)
    [ -f "$PIDFILE" ] || { echo "$APP not started by tools/app.sh"; exit 0; }
    kill_pid "$(cat "$PIDFILE")"; rm -f "$PIDFILE"; echo "$APP stopped" ;;
  status)
    if [ -f "$PIDFILE" ] && pid_alive "$(cat "$PIDFILE")"; then echo "$APP running (pid $(cat "$PIDFILE"))"; else echo "$APP not running"; fi ;;
  log)
    if [ -z "$LOGF" ]; then echo "$APP has no log file; use tools/capture.sh to look at it"; exit 0; fi
    if [ -f "$LOGF" ]; then tail -n "${OPT:-60}" "$LOGF"; else echo "no log at $(winpath "$LOGF")"; fi ;;
  *) sed -n '2,9p' "$0"; exit 2 ;;
esac
