# Remote part 7: Telnet and raw TCP terminals

**Asked:** 12. Telnet and raw TCP (R18)
**Design:** docs/dforge/work/2026-12-22-0433-remote-module/design.md · part 7 of 12
**Approved:** 2026-12-22, by the owner's instruction of that day to implement the whole programme with workflows. The owner did not read this plan
or its contract before it was built.
**Branch:** feat/remote-telnet, cut from `feat/remote-ssh` at `fc5234b4a`
**Closed:** -

## What binds the builders

`contract.md` in this folder: every public signature, the internal seams and the numbered rules, each of which is a test, and the table of work packages. The
contracts of parts 3 and 4 (`docs/dforge/work/2026-12-23-0110-remote-ssh/contract-*.md`) hold for it too.

## Design decisions

- D1: Both terminals share one pump with a receive loop. It reads whether or not the application does, so that a lost link and a change of the echo show at
  once.
- D2: Whether a session ended in order is decided in one place, and an end of the stream behind a failed write counts as a loss.
- D3: Keep-alive is TCP's own and on by default; Telnet's NOP confuses some consoles and is there for the application that wants it.
- D4: Telnet and raw TCP need no opt-in beyond choosing the type; that nothing is encrypted stands in the documentation, the README and a log line. **For the
  owner.**
- D5: CI runs no real Telnet server: ten transcripts stand in, three of them as seen on public servers, the others written from sources and documents. **For the
  owner.**
- Rules: `CLAUDE.md`, `docs/dforge/gates.md`, `src/Darkraise/Remote/README.md`; on the dev host one compiler at a time, in a queue (owner, 2026-12-22 and
  2026-12-23).

## Phases

### Phase 1: The session, the pump and both terminals
Three packages, written without a compiler, finished by one reader, compiled and proved by one builder.

### Phase 2: The wiring
The fuzz target `remote-telnet-stream`, the guards' lists, the README with both samples, `CLAUDE.md`.

### Phase 3: Review
Three readers (protocol, concurrency, security) with planted faults, then one fixer.

## Acceptance

- A1 (asked 12): every numbered rule of the contract has a test that passes under the JIT and natively.
- A2 (asked 12): the ten transcripts replay, whole and cut at every byte: the session answers each with the bytes the transcript asks for.
- A3 (asked 12): Telnet and raw TCP pass the terminal channel's contract in one set of tests that runs over both; the SSH shell has its own from part 4.
- A4 (asked 12): the fuzz target is registered and replays clean; no input makes the session allocate past its limit.
- A5 (asked 12): guards RG1 to RG8, the surface rules, gates 7 and 19.

## Gates

1, 2, 3, 12 and 14 by script; 7, 8 and 19 by the reviewers; 4 by dispatch, for the new target and, because `RemoteLimits` is a source of every Remote target,
for the eight older ones again; 6 by the sweep, for the fuzz stores stand under `tests/assets/verification`; 13 by its own dispatch; 5, 15 and 16 by the push
run.

## Log

- 2026-12-23, phase 1: the three packages were compiled, repaired and proved in a scratch copy of the module, with about 80 planted faults. `MaxSubnegotiationLength` was missing from `RemoteLimits`, and an
  ended session now answers every call with the one failure it stored.
- 2026-12-23, phase 3, before the wiring: three readers (protocol, concurrency, security) made 12 findings, two of them medium. Eleven are carried out. The one about two locks for each key was refused: a lock costs 16 ns,
  and a key with its echo over loopback takes over 60 microseconds. All 54 faults the readers planted are found by a test.
- The two medium ones: a write that waited while the far end closed in order was told of a lost connection, and a server could have a variable's name, a carriage return in it, sent back to a shell. A name now comes back
  only when it is made of letters, digits and underscores.
- 2026-12-23, phase 2: wired in (6fdf7865e): the fuzz target and its store, the guards' lists, the README with both samples; `CLAUDE.md` and the programme's design follow.
- 2026-12-23, phase 2, on this Windows PC in Release: 2,781 tests of the module pass and 18 are skipped (no server announced, or Unix only), in three runs under the JIT, natively and natively with x86-64-v3; 376 of the 2,799
  are Telnet's. The two native runs are of the module and its tests alone, because the whole host did not publish within ten minutes here. Of the xUnit tests the change can reach, all 36,768 pass, and 451 of 454
  acceptance tests, with three skipped.
- 2026-12-23, phase 2, the fuzz target's budgets: its dearest input took 133,632 bytes of buffers and 98,824 of heap, 32,768 at once; the budgets are 655,360, 1,572,864 and 65,536.
- 2026-12-23: `darkraise-core-tests` has 10,609 tests, 9,541 without Timing, Webview and RemoteServer. Its floor in CI stays 8,150.
- 2026-12-23, phase 3, after the wiring: a fourth reader made five findings, all real. Two sentences of the README and one of `CLAUDE.md` are corrected, and five jobs of the push run, which the last run had taken to 90 per
  cent of their limits and beyond, have more time (fcbf17fe8, bf29203ee). `verify.md` has what was run.
- Not proved yet: nothing has run on Linux or macOS. A reset under a write, the urgent byte, the keep-alive values and the native host as a whole wait for the push run, and gate 4 for its dispatch.
- 2026-12-24: the push run 51388840639 at 3297cedf4 is green, 23 of 23 jobs on the first attempt, so the sentence above is settled for Linux and for the native host as a whole; macOS and gate 4 wait
  for their dispatches.
