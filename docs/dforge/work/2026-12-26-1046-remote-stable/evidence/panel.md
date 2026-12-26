# The panel on the plan of part 11, 2026-12-26

P = the first reviewer (judge-fable), X = the second (judge-opus-xhigh); neither knew of the other. Shortened, the evidence kept. Written against the plan before its fixes.

- P1 [High] [feasibility] Phase 10, rule 29: one session holds up to five dispatches of up to 45 minutes, and each mend's commit waits for its dispatch: hours of waiting for CI against ask 42, or mends unmeasured — plan "each a commit here only when its dispatch shows the gain"; "Session 9: phase 10"
- P2 [High] [feasibility] Phases 4, 5, 6, 11 each read "about 75 KB", the cap, before they write. Phase 4: the sources it changes are 86 KB, the test files that pin today's question 123 KB, plus the listing of 765 members, 13 gaps, 12 faults — `wc -c` over the files `api-auth.md` section 5 names
- P3 [Medium] [verification] Phase 3: no test runs the changed `run.py` before `measure.sh` measures with it; nobody reads the three runs before session 9; the script must outlive session 2 — "`test_bench_run.py` runs on Linux alone"; "Nobody waits: phase 10 reads them"
- P4 [Medium] [verification] A6, D8, rule 30: the kept numbers are those of `trial/remote-speed`, cut at phase 3; the code after phases 4 to 9, and each mend as committed here, is never measured — `tools/benchmarks/run.py:916` `"commit": report["commit"]`
- P5 [Medium] [feasibility] Phase 3's check `python tools/tool-tests.py test_data_benchmark_rows_acceptance.py` is red on this PC before any change — 20 lines of `2026-12-25-2243-remote-ci-time/evidence/tool-tests-windows-baseline.txt`
- P6 [Medium] [feasibility] Rule 23, D9: the Windows sample's publish and run (7 and 3 minutes) go into `remote-windows`, which part 10 aims at 9 of 15 minutes, 14.4 at 1.6 times; a split could be planned now
- P7 [Medium] [requirements] Ask 43: doubts the readers kept stand in no row, yet "What is not in the table was read and is fine as it is": `RemoteException : IOException`, `DownloadFileAsync` without options, `SftpFileStream.Flush()` throwing, `MaxKeyDerivationRounds`, `WhyNotTried` — `left-over.md` L-15; `api-root.md` "Kept though doubtful"
- P8 [Medium] [feasibility] `rest=true` is approved twice and used in phases 6 and 11; the gate "Rest of the suite" at Verify is a third, and a fifth push needs a fourth
- P9 [Medium] [requirements] D11, A10, ask 42: the one-minute check sees neither the listing nor the guards nor the sample's xUnit tests, so phases 3 to 11 also run `guards` (minutes) before the commit, and A10 does not count it
- P10 [Medium] [design] Rule 3, H6: "never for a key that changed in the middle of a connection" is prose; that refusal has the same type and `Status` as at the connect, so a program that follows the README stores it, under the real endpoint and not the alias — `Ssh/Transport/SshTransportReceiver.cs:359`; `api-auth.md` "never offer to store that key"
- P11 [Low] [requirements] "Left from before" omits part 8's Low findings F11 and F16 (`left-over.md` section 5, "open") and its `deferred.md` 4 (IPv6 forms), whose code rule 10 changes
- P12 [Low] [verification] `flows.md` A1: "ci 4" for the renames of phases 5 and 6; the listing test fills it in phase 4 and proves nothing of them
- P13 [Low] [verification] H8, rule 5: "peer 4, peer 4" only; no check at Dropbear 2013.60, which signs with SHA-1
- P14 [Low] [risk] Rule 18: `connect` reads the user's own `ssh_config` and `known_hosts`; no rule keeps phase 8's tests off this PC's `~/.ssh`
- P15 [Low] [feasibility] Phase 1 lacks "Commit this folder as it was approved"; it merges before it looks for `verify.md`, yet "has changed nothing"; `design.md` is changed and uncommitted
- P16 [Low] [design] Stale words: `flows.md` "known only in phase 9" (10); `work_check.py` "Phase 10 adds the steps of the Windows sample" (9); "Goes, and nothing takes its place: `SshChannelOpenFailure`" against row 9; eleven phases against "Ten phases … or fewer"
- X1 [High] [verification] Phase 8, rules 18, 19: `connect` never runs on a terminal; raw keys, no-echo and mode restore are tested on a fake console alone, and no page says how they are done. A password that echoes would ship green, although a Linux runner can give a pty — no hit for `ReadKey|termios|SetConsoleMode` in the folder
- X2 [High] [requirements] D11 against ask 42: as P9; the Check line and A10 leave it out, so a red listing passes "the check"
- X3 [High] [feasibility] Rule 23, D9, phase 9: as P6; D9 gives no estimate, no split is planned, push 3 is the first trial — part 10 plan D7 "limit 15 minutes, aim 9"; `left-over.md` "in time: one trial"
- X4 [Medium] [design] Phases 3 and 10, rule 30: as P4; phases 4 to 6 change `SshTransportReceiver.cs`, `SshChannel.cs`, `SftpClient.cs`; nothing brings `trial/remote-speed` forward before mends are measured on it
- X5 [Medium] [feasibility] Phases 6 and 7 are too large: phase 6 has 14 table rows over four areas, 27 tests, 8 faults, a push and a dispatch, and its 19 sources hold 114 KB; phase 7 has 28 tests and 7 faults
- X6 [Medium] [requirements] As P7, and part 10's serial types are reviewed only in phase 9 — `2026-12-23-0110-remote-ssh/verify.md:12` "**Open for the owner** … `RemoteException` is an `IOException`"
- X7 [Medium] [risk] Rule 3: `AddAsync` replaces keys of the same type alone; after a compromise the host's old keys of other types stay trusted, and whoever holds one is let in unasked. Neither the rule, N17 nor H6 says or tests this — `KnownHostsFile.cs:133` "in place of the host's other keys of the same type. Its keys of other types stay."
- X8 [Low] [requirements] Two open report findings under ask 20 are in no phase and not in `deferred.md`: README:1134 on `AuthoritySignatures`; `SshTransportReceiver.cs:352` "another host certificate" where none was shown
- X9 [Low] [verification] `work_check.py` `NEW` has no entry for the Windows sample's steps, so their limits are not held; stale phase numbers
- X10 [Low] [design] Decisions 5 and 6: a "no" has no worked path: V1 to V4 still demand tests, A8 has no proof without the listing
- X11 [Low] [feasibility] Phase 10 `Needs: phase 3` is incomplete: it reads push 3's run and edits code that phases 4 to 6 changed
- X12 [Low] [feasibility] Fault F29 is planted in the sample's `Program.cs`, whose `Main` cannot be linked into the test program — draft `Program.cs` `private static async Task<int> Main`

