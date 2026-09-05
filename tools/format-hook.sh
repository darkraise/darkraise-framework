#!/usr/bin/env bash
# PostToolUse(Edit|Write): format the touched C# file with the standalone csharpier CLI.
# Never `dotnet csharpier` (no tool manifest here; it fails and skips formatting silently).
f=$(jq -r '.tool_input.file_path // .tool_response.filePath // empty' 2>/dev/null)
case "$f" in
  *.cs) [ -f "$f" ] && csharpier format "$f" >/dev/null 2>&1 ;;
esac
exit 0
