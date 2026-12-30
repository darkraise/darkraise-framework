# Verification: Remote part 11: speed against OpenSSH, a sample app, and a public API that stays

**Plan:** docs/dforge/work/2026-12-26-1046-remote-stable/plan.md · **Branch:** feat/remote-stable · **Head:** 08caab6 · **Date:** 2026-12-27
**Took:** 17 hours · 19 sessions · the longest waits were for the PC's build queue, which other sessions share, and for GitHub's runs

All of it is built. On 43fceb1 the push run is green in its 13 jobs: the native sample did every scenario of `check` and every check of `connect` at the four servers. Two asked items are not "done and checked", and nothing is left to build for either: some checks took longer than your minute (item 6), and a few things need a device or an eye (item 7).

After the first report five Lows were mended on your word, and one Medium that the judge found beside them: a2a454d80 and 08caab6e5. **They are not pushed, for all five pushes are used, so no run of GitHub has seen them.** They were checked on this Windows PC alone; part 12's first push shows them on Linux and in the native builds. Until then that is open.

## Choices made for the owner

| # | Choice | The question, and why this option | Not taken | What it affected | To change it |
|---|---|---|---|---|---|
| 1 | only dangerous lines stop the connect | Does every line of `ssh_config` that is not applied stop `connect`, as rule 18 and C7 can be read? The resolver stops at those that must not be passed over; stopping at each would refuse whoever has a harmless line such as `GSSAPIAuthentication yes`. Those are named, with file and line, and it goes on | stopping at every one of them | asked 19; rule 18, C7; `samples/Darkraise.Remote.Sample/Connect.cs` | one condition in `Connect.ResolveAsync`, and the test of C7 |

**Approved steps:** 1, the push of this branch: 5 of 5, the last on 43fceb1, never with force. 2, the push of `trial/remote-speed`: 3 of 10. 3, `ci-wait.sh --event push`: in Verify, on pushes 4 and 5. 4, `measure.sh`: 3 of 12. 5, 6 and 7, the benchmark runs: 2 of 4, 3 of 8, 2 of 7. 8, the rest of the suite: 3 of 4, the last is run 52000462644. 9, the Windows suite: 2 of 2, runs 51992173615 and 52000457812.

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 18 | High performance, measured against OpenSSH's own client (R7, R24) | done and checked | `evidence/performance-runs.md`: runs 51983649349, 51983706799 and 51983592469 on c7d2a95c7, five rounds of five passes a side. Ten connects took 0.28 of `ssh`'s time in the wide build and 0.23 in the default one (bar 1.25); 1 GiB over SFTP 0.92 to 0.98 and 0.93 to 0.99 of `sftp`'s (bar 1.11). `rekey-nistp256`, a row without a bar, is slower: 1.15. Since then, the later mends included, nothing in the transport, the channels, SFTP or the ciphers changed but the mark and comments, by `git diff` |
| 19 | A NativeAOT sample app on the public API (R25) | done and checked | push run 52000429465: `remote-sample` and `remote-sample-windows` publish it natively without a warning; 13 scenarios at OpenSSH 10.6 and 8.9, 12 at Dropbear 2026.94 and 2013.60, which have no `keyboard-interactive`, and 5 checks of `connect` at each. `RemoteSampleTests.Project_IsAPlainNativeAotHost` holds it to the public API |
| 20 | A stable, documented public API (R27) | done and checked | `RemoteSurfaceTests` (S1 to S11) and `RemoteDocumentationTests` pass; `git grep DRREMOTE001` finds three guards alone; the README has *Compatibility*. Two questions stay open until the tag 2.0.0, below |
| 40 | Every flow and use case tested, its good way and each failure, against real servers where that can be; the sample as a native program against them; the plan says what stays unproved | not verified | item 7: an old device, a touch of a security key, Pageant's own window, a serial adapter, macOS, and how `vim` looks, which the plan names or `evidence/by-hand.md` has with its steps; owner: "Demo list" below. All else is checked: `work_check.py --phase 18`, every row of `flows.md` and `gaps.md` has its tests; `planted.py`, 40 of 40 faults found; the servers and Ctrl+C at `check` in run 52000429465; `evidence/console_check.sh`, `connect` with keys on a Windows console, 28 of 28 |
| 41 | Performance measured and reported, never a gate on a shared runner; a row that misses gets a phase with an end | done and checked | no row misses its bar, by R7's ratio or without the connect (0.956 to 1.039), so phase 16 made no mend; no push run has a benchmark: `test_bench_job_runs_alone_on_linux` |
| 42 | An auto run in fresh sessions, phase by phase; a phase's check a minute at most; nobody waits more than 30 minutes for CI | gap | item 6: the check took 66, 68, 73, 131 and 77 s in phases 3, 5, 15, 17 and 18 and 65 s once in Verify, beside tool tests or other sessions' builds, or because the core library was built first; the others took 18 to 59 s, and it takes 54 s now. The rest is met: 18 phases, each committed; five pushes; nobody waited for a run for longer than 30 minutes. Closing it: your word, for there is nothing to build |
| 43 | A table of every public type and member that changes, goes or stays though doubtful, each with its reason | done and checked | the plan's table, 46 rows; the difference of `public-api-before.txt` to `public-api.txt` was read against it line by line: rows 1 to 18, 20 and 22 to 28 and nothing else; the Windows half has none |

