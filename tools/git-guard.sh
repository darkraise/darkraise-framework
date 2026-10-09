#!/usr/bin/env bash
# PreToolUse(Bash): two guards on git commands issued by Claude.
#  1. `git push` is denied. The owner pushes. Prefix the command with ALLOW_PUSH=1 when the owner
#     has asked for a push in this conversation.
#  2. `git commit` is denied while a staged .cs file is not csharpier-clean, so unformatted code
#     never lands.
cmd=$(jq -r '.tool_input.command // empty' 2>/dev/null)
deny() {
  jq -cn --arg r "$1" '{hookSpecificOutput:{hookEventName:"PreToolUse",permissionDecision:"deny",permissionDecisionReason:$r}}'
  exit 0
}

if printf '%s' "$cmd" | grep -Eq '(^|[;&|[:space:]])git[[:space:]]+push([[:space:]]|$)'; then
  printf '%s' "$cmd" | grep -q 'ALLOW_PUSH=1' || deny "git push is reserved for the repository owner. If the owner asked for a push in this conversation, re-run with ALLOW_PUSH=1 in front of the command."
fi

if printf '%s' "$cmd" | grep -Eq '(^|[;&|[:space:]])git[[:space:]]+commit([[:space:]]|$)'; then
  root=$(git rev-parse --show-toplevel 2>/dev/null) || exit 0
  cd "$root" || exit 0
  mapfile -t staged < <(git diff --cached --name-only --diff-filter=ACMR -- '*.cs')
  [ ${#staged[@]} -eq 0 ] && exit 0
  # One csharpier call per 100 paths: a single call with every staged path overflows the Windows
  # command-line limit on a large commit and is misreported as unformatted code.
  for ((i = 0; i < ${#staged[@]}; i += 100)); do
    out=$(csharpier check "${staged[@]:i:100}" 2>&1) || deny "staged C# is not csharpier-formatted. Run: csharpier format <files>, re-stage, then commit. $(printf '%s' "$out" | head -5 | tr '\n' ' ')"
  done
fi
exit 0
