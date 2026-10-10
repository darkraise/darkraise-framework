# Shared helpers for the tools/ scripts. Source, do not execute.
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RUN_DIR="$ROOT/.superpowers/run"
mkdir -p "$RUN_DIR"
DEMO_PROJ="$ROOT/samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj"
DEMO_EXE="$ROOT/samples/Darkraise.Win32UIDemo/bin/Debug/net10.0-windows/Darkraise.Win32UIDemo.exe"
MODDER_ROOT="$(cd "$ROOT/.." && pwd)/darkraise-modder"
MODDER_PROJ="$MODDER_ROOT/src/DarkraiseModder/DarkraiseModder.csproj"
MODDER_EXE="$MODDER_ROOT/src/DarkraiseModder/bin/Debug/net10.0-windows/DarkraiseModder.exe"
MODDER_LOG="$LOCALAPPDATA/Temp/darkraise-modder.log"

winpath() { cygpath -w "$1" 2>/dev/null || printf '%s' "$1"; }

# taskkill /F is unusable from Git Bash (MSYS rewrites /F into a path); PowerShell is the reliable route.
kill_pid() { pwsh -NoProfile -Command "Stop-Process -Id $1 -Force -ErrorAction SilentlyContinue"; }
pid_alive() { pwsh -NoProfile -Command "if (Get-Process -Id $1 -ErrorAction SilentlyContinue) { exit 0 } else { exit 1 }"; }

# Kill every process created after $2 (a `date +%s` stamp) whose command line names the repo and
# whose image matches $1 (a PowerShell -match pattern). Only reaches processes our own run spawned.
kill_spawned_since() {
  pwsh -NoProfile -Command "
    \$since = [DateTimeOffset]::FromUnixTimeSeconds($2).LocalDateTime
    Get-CimInstance Win32_Process |
      Where-Object { \$_.Name -match '$1' -and \$_.CommandLine -like '*darkraise*' -and \$_.CreationDate -gt \$since } |
      ForEach-Object { Write-Host \"killing leftover \$(\$_.Name) \$(\$_.ProcessId)\"; Stop-Process -Id \$_.ProcessId -Force -ErrorAction SilentlyContinue }"
}

build_server_shutdown() { dotnet build-server shutdown >/dev/null 2>&1 || true; }

# The test suites tools/test.sh drives. Sets SUITE_ASM (assembly, project and executable name), SUITE_TFM,
# SUITE_CONFIG (the default configuration) and SUITE_MODE: "whole" is one process, "sharded" one process per
# namespace. Returns 1 for a name that is not a suite.
suite_info() {
  case "$1" in
    core) SUITE_ASM=Darkraise.Tests; SUITE_TFM=net10.0; SUITE_CONFIG=Debug; SUITE_MODE=whole ;;
    win32ui) SUITE_ASM=Darkraise.Win32UI.Tests; SUITE_TFM=net10.0-windows; SUITE_CONFIG=Debug; SUITE_MODE=whole ;;
    imaging) SUITE_ASM=Darkraise.Imaging.Tests; SUITE_TFM=net10.0; SUITE_CONFIG=Release; SUITE_MODE=sharded ;;
    editor) SUITE_ASM=Darkraise.Imaging.Editor.Tests; SUITE_TFM=net10.0-windows; SUITE_CONFIG=Release; SUITE_MODE=sharded ;;
    *) return 1 ;;
  esac
}
