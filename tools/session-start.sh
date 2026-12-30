#!/usr/bin/env bash
# SessionStart: put the facts a session otherwise re-derives by hand into context.
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
cd "$ROOT" || exit 0
echo "darkraise-framework session facts:"
echo "- branch $(git rev-parse --abbrev-ref HEAD 2>/dev/null) @ $(git rev-parse --short HEAD 2>/dev/null), $(git status --porcelain 2>/dev/null | wc -l | tr -d ' ') dirty path(s)"
# The limit of tools/tests/test_guides.py, seen here before a push run is red.
size=$(tr -d '\r' 2>/dev/null <CLAUDE.md | wc -c | tr -d ' ')
if [ "$size" -gt 25000 ]; then
  echo "- CLAUDE.md has $size bytes, over its limit of 25000: move text to the guide it belongs to (docs/guides/README.md)"
fi
latest=$(ls -td .superpowers/sdd/*/ 2>/dev/null | head -1)
if [ -n "$latest" ] && [ -f "$latest/progress.md" ]; then
  echo "- latest SDD ledger: ${latest}progress.md"
  echo "  last entry: $(grep -v '^[[:space:]]*$' "$latest/progress.md" | tail -1 | cut -c1-160)"
fi
cfg="$HOME/.claude.json"
if [ -f "$cfg" ] && command -v jq >/dev/null; then
  down=""
  while IFS=$'\t' read -r name url; do
    [ -z "$url" ] && continue
    code=$(curl -s -m 2 -o /dev/null -w '%{http_code}' "$url" 2>/dev/null)
    [ "$code" = "000" ] && down="$down $name"
  done < <(jq -r '.mcpServers // {} | to_entries[] | select(.value.url) | [.key, .value.url] | @tsv' "$cfg" 2>/dev/null)
  [ -n "$down" ] && echo "- MCP servers unreachable:$down (connection failure, not missing config)"
fi
stray=$(pwsh -NoProfile -File "$ROOT/tools/orphans.ps1" 2>/dev/null | grep -vc '^no darkraise' || true)
if [ "${stray:-0}" -gt 0 ] 2>/dev/null; then
  echo "- $stray darkraise process(es) already running; see: pwsh -NoProfile -File tools/orphans.ps1"
fi
exit 0
