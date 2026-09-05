#!/usr/bin/env bash
# SessionEnd: stop only what tools/app.sh recorded, then release the build server.
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
for f in "$RUN_DIR"/*.pid; do
  [ -f "$f" ] || continue
  kill_pid "$(cat "$f")"
  rm -f "$f"
done
build_server_shutdown
exit 0