By the acceptance lines: A1 to A9 hold, A10 does not as it is written (item 6). No limit was raised. D9 is departed from in one point: `test-remote` ran 10.4 minutes in the last push, 16.7 of its 15 at 1.6 times. Every step of that job was slower, the build and the download too, and it took 6.7 and 7.5 minutes in the two pushes before; the next push has to look at it first (item 10).

**Open fault:** `connect` did not end once at Dropbear 2013.60, in push 3. The cause is not known, and it has not come again (item 8).

**Open to you until the tag 2.0.0:**

- The option's name: `AsksAboutChangedKeys`, yours, beside `HashNewHosts` and `FollowLinks`, which are imperative (question 3).
- A listing of the public API with one test. Without it a name that is changed together with its tests turns nothing red before the first patch tag (question 6).

## Gates

| Gate | Command | Result | Time of budget |
|---|---|---|---|
| Scripts 2, 3 and 12 | `bash -c 'git ls-files "src/*.csproj" \| LC_ALL=C sort \| diff - tools/gates/src-projects.txt && python tools/gates/conformance_pending.py && python tools/gates/ratchet_held.py'` | pass | 1 s of 10 s |
| Local check | `tools/remote-check.sh` (`evidence/verify-remote-check.txt`) | pass (6678 tests, 0 fail) | 45 s of 60 s |
| Tables | `python docs/dforge/work/2026-12-26-1046-remote-stable/evidence/work_check.py --phase 18` | pass | 1 s of 10 s |
| Planted faults | `python docs/dforge/work/2026-12-26-1046-remote-stable/evidence/planted.py` (`evidence/verify-planted.txt`: 40 of 40 found) | pass | 107 s of 600 s |
| Start gate | `python tools/gates/start_gate.py` (`evidence/verify-start-gate.txt`: the guides of the data and the imaging programme) | pass, known failures only | 2 s of 10 s |
| Push run | `tools/ci-wait.sh --event push '@{u}'` (`evidence/verify-job-times.txt`; not of the two commits behind it) | pass (run 52000429465 on 43fceb1) | 1032 s of 1800 s |
| Rest of the suite | `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true` (not of the two commits behind it) | pass (run 52000462644 on 43fceb1) | 1686 s of 1800 s |
| Untrusted input, Documentation and Remote review (7, 8, 19) | the review below, from 108f7fd20 | pass | - |
| On CI | gates 5, 15 and 16: the push run; gate 20: the rest of the suite; the Windows suite: run 52000457812 on 43fceb1, red by the 15 tests of part 10's items 5 and 6 and no other | pass, known failures only | - |

Beside the gates: `evidence/console_check.sh`, 28 of 28 (`evidence/verify-console.txt`); with an echo planted at the password its four lines were red. `before_push.sh` on 0e22491a3: 36,790, 101 and 6,262 tests passed, none failed, and the lists too; its part `guards` on a2a454d80: 36,790, 101 and 6,268, none failed. On 08caab6 `Darkraise.Win32UI.Tests` builds without a warning, and its tests of the samples pass.

The first Windows dispatch, 51992173615 on 981466756, was red by `remote-sample` (F701, mended) and by 16 tests of the Windows suite: the 15 of part 10's items 5 and 6, and one time limit of the image engine (item 9), which held in the second dispatch. This branch changes no file of that engine.

## UI

No control, page or view changes, so there is nothing to look at.

**Demo list for the owner** (item 7; the exact steps are in `evidence/by-hand.md`, by its numbers):

- Two minutes: `connect <server>` in Windows Terminal and in `conhost.exe`, open `vim` or `htop`, and make the window larger (4.2, 5.2).
- When a device is at hand: an old device (1), a security key (2), a Mac (6), Pageant's window and a serial adapter (7).

## Review

**Reviewed:** 08caab6 by dforge:judge-opus-xhigh (six, by area) and dforge:judge-opus; 58 confirmed, 2 refuted
**Confirmed and not fixed:** none
**Not confirmed by the review:** none that stays so: what the reviewers could not see run, the sample at the servers and the test of Ctrl+C, push 5 shows

Every finding with its place: `evidence/review.md`. Mended in b102c3f77, 0e22491a3, a2a454d80 and 08caab6e5:

