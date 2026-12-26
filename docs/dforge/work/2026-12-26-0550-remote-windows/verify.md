# Verification: Remote part 10: the Windows half — serial ports, Pageant and the Windows agent, stored secrets

**Plan:** docs/dforge/work/2026-12-26-0550-remote-windows/plan.md · **Branch:** feat/remote-windows · **Head:** a025987 · **Date:** 2026-12-26
**Took:** 12.5 hours · 12 sessions · the longest wait was for GitHub's runners (65 minutes for push 4, whose jobs never began)

The Windows half is built, and on a025987 it is green on this PC and in both Windows jobs of push 5: a real Pageant, Windows' own agent, the runner's port COM2 and all tests of the Credential Manager, none skipped. **The nine Linux jobs have not seen this head**: they got no runner in 30 minutes, and the owner's rule cancelled the run (item 7). They were all green in push 2 (run 51922391618 on 3cd15b2f7), and since then no statement of the module's own code has changed, only its documents and tests.

## Choices made for the owner

None: the plan's Log has no `Owner choice` line.

**Approved steps:** 1, the push: 5 of 5, on edd63437a, 3cd15b2f7, 2fd552fb1, 9660c5a1e and a02598756, never with force. 2, `ci-wait.sh --event push`: in Verify once, on push 5's run, which it cancelled at 30.2 minutes. 3, `windows=true`: 2 of 2, on 3cd15b2f7 and 9660c5a1e. 4, the rest of the suite: 1 of 2, run 51936460258 on a02598756.

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 15 | Serial ports, Windows half (R21) | done and checked | `SerialTerminal` and what stands under it; on this PC `tools/remote-check.sh`: 5,940 and 381 passed, 0 failed; run 51936452950 on a025987: 405 passed under the JIT and 399 natively, and `RunnerPortTests` opened the runner's COM2, was refused a second open and read the settings back; the good open call by call: gap N1. No real adapter was tried, which the plan accepts (item 1) |
| 16 | Pageant, Windows half (R22) | done and checked | the same run: 10 cases with Pageant 0.85, by its pipe and by its window alone, at an open question and through its `ssh_config` file, and 3 with Windows' agent on and off, all passed; F18 to F30 found |
| 17 | Secret storage (R23) | done and checked | the same run: 24 cases of `CredentialManagerTests` and `RunnerCredentialTests` passed; the sample login: `SecretStoreSampleTests`, on this PC and on the runner, with V33 (no host gets another's password) and V34 (a refused one is sent once in three reconnects). Verify mended the store and the sample, see "Review". What the sample cannot see of a refusal is in the README |
| 30 | Every flow and use case tested, its good way and each failure, on real Windows where that can be; what needs a missing device against a stand-in, and the plan says what stays unproved | done and checked | `work_check.py --phase 12`: 145 flows and 38 gaps have their tests; `planted.py`: 46 of 46 faults found; ten more clauses broken, ten found (`evidence/verify_clauses.py`); the runner step of push 5: 37 and 2 passed, none skipped. Unproved: items 1 and 3, and the plan's list |
| 31 | An auto run in fresh sessions, phase by phase; a phase's check a minute at most; nobody waits more than 30 minutes for CI | done and checked | twelve phases, each committed. By the Log their checks took 6 to 59 s, but phase 12's, which took 75 and 99 s beside builds of other sessions; the same check took 53, 54 and 55 s in Verify. No run was waited for longer than 30.2 minutes |
| 32 | "no time limit of a step or job is raised anywhere: what does not fit is made faster or split" | done and checked | `work_check.py` compares every limit with `evidence/bases.txt`: none is higher. New are only limits of the new job, two of them from Verify, 5 minutes for each step of the runner tests, which had just the job's 15 |

By the acceptance lines: A1, A2, A4, A5, A6 and A8 hold. A3 holds, both legs in push 5. A7 holds but for the known reds of items 5 and 6. A9 holds but for two points: the check of phase 12 above, and the times of the Linux jobs, which are push 2's, for no later run was whole: there `framework-aot (others)`, no job of this part, comes to 14.9 of 15 minutes at 1.6 times and its publish step to 10.7 of 8 (item 8). The two Windows jobs come to 4.9 and 6.3 of 15.

**What did not run on this PC** (A6), all green in run 51936452950: the 17 tests of `CredentialManagerTests` and `RunnerCredentialTests.What_the_store_keeps_outlives_the_logon_and_stays_on_this_computer`, by name in `evidence/verify-tables.txt`. No test wrote to this PC's Credential Manager: the variable was never set here.

**The port of the runner:** COM2, with an elevated user. Nobody knows what is behind it, so nothing was sent.

## Gates

| Gate | Command | Result | Time of budget |
|---|---|---|---|
| Scripts 2, 3 and 12 | `bash -c 'git ls-files "src/*.csproj" \| LC_ALL=C sort \| diff - tools/gates/src-projects.txt && python tools/gates/conformance_pending.py && python tools/gates/ratchet_held.py'` | pass | 1 s of 10 s |
| Local check | `tools/remote-check.sh` (`evidence/verify-remote-check.txt`; before the review 53 s) | pass (6321 tests, 0 fail) | 55 s of 60 s |
| Tables | `python docs/dforge/work/2026-12-26-0550-remote-windows/evidence/work_check.py --phase 12` (`evidence/verify-tables.txt`) | pass | 1 s of 10 s |
| Planted faults | `python docs/dforge/work/2026-12-26-0550-remote-windows/evidence/planted.py` (whole on e334e7daf, `evidence/verify-planted.txt`; F31 to F42, which the later commits can reach, again on a025987, 42 s, `evidence/verify-planted-2.txt`) | pass | 190 s of 600 s |
| Start gate | `python tools/gates/start_gate.py` (`evidence/verify-start-gate.txt`, `evidence/verify-start-gate-base.txt`: the same two guides, which this branch does not touch) | fail (also at base: yes) | 2 s of 10 s |
| Push run | `tools/ci-wait.sh --event push '@{u}'` (run 51936452950: both Windows jobs green, the nine Linux jobs waited 30.2 minutes for a runner and none began) | not run: cancelled in GitHub's queue, item 7 | 1812 s of 1800 s |
| Rest of the suite | `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true` (run 51936460258 on a025987, still queued after 33 minutes) | on CI, until its run is read | - of 1800 s |
| Untrusted input, Documentation and Remote review (7, 8, 19) | the review below, from b126880bf | pass | - |
| On CI | gates 5, 15 and 16 by the push run, gate 20 by the rest of the suite; the Windows suite: run 51929442124 on 9660c5a1e, 15 red by name, those of items 5 and 6 and no other | not run: gates 5, 15 and 16 wait for item 7, gate 20 for run 51936460258 | - |

Beside the gates: `before_push.sh` on 67c84cb9c, both real projects built (`evidence/verify-before-push.txt`): Win32UI 387 passed, 41 skipped and the known red of item 5; core's guards 136 of 136. After it only a comment changed. The tool tests `test_remote_ci_scope`, `test_guides` and `test_remote_check`: 48 passed.

The dispatch 51929442124 ended as cancelled at 18:15, with its Linux jobs unread; no command of this run cancelled it. Its job `windows` had ended before.

## UI

No control, page or view changes, so there is nothing to look at.

**Demo list for the owner:** only when you have the devices, and nothing waits for it.

- Item 1, a real serial adapter, ten minutes: tie TX to RX, set `DARKRAISE_SERIAL_PORT=COM<n>` and `DARKRAISE_SERIAL_LOOP=1`, run `tools/remote-check.sh --windows SerialHardwareTests`, and pull the adapter out and put it back when it says so. At a device that you cannot loop leave the second variable away.
- Item 3, what only a person can look at: gpg-agent's window, the button "no" of Pageant's question, a security key in Windows' agent, an elevated program beside a Pageant that is not, an entry edited in the Control Panel.

## Review

**Reviewed:** a025987 by dforge:judge-opus-xhigh (five, by area) and dforge:judge-opus; 27 confirmed, 3 refuted
**Confirmed and not fixed:** none
**Not confirmed by the review:** asked 17 and 30, for the vault tests of phase 10 had been seen nowhere: push 5 shows them all green. Asked 31, for the time of the last push: its run was cut off at 30.2 minutes

Mended, e334e7daf, 67c84cb9c and a025987; the ids are those of `evidence/verify-findings.md`:

- **S-F1, Medium.** The README's sample login sent a refused stored password again at each reconnect when the server asked no second question and a key let the user in. It now reads the refusal in the connection's `Info`. What it cannot see, a login that fails or a jump host, the README says.
- **S-F2, Medium.** A jump host's password that was right at the third question was thrown away at the first reconnect. It is held now, and still never offered.
- **C-F1 and C-F2, Medium.** Where Pageant is the only method, an open question at its window ends an `SshReconnectingConnection`; and each request whose caller has left counts as such a question. Both follow from rule 20, so the README says them and the code is as it was.
- **E-F1, Medium.** A Pageant that outlives the test program held its CI step until the job's end, without logs. Each of the two steps has 5 minutes now.
- **D-F1, Medium.** The check of a real adapter took a console that echoes for a loop and would have sent it 20,000 bytes. A person has to say now that TX is tied to RX.
- **Found by the first run of the vault tests, not by the review:** Windows takes a secret's name with `:target=` in it and does not list it. The store refuses it now, as it did in an application's name. The other red test there had tried what Windows refuses, a server's password under an application; it asks the vault now. The judge: neither asks less.
- S-F4 and S-F5, Low, went with these, and so did four Lows of the mends themselves.

Tests that changed: F45 names a new test, because the old one no longer reaches the clause; the judge says that it asks no less. Refuted: E-F2 and E-F7, the same as A-F1 and S-F5, and E-F8. Not checked by the reviewers: real drivers, gpg-agent's window, an elevated program beside Pageant.

**Low, listed and not fixed:** paths without a folder are in `tests/Darkraise.Win32UI.Tests/Remote`

- S-F3 `tests/Darkraise.Core.Tests/Remote/SecretStoreSampleTests.cs:43`: a removal that fails also costs the keeping of the new password. The order stays on purpose: a write that fails leaves nothing refused behind
- A-F1 `src/Darkraise.Win32UI/Remote/SerialTerminal.cs:127`: no test would see a wrong registry path of the list of ports; it was right on the runner
- A-F2 `src/Darkraise.Win32UI/Platform/Windows/Remote/SerialCalls.cs:9`: its comment says "no logic", but an error of 0 becomes 31
- A-F3 `SerialTerminalLogTests.cs:62`: that the closing line comes after `Completion` is held for a loss and not for a disposal
- C-F3 `tests/Darkraise.Core.Tests/Remote/Ssh/Agent/SshAgentConnectorTests.cs:200`: the 250 ms for an agent that is off are read from a text, not measured
- C-F4 `PageantConnectorTests.cs:698`: may be red without a fault, rarely, on a busy PC
- E-F3 `tools/remote-check.sh:112`: tests with a colon in a case are missing among the names that it prints as not run
- E-F4 `.github/workflows/portable-tests.yml`, step `Windows half (win-x64)`: its floor is 250 tests of 416
- E-F5 `tools/tests/test_remote_ci_scope.py:350`: the test of the pinned hash looks at the order of two words
- E-F6 `src/Darkraise.Win32UI/README.md:251`: says that a read that hangs hides a loss; the probe still finds it
- D-F2 `SerialTerminalScheduleTests.cs:135`: a fault of its reader shows as a hang of 10 s, without its exception
- D-F3 `SerialTerminalEndTests.cs:391`: passes on a time-out too
- D-F4 `SerialTerminalReadTests.cs:140`: does not hold that reading goes on at 512 KiB
- D-F5 `SerialTerminalWriteTests.cs:100`, `SerialTerminalBreakTests.cs:145`, `SerialTerminalEndTests.cs:61`: bare waits of 20 ms
- D-F6 `SerialTerminalReadTests.cs:304`: a comment stands over the wrong helper

## Not in scope, noticed

- Items 5 and 6: 15 tests of the Windows suite are red, the same 15 in both dispatches, in files that this part does not change. The imaging branch mends most of them.
- Item 8: `framework-aot (others)` has little room left in its limits.
- `LimitedProgramTests.A_program_that_hangs_is_ended_by_its_limit` was red in 2 of 3 checks of phase 9, and one schedule of `SerialTerminalScheduleTests` (seed 1129) hung once. Neither cause is known, and neither came back. When one is red again, read its message before a second run.
- The trial branch `trial/remote-windows` (988b6337a) is yours to delete.

## Next

1. **Recommended:** Run push 5 again when GitHub's queue is short — its nine Linux jobs are all that this head has not passed (item 7) · `gh run rerun 51936452950`
2. Read the rest of the suite once it has ended — gate 20 stands open until then · `gh run view 51936460258`
3. Plan part 11, performance, the sample app and the stable API — the programme's next part, which builds on this branch · `Plan docs/dforge/work/2026-12-22-0433-remote-module/design.md part 11 with dforge:planning.`
