# Shared helpers for the tools/ scripts. Source, do not execute.
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RUN_DIR="$ROOT/.superpowers/run"
mkdir -p "$RUN_DIR"
CORE_TESTS_PROJ="$ROOT/tests/Darkraise.Tests/Darkraise.Tests.csproj"
WIN32UI_TESTS_PROJ="$ROOT/tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj"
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