- **F701, High.** The CI job pressed Ctrl+C before `sleep` had the terminal, so `remote-sample` was red now and then. The program that has to end prints the cue itself now. The judge: the mend repairs the work and does not have the check ask less.
- **N1, High,** in a mend: the test of Ctrl+C would have been red where there is no `timeout`, as on macOS, on which a release waits. Not run on macOS.
- **In the module, Medium:** a password on which the server hangs up is a refused attempt now, and one that a silent server never answered is not (F302, N2); a forward that was cut off is told when nobody reconnects any more (F102); `AsksAboutChangedKeys` says which old keys a remembered yes leaves trusted (F103).
- **In the samples, Medium:** a refused stored password is forgotten (F301); after a question that the host hung up on, the next one waits for Enter, so the rest of a password is not shown (F304, N3); the shell is told the terminal's own `TERM` (F305); Windows shows text whatever its code page is (F303).
- **In the tests, Medium:** the scripted server lost a DISCONNECT (F101); F401 to F406 and F502.

- **P1, Medium,** found by the judge of the Lows: a right password that had just taken the place of a refused one was removed from the store when the shell was lost or cancelled.
- **Five Lows, on your word:** F201, the README says now that a stored key holds however the host signs (the module did so before, and a test holds it); F202, `ShellOptions.Command`, and a test holds every member that the README names; F309, an arrow, Delete or F1 adds nothing to a hidden line; F311, Ctrl+C at `forget` says `cancelled`; N5, a stored password that the host has judged is removed when you give up at a later question. Nothing says then whether it was refused or only not enough, so a right one may go too, with the words "may have been refused". The judge: all five are gone and nothing broke.

The tests of F202, F309, F311, N5 and P1 were red before their mends. That of F201 could not be: the words were wrong and not the code.

Refuted: F105 and F601, the same as F201 and F203. Changed tests, none asks less, by two judges. Not checked by them: a macOS terminal, and the cause of item 8. A judge also ruled on the items of `deferred.md`; by its word the Windows console was driven here and not left to you.

**Low, listed and not fixed:**

- The module: F104 `SshForward.cs:418`, an old reason comes back when a start is given up · F106 `KnownHostsFile.cs:260`, a path unescaped in three messages · N4 `SshForward.cs:333`, disposing a reconnecting connection tells each forward's end twice
- Its documents: F203 `Remote/CLAUDE.md:3`, does not name `INTERNALS.md` · F204 `INTERNALS.md:46`, a constructor is public now · F205 `SftpClient.Trees.cs:156`, `SftpReplaceException` is not named · F206 `README.md:681`, a proxy route's stream may be asynchronous only · F207 `README.md:6`, promises macOS, where nothing ran · F501 `README.md:1858`, what the reference's time holds in two rows · F503 `README.md:1839`, the server as the limit was not measured, and the CPU cost is left out
- The samples: F306 `Questions.cs:87`, a server can write a line that looks like the program's own · F307 `README.md:167` · F308 `Connect.cs:278`, doubled backslashes in a path · F310 `Connect.cs:324`, a failure to read the input is swallowed · F312 `RememberedPassword.cs:138`, the password stays in memory while the shell is open · F313 `Connect.cs:214`, a jump host with the target's address and port · P2 `RememberedPassword.cs`, `KeepAsync`: when the new password cannot be written and the shell ends well, the refused one stays in the store and goes out once more
- Tests, benchmarks, CI: F407 to F413 in the tests of the samples · F504 `tests/Darkraise.Benchmarks/README.md:505` · F505 `openssh_bench.py:461` · F506 `RemoteRowsRunTests.cs:57` · F507 `RemoteRowServer.cs:25` · F602 `docs/guides/projects.md:35` · F603 `portable-tests.yml:1651` · F604 `test_remote_sample.py:3` · F605 `tools/remote/sample.py:226`, two checks of the terminal's mode cannot go red by the sample itself · F606, A10 (item 6) · N6 `test_bench_report.py:269` · N7 `portable-tests.yml:626`, the comment has the old split

## Not in scope, noticed

- The unmarking changed the sources of every Remote fuzz target, so it voids their lines in the fuzz ledger. Part 12's branch runs them anew, with gates 4, 6 and 13.
- Items 1 to 5 and 8 to 10 of `deferred.md` are for later and affect nothing here.

## Next

1. **Recommended:** Accept the checks that took longer than a minute (item 6) — nothing can be built for it, and it keeps this plan open · `Continue docs/dforge/work/2026-12-26-1046-remote-stable/plan.md: item 6 is accepted, close the plan`
2. Look at `vim` over `connect` on a Windows console, or accept item 7 as not verified — no program can judge how it looks · `Continue docs/dforge/work/2026-12-26-1046-remote-stable/plan.md: item 7`
3. Go on with part 12 — its first push shows the two last commits on Linux, and it runs the fuzz targets anew · `Plan docs/dforge/work/2026-12-22-0433-remote-module/design.md part 12 with dforge:planning.`