Not checked by either: whether the draft compiles; `gh` and `measure.sh` against GitHub; the bodies of the draft's tests; part 10's code, which is not built.

## The judge (judge-opus)

Confirmed, 22: P1 to P16 (P9 raised to High, P15 to Medium), X1, X5, X7, X10, X11, X12. Refuted as duplicates, 6: X2 (P9), X3 (P6), X4 (P4, whose mend also brings the trial branch forward), X6 (P7, with part 10's serial types), X8 (P11), X9 (the guard turns red by itself; the stale number is P16's). A further round for feasibility: the mends cut the phases anew, and numbers, needs, sessions, pushes and approvals have to agree with the tables and scripts.

What became of them, in the plan of 15 phases:
- P1: no session waits for a dispatch; mends go out as a chain that the next phase reads (rule 29, phases 13 and 14). P3: the first dispatches are read by phase 4 and `measure.sh` goes on where it was killed. P4: rule 30, the numbers are those of the code that lands
- P2, X5: phases 4, 5, 6, 7 and 11 are cut into 4 to 10, 14 and 15; pure names in one phase, by search
- P5: the baseline of red tool tests is named (phase 3). P6: a job of its own, `remote-sample-windows` (rule 23, D9). P7: rows 44 to 46. P8: four dispatches of `rest=true`
- P9: listing, surface rules and the sample's tests stand where `tools/remote-check.sh` sees them (rules 15, 20; D11). P10, X7: `IsDuringConnection`, and `RemoveAsync` with `AddAsync` at once (rule 3)
- P11: phases 5 and 14. P12, P13, P14, X12: `flows.md`, `gaps.md`, `planted.md`, rules 18 and 20. P15: phase 1. P16: mended. X1: the terminal and the pseudo terminal in rules 18 and 21. X10: decisions 5 and 6. X11: `Needs` of phase 13

## The second round: feasibility, by a judge-opus, on the plan of 18 phases

Phases 5 to 7 of the 15 were cut in two before it, by the measured KB. Eight found, all mended; no further reader saw these mends.
- High: in `Darkraise.Remote.Dev` the surface rules would have checked nothing, because the assembly's name begins with a small letter there; a test that skips natively turns `framework-agree` red; the support project's public types would stand in the listing there alone (all rule 15, phase 4)
- Medium: the approvals of the benchmark runs were too few for a chain (4 to 7, 9); which runs a link of the chain gets (rule 29); the counters' commit has to leave the trial branch before the runs that count (rule 30); a second Windows suite after a fifth push; `rest=true` of phase 18 and of the gate would have cancelled each other (phase 18)
