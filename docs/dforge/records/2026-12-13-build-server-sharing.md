# Build-server sharing and script gate timings

**Plan:** `docs/dforge/plans/2026-12-13-verification-speed.md`, Task 1 (amended by A5; focused timing with `-m:2` per A2).
**Measured** 2026-12-13 on the dev host (20 cores, 18 GB RAM, .NET SDK 10.0.404) at `0d8569d6a`, in two scratch linked
worktrees under `/var/tmp`. Wall seconds come from bash's `time` (`TIMEFORMAT=%R`): `/usr/bin/time` is not installed.
Each lane ran `timeout 900 systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- dotnet build
tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -m:2 -v q -nologo <flags>` after adding
`internal const int BuildProbe<k> = <k>;` to `src/Darkraise/Helpers/BuildProbe.cs`, reverted after each round. One
untimed `--disable-build-servers` build per lane came first (97.5 s and 93.5 s).

## Concurrent lanes

| Mode | Round | Lane 1 | Lane 2 | Exit codes | Errors |
|---|---|---|---|---|---|
| A `--disable-build-servers` | 1 | 105.6 s | 103.8 s | 0, 0 | none |
| A | 2 | 104.8 s | 105.7 s | 0, 0 | none |
| A | 3 | 104.3 s | 100.9 s | 0, 0 | none |
| B `-nodeReuse:false` | 1 | 100.5 s | 103.2 s | 0, 0 | none |
| B | 2 | 35.5 s | 35.5 s | 0, 0 | none |
| B | 3 | 34.3 s | 34.3 s | 0, 0 | none |

Mode B started one compiler server in round 1, PID 255753 (the apphost `sdk/10.0.404/Roslyn/bincore/VBCSCompiler`,
3.8 GB resident), held by `run-p255462-i334857408.scope`, the scope of a round-1 lane build; it stayed in that scope
after the build ended, and both lanes of rounds 2 and 3 used it. No other compiler server ran during the rounds.

Median lane time: mode A 104.5 s, mode B 35.5 s, a saving of 66%. Round 1 of mode B includes the server's start;
the median over rounds is the same (A 105.6 s, B 35.5 s, by the slower lane per round).

**Killed scope.** With the server idle in its round-1 scope, a mode B build started in lane 1 under a new scope; 15 s
in, `systemctl stop run-p255462-i334857408.scope` ended the server (confirmed gone). The build finished in 60.1 s with
exit code 0 and no errors: its compile task started a new server (PID 264768) inside the building lane's own scope,
`run-p263828-i334847320.scope`. That server was killed by PID afterwards; no compiler server this task started is
left, and no `dotnet build-server shutdown` ran.

A shared server holds its memory in the scope of the build that started it, so it counts against that lane's 6 GB
cap, not against the lanes that use it later.

## Focused build before

Mode A, lane 1 alone, five rounds of the reference-assembly edit, then `Darkraise.Tests` and `Darkraise.Core.Tests`
built with `-c Debug -m:2 -v q -nologo --disable-build-servers` (the flags `tools/test.sh` passes in a linked
worktree), summed: 85.8 s, 88.9 s, 91.6 s, 92.9 s, 94.7 s. The core-tests build takes about 1.5 s because the first
build already compiled it.

focused build before: 91.6s

## Script gates

Run on `feat/framework-verification-speed` at `0d8569d6a` with `GATES_BASE` unset; every gate passed.

gate 1: 0.03s
gate 2: 0.03s
gate 3: 0.16s
gate 11: 2.48s
gate 12: 0.48s
gate 14: 2.1s

## Verdict

Mode B had no failure, the killed-scope build recovered by starting a new server, and the median saving is 66%.

verdict: share
