# Verification: Remote part 7: Telnet and raw TCP terminals

**Plan:** docs/dforge/work/2026-12-23-1930-remote-telnet/plan.md · **Branch:** feat/remote-telnet · **Head:** 3297cedf4, pushed; what the push run showed was added here afterwards, on feat/remote-sftp · **Date:** 2026-12-24

The asked item is built and proved on this Windows PC and, by a push run whose 23 jobs are all green, on Linux, under the JIT and natively on both. Nothing of
it has run on macOS, and none of it has spoken to a real Telnet server. The branch does not pass the merge gates yet: gate 4 waits for fuzz campaigns, gates 6
and 13 for their dispatches, and gate 14 is red for a reason on `master` that this branch does not touch.

## Choices made for the owner

- The owner did not read this plan or its contract before they were built (the plan's `Approved` line says on what instruction it went ahead).
- **Open for the owner** (plan, D4 and D5): Telnet and raw TCP need no opt-in beyond choosing the type, and CI runs no real Telnet server.
- **Open for the owner:** a server that asks for a variable by a name the application did not give gets that name back only when it is made of letters, digits
  and underscores. RFC 1572 wants an answer for every name; this departs from it, because a name with a carriage return in it could make a shell run a command.
- Four jobs of the push run get 15 minutes instead of 12, and `aot-framework` 25 instead of 20 (W-1 and W-2 under Review). The split of `aot-framework`, which
  is what gate 5's budget of 900 s needs, stays with the SFTP part.

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 12 | Telnet and raw TCP (R18) | done and checked on win-x64 and linux-x64 | A1 to A5 |

| Acceptance | Result | Evidence |
|---|---|---|
| A1 every rule has a test | holds on this PC | for each of the 28 rules a test was found by its name; the bodies were not all read against the rules again. Release, the tests of the module: 2,799, of which 2,781 passed, 18 skipped (14 want a server, 3 want Unix, 1 is the client audit's) and 0 failed, in three runs under the JIT and in one native run each of the default build and of `x86-64-v3`. 376 of them are Telnet's. The native runs are of the module and its tests alone: the whole of `darkraise-core-tests` did not publish within ten minutes here. The push run did that on Linux: 9,542 tests, 9,489 passed, 53 skipped and 0 failed, the same under the JIT and natively, and no test of Telnet's is among the skipped |
| A2 the ten transcripts | holds | `TelnetTranscriptTests`: each with the client's offers and without them, whole and with every byte by itself. Three are as seen on public servers, seven are written from sources and documents |
| A3 the contract of a terminal channel | holds | `TerminalChannelRulesTests` runs over both terminals |
| A4 the fuzz target | registered and replayed; the campaign has not run | `remote-telnet-stream`, 22 seeds, 22 corpus files. The dearest input took 133,632 bytes of buffers and 98,824 of heap, 32,768 at once; the budgets are 655,360, 1,572,864 and 65,536 |
| A5 guards, surface rules, gates 7 and 19 | holds | the 56 tests of `Darkraise.Tests.Remote` pass at the head; the gates are below |

Of the xUnit tests that the change can reach, 36,768 of 36,768 passed in `Darkraise.Tests`, and in `Darkraise.Acceptance.Tests` 451 of 454, with three skipped.
Both ran before the last two commits, which change documents and a workflow alone. After those, the tests that read the documents ran again: 23 of
`RemoteReadmeTests` and `TelnetSampleTests`, the 56 above and 35 acceptance tests of the module, none failed.

## Gates

Script gates were run on this PC at bf29203ee with `GATES_BASE=origin/master` (`94977d8fe`, which is also `master`).

| Gate | Command | Result | Time |
|---|---|---|---|
| 1 Branch contains master | `git merge-base --is-ancestor master HEAD` | pass | 0.1 s |
| 2 No new project | `git ls-files 'src/*.csproj' \| LC_ALL=C sort \| diff --strip-trailing-cr - tools/gates/src-projects.txt` | pass | 0.1 s |
| 3 Conformance pending | `python tools/gates/conformance_pending.py` | pass, no format touched | 0.2 s |
| 4 Fuzz floor | `nightly.yml` | **open**: no campaign has run for `remote-telnet-stream`, nor for the eight older targets, which `RemoteLimits.cs` voids in any case. They run once, on the programme's last branch | - |
| 5 Push run green | `tools/ci-wait.sh --event push` | pass on the first attempt (run 51388840639 at 3297cedf4): 23 jobs green, none run again; the two runs of every data leg have equal counts | no job but `serving-memory` took more than 843 s; the whole run took three hours, most of it waiting for runners |
| 6 Full corpus | `nightly.yml` | **open**: it applies because of the fuzz stores and the workflow; not dispatched | - |
| 7 Untrusted input | four readers | pass; paths under `src/Darkraise/Remote`. Sizes before the allocation: `Telnet/TelnetSession.cs:391-398` (`MaxSubnegotiationLength`); fixed ones at `Telnet/TerminalPump.cs:24,27` and `Telnet/TerminalReceiveBuffer.cs:26,30`. Count: `Telnet/TerminalPump.cs:606-618` (`MaxPendingReplies`), looked at after each read, so the answers to one read of 16 KiB lie over it at most. Tokens: `Connections/ConnectionRouteOpener.cs:21,22,45`, `Telnet/TerminalPump.cs:133,178,240`, `Telnet/TerminalReceiveBuffer.cs:72,300`. Deadlines: `Telnet/TerminalDialer.cs:128` for the connect, `:168-171` for a dead link (TCP's keep-alive), `Telnet/TerminalPump.cs:468,475,484,508` at the end. One reading: the receive and the send loop have no token, look at the session's end in each round (`Telnet/TerminalPump.cs:329,351,367,398`) and end with the stream | - |
| 8 Documentation | a reader | pass: CS1591 is an error in the folder; the README's section *Telnet and raw TCP* with two samples that equal their test bodies | - |
| 11 Start gate | `python tools/gates/start_gate.py` | pass, no spec to judge | 1.9 s |
| 12 Ratchet held | `python tools/gates/ratchet_held.py` | pass | 0.5 s |
| 13 Scene budgets | dispatch `scenes=true` | **open**: not dispatched; the push run's scenes job is green | - |
| 14 Last sweep green | `python tools/gates/sweep_green.py` | **fail** (at base: yes): nightly 51017440678 of `master` failed in its osx-arm64 leg and in the `pnm-decode` fuzz campaign | 2.4 s |
| 15 Core suite | the push run | pass: 92,047 tests in the four shards, 87,772 passed, 4,275 skipped, 0 failed; `darkraise-core-tests` as in A1 | longest shard 725 s |
| 16 Tool tests | the push run | pass: 1,756 tests in 109 files, 0 failed | 586 s |
| 19 Remote review | four readers | pass. No kernel is touched, no secret is compared, and no path completes a key exchange; the line at each connect says that the session is not encrypted (`Telnet/TerminalLog.cs:21`). Cleared: `Telnet/TerminalPump.cs:382,416,448,511-513,610`, `Telnet/TerminalReceiveBuffer.cs:370`. No public member carries a password, and the values of `Environment` are never shown. No text of the server is in a message or a log line; the application's own is escaped (`Telnet/TerminalDialer.cs:113`, `Telnet/TelnetTerminalOptions.cs:209,258`), and an exception shows by its code or type (`Telnet/TerminalLog.cs:86`) | - |

Of gate 16, on this PC and with the workflow as it is at the head: the tool tests that read `portable-tests.yml` pass but for those that want Linux's programs.
`test_workflows.FrameworkTestsStepsTests` was left out, because it starts a real `dotnet`.

## Review

Three readers (protocol, concurrency, security) read the part before it was wired in: 12 findings, 2 Medium and 10 Low. Eleven are carried out. CONC-3, two locks
for each key, was refused: a lock costs 16 ns, and a key with its echo over loopback 61 to 63 µs. The readers planted 54 faults, and tests find every one of them.
The builder had planted about 80 before; two of those change nothing a caller can see, and three (55, 73 and 74: a failure that is left unobserved, a race of a
token) are found when their tests run alone, but not in every run of the whole suite.

A fourth reader read the part as it was wired in: 5 findings, all of them real and carried out.

- W-1, High, and W-2, Medium: jobs of the push run stood close to their limits before this part. In run 51318157353 `data-aot (sqlserver-2025)` took 713 s of 720,
  `tools` 657, `data-jit (sqlserver-2025)` 655, `data-selection` 652, and `aot-framework` 1,082 s of 1,200. The limits are raised (`fcbf17fe8`).
- W-3, Medium, W-4 and W-5, Low: the README named a serial port as a terminal of the module, which has none, and left out one log line; `CLAUDE.md` did not say
  where the samples of Telnet and raw TCP stand.

**Not shown:**

- macOS and arm64: nothing of this part has run there. The reset under a write, the urgent byte and the keep-alive values are the system's doing and were seen on
  Windows and Linux only.
- No whole session with a real telnetd: a prototype of the rules negotiated with three public servers as far as their login prompts, the terminals themselves
  have met only the scripted server.
- What is written between the far end's orderly close and its discovery, a second at most, is accepted and dropped without a word.
- Memory for answers that wait is bounded by their number and not by their bytes: with 32,000 bytes of variables, one read of 16 KiB made 87 MB of answers. The
  documentation of `Environment` says that every waiting answer holds a copy.

## Not in scope, noticed

- `aot-framework` was over gate 5's 900 s before this part (1,082 s) and took 843 s in this part's run: its time depends on the runner. The SFTP part splits it.
- `master`'s nightly is red (gate 14). No branch passes the merge gates until a nightly succeeds, on `master` or dispatched on the branch at its head.
