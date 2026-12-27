# Remote part 11: speed against OpenSSH, a sample app, and a public API that stays

**Design:** docs/dforge/work/2026-12-22-0433-remote-module/design.md · part 11 of 12
**Panel:** requirements, design, feasibility, verification, risk by judge-fable and judge-opus-xhigh; judge judge-opus; 22 confirmed and fixed, 6 refuted as duplicates; feasibility once more by a judge-opus, 8 found and fixed
**Approved:** 2026-12-26, as recommended but questions 3 and 6: the option keeps the owner's name `AsksAboutChangedKeys`, and no listing of the public API is committed to the module or its tests; it is a working paper of this plan (rule 15, D5)
**Branch:** feat/remote-stable
**Closed:** -
**Lands by:** keep

## Asked

18. High performance, measured against OpenSSH's own client (R7, R24)
19. A NativeAOT sample app on the public API (R25)
20. A stable, documented public API (R27)
40. "Every flow and use case of this part is tested, its good way and each way it can fail, against real servers in the test where that can be; the sample is run as a native program against them. The plan says what stays unproved."
41. "Performance is measured and reported, never a gate on a shared runner. Where a row misses its bar the plan has a phase that looks for the cause and mends it, with an end to it."
42. "It can be built by an auto run in fresh sessions at medium effort, phase by phase, each phase small enough for one session, committed and checked on its own." "A check at the end of a phase takes a minute at most on this PC, and nobody waits more than 30 minutes for CI."
43. "The plan has a table of every public type and member that changes, goes or stays though it is doubtful, each with its reason, so that I can rule on it in one reading."

## What reading the code found

Ten readers wrote `evidence/*.md`; the ids below (AS-1, S-3, …) are theirs, with the places.

- The draft, 2bb72eac8, has 26 files and 2,500 lines. Nobody found a line that does not compile. Against today's branch it conflicts in three files (`ci.md` section 1), all of them text.
- **What a user would have met stood in the contract again**, and the draft had followed it. The worst:
  - the sample's prompt accepted every host key, a changed one and a certificate with a fault too (S-3); this is the code that people copy;
  - the job of the sample would have run in no push run, and that would have been green (S-1, C-1);
  - the sample is a self-check for CI, while the deferred items of parts 8, 9 and 10 count on an app that a person starts: for an old device, a security key, Pageant (S-11, L-14);
  - ChaCha20's bar was judged in a build that no default application has (V-1), and the bars hide more than they show: the connect row passes with room for a module 4.5 times slower, and that lead flatters the SFTP rows (B-1, B-2);
  - the way out after a real change of a host key, `RemoveAsync`, trusts whoever answers next (AA-2).
- The SFTP rows were never measured on any machine. The connect was: 0.277 of `ssh`'s time.
- No item of list D is in the code. The public API has 124 types and 765 members, each with a comment; the rules S1 to S11 are held by a test; but nothing turns red when a public name is changed together with its tests (D-1).
- No page that a user of the package sees names the module (T-1). All 23 samples of its README are held by tests.
- Left from before: part 9's `deferred.md` 1 and 3, part 8's 3, part 10's 2 and 3 are taken (rules 5, 18, 23); part 9's 4 and the comparison of agent connectors wait (`deferred.md`). Part 8's Low findings F11 and F16 are taken (phases 17 and 6); its 4, rare IPv6 forms, stays where it is. Part 9 had no `verify.md` when this was written: phase 1 reads it.
- Not tried: whether the draft compiles and what turns red (phase 1); whether the sample publishes natively without a warning and does its eleven flows at real servers (push 1); every speed of an SFTP row (phase 3's dispatches); whether a default native build sees the processor's AES, on which `Modern`'s order rests (phase 3, one test); whether a C# file that `dotnet run` starts can read the built assembly, and whether the linked rules see the module in the quick build (phase 4, first).

**Where this part meets the others.** Part 10 is built before it, in the same worktree: phase 1 takes it in and does not start without its report. Both change the README, gate 19, the workflow with its pins and the guides; part 10's types come under this part's rules and lose the mark in phase 18. Part 12 comes after: it merges this part's last commit, reads its last push run, and has `src/Darkraise/{Net,Telegram,Crawling}`,
`tools/remote-check.sh`, `test_remote_check.py` and `LateFailure.cs` for itself, so nothing here changes those. Gates 4, 6 and 13 run on its branch.

## Every public name that is ruled on

Strike or change a row by its number. "Now" would break applications later. What is in no row was read and found fine; the readers' pages say so by name. `contract.md` has the shapes, by the rule in the last column; the page of the id has every place that uses the name.

**Changes**

| No. | Today | Becomes | Reason | Id · rule · phase |
|---|---|---|---|---|
| 1 | `SshConnectionOptions(host, userName)`, verifier nullable | `(host, userName, hostKeyVerifier)`, not nullable | your decision; a forgotten one does not compile. Now | AS-1 · 1 · 4 |
| 2 | `KnownHostsVerifier` asks about a changed key | refused unasked unless `AsksAboutChangedKeys` | your decision, and your name for it. Now | AA-1 · 2 · 5 |
| 3 | `SshHostKeyException` has no known keys | `+ KnownKeys`, `+ IsDuringConnection`; the message has file and line | after 2 no prompt shows them any more; a key that changes in an open connection must never be stored | AA-3 · 3 · 6 |
| 4 | `IHostKeyVerifier.GetKnownKeyTypesAsync` has a body `[]` | no body | a wrapper that forgets it makes a known host look changed. Now | D33 · 4 · 4 |
| 5 | `HostKeyContext` | `+ HostKeyAlgorithm` | who is asked about a host cannot see SHA-1 | AA-7 · 5 · 6 |
| 6 | `KnownHostsWriteFailure.Exception` | `Failure` | the word of all its sisters. Now | D34 · 13 · 4 |
| 7 | `KnownHostsFile.AddAsync(…, bool hashHost, …)` | `hashHost = false` | row 3 makes applications call it | AA-11 · 13 · 4 |
| 8 | `SshForward.Failed`, whose null `Connection` means "the forward is dead" | `ConnectionFailed`; the end by `StateChanged` with `Failure` | an application marks a healthy forward as broken. Now | AS-2 · 6 · 7 |
| 9 | `SshChannelException.Reason`: `SshChannelOpenFailure?` | `SshChannelError`, never null | null had three meanings. Now | AS-3 · 7 · 8 |
| 10 | `SshCommandResult.Output`, `Error` | `StandardOutput`, `StandardError` | `SshCommand` says so. Now | D28 · 13 · 4 |
| 11 | `SshConfigurationException.Directives` | `NotApplied` | the same list has that name twice elsewhere, and `Directives` is the opposite one. Now | AS-6 · 13 · 4 |
| 12 | `SshResolvedHost.Shell` | `ShellOptions` | its sister is `CommandOptions`. Now | AS-7 · 13 · 4 |
| 13 | `SshConfigurationQuery.Command` is `""` for none | `string?`; `ToString` leaves its text out | its neighbours say null; a command may hold a secret. Now | AS-8, 9 · 13 · 4 |
| 14 | `SshConnectionInfo.StrictKeyExchange` | `UsesStrictKeyExchange` | a noun as a bool beside `UsesLegacy`. Now | AS-10 · 13 · 4 |
| 15 | `SshHostResolver.WriteFailed` | `KnownHostsWriteFailed` | nobody can tell what was written. Now | AS-11 · 13 · 4 |
| 16 | a plain `RemoteException` when a replacement stops half way | `SftpReplaceException` with three paths | the user's file lies under a random name that only a sentence tells; the documents say to test for the plain type. Now | AR-1 · 8 · 11 |
| 17 | `Credentials` of both proxy routes | gets a `ProxyCredentialsRequest` | the only question that does not say who asks. Now | D29 · 9 · 9 |
| 18 | `RemoteTimeoutException.Phase` | `RemotePhase?` | unset it reads `Resolving`. Now | D30 · 13 · 9 |
| 19 | a proxy that could not reach the host names itself | the endpoint is the host | `SshJumpRoute` does so. Now | D31 · 13 · 9 |
| 20 | `RemoteAuthenticationException`: internal constructor | public | authors of a route are told to throw it | D32 · 13 · 4 |
| 21 | `RemoteEndpoint("[::1]")` is not `("::1")` | brackets come off | the README itself compares endpoints. Now | AR-2 · 10 · 10 |
| 22 | `TelnetTerminalOptions.ModeChanged` | an event of `TelnetTerminal` | with two sessions the wrong tab shows a password. Now | AR-3 · 11 · 11 |
| 23 | `SftpTreeResult.Files`, `FilesUnchanged`, `Directories` | `FileCount`, `UnchangedFileCount`, `DirectoryCount` | numbers that read as lists beside `Problems`. Now | AR-4 · 13 · 4 |
| 24 | `RemoteText.Escape` cuts at 256 | does not cut unless told to | it cuts a path's file name. Now | AR-5 · 13 · 10 |
| 25 | `ToString` of `SftpTransferProblem`, `SftpProgress` | the path escaped | a server's file name forges log lines | AR-6 · 13 · 11 |
| 26 | `SetTimesAsync(…, lastAccess, lastWrite)` | `lastAccessTime`, `lastWriteTime` | named arguments. Now | AR-9 · 13 · 4 |
| 27 | `SshCertificate.IsVerified` | `IsSignatureVerified` | in a dialog "verified" reads as trusted. Now | AA-4 · 13 · 4 |
| 28 | an RSA key under 1,024 bits is `SshKeyError.Malformed` | `TooSmall`, new | the key is sound and too short. Now | AA-5 · 13 · 10 |
| 29 | `SshPublicKeyAuthentication` keeps a relative path | made full in the constructor | a reconnect after a change of directory reads another file | AA-6 · 13 · 10 |
| 30 | a reconnect rereads the jump host's options | copied at the first connect | a reused object sends it elsewhere. Behaviour | AS-4 · 12 · 8 |
| 31 | `[Experimental("DRREMOTE001")]` on every type | gone | ask 20 | 35 · 18 |

**Goes:** `SshChannelOpenFailure` (internal; `SshChannelError` takes its place, row 9) and `SshForwardFailedEventArgs` (`SshForwardConnectionFailedEventArgs`, row 8). Nobody found a type or member that no one needs.

**Stays, though doubtful**

| No. | Name | Doubt | Why it stays |
|---|---|---|---|
| 32 | `SftpTransferOptions.Overwrite = true` | copy and rename have false; it cannot change later | `sftp` replaces too. It never had your word: question 4 |
| 33 | `SshCommandOptions.MaxOutputLength` = 16 MiB, the rest dropped | status 0 and half a text | an exception would lose the status; `RunCommandAsync` names `IsTruncated` first |
| 34 | `SshReconnectingConnection.Current`, `WaitForConnectionAsync` | who disposes what they lend ends the reconnecting | said at both; another shape is a wrapper around everything |
| 35 | `OpenTcpAsync` returns a `Stream` | no half close | a second method can come later |
| 36 | `AuthenticationTimeout` | counts per answer, not the whole login | said; a person needs the time |
| 37 | `SftpExtensions` (an enum) | in .NET the ending means extension methods | the protocol's own word, 200 uses |
| 38 | `TerminalExit` for a command without a terminal; `TcpTerminal` in the Telnet namespace | names | the spec's; rule S11 says so on purpose |
| 39 | `HostKeyDecision.AcceptCertificate` | a verifier of one's own may forget the name | a check would break the alias pattern; a log line is added |
| 40 | `SshAlgorithmException` for a short key has no size; `RemoteProtocolException.Limit` is internal; internal constructors of exceptions and results; `HostKeyContext.AllowsBareKey` | a program may want them | each can come later without a break |
| 41 | `SftpClient`, `SshConnection` without an interface | an application's tests need a wrapper | an interface can come later; one given now can never grow |
| 42 | `IRemoteSecretStore` (part 10) | one implementation, no caller in the module | the Windows sample uses it; a member that comes later has a body |
| 43 | the class that keeps a login's password (part 10) | 90 lines that applications copy | stays a sample until a second application needs it |
| 44 | `RemoteException : IOException` | a `catch (IOException)` around a file catches a lost connection too | streams of the module have to throw one; part 3 left it to you |
| 45 | `MaxKeyDerivationRounds` beside `MaxKeyDerivationIterations`; `SftpFileStream.Flush()` throws; `DownloadFileAsync` into a stream has no options; `SshAuthenticationAttempt.WhyNotTried` is a text | uneven | the first two are each format's own word and an honest refusal; the others can grow without a break |
| 46 | part 10's `SerialTerminal`, `SerialTerminalOptions`, `SerialParity`, `SerialStopBits`, `SerialFlowControl`, `WindowsSecretStore`, `PageantConnector` | read as planned, not as built | their names follow .NET's `SerialPort`; phase 1 holds them to this line and reports what differs |

## Design decisions

- D1: `contract.md` binds the build: 35 rules. The old contract holds only where it is repeated there.
- D2: **The draft comes in whole**, tried on a branch first (phase 1), then as one green commit (phase 2). After that a phase is what tests and review find. An existing test that a change turns red is changed in the same commit, and the Log names it when it asks less than before.
- D3: **A test has to be able to fail.** Each mend is written test first. `evidence/planted.md` lists the faults that have to turn tests red; the phase that has the code open writes them into `evidence/planted.py`, on part 8's machinery. It runs after a commit, and nobody edits meanwhile. A server test carries its twin (`evidence/controls.md`).
- D4: `flows.md` has every flow and way to fail with its tests, `gaps.md` the single clauses; `evidence/work_check.py --phase <n>` holds both to the code, and the time limits of the workflows to those of the commit that phase 1 merges.
- D5: **The working paper comes first** (rule 15; phase 4, before any name changes), so that each phase's public change is the difference of two files in `evidence/`, in the check of every phase. At the end that difference is held against the table above, row by row. Nothing of it goes into the module or its tests.
- D6: What is only a name changes at once (phase 4), what changes behaviour by area (5 to 11), each with its README lines and comments: the documents never lag. The sample is written after them (12 to 14), because the changes would break it.
- D7: **Measured before mended.** The rows are first made to say what they measure (phase 3), then run in both builds, and phase 16 mends only what misses, with the end of rule 29. No session waits for a dispatch: the phase after it reads. The platform's ChaCha20 (V-2) may be much faster in a default Linux build, but it is a change of the cipher that no missed bar asks for yet.
- D8: Speed is tried on `trial/remote-speed`. It lies outside `feat/**`, so its pushes start no push run, and an experiment never stands on this branch. `evidence/measure.sh` starts the runs in the background, each as soon as the one before has its number, and collects their results later from any branch.
- D9: **Time on CI. No limit is raised.** New in a push run: the job `remote-sample`, estimated at 4 minutes (15, the limit of its neighbours; it lengthens no other job), about 20 s in `test-remote` (10.2 of 15 at 1.6 times its time), the sample's tests in the `ssh` leg (4.3 of 15), and `remote-sample-windows`, estimated at 6 minutes of 15. Both estimates are unmeasured until pushes 1 and 3. Whoever reads a run holds it to `job_times.py`
  (`docs/dforge/work/2026-12-25-2243-remote-ci-time/evidence`): what 1.6 times its time takes past its limit is made faster or split before the next push. Benchmarks are no part of it.
- D10: **Four pushes**, after phases 2, 11, 15 and 18, and a fifth in reserve. No phase waits for a CI run (the owner's rule of 2026-12-26): when a phase's work is done and the run has not ended, it commits, notes in the Log that the run is unread, and hands off; the first phase that finds the run ended reads it and mends what it shows, as a commit of its own. A run cancelled at 30 minutes counts as unread. Only Verify waits, in the background, for the last run.
- D11: before each push, in the background, `bash docs/dforge/work/2026-12-26-1046-remote-stable/evidence/before_push.sh`: part 8's, and the lists of benchmark ids, which no push run of this branch looks at (C-5). About 7 minutes. The rules S1 to S11 and the sample's tests are in `remote-check.sh` (rules 15, 20), so a phase needs no more than its check. It does not compile the benchmark rows, two fuzz targets, nor before phase 12 the sample: phases 4 to 11 start `before_push.sh guards` once in the background after their commit, and the next one mends what it shows. Nothing else of `dotnet` runs in a phase but `tools/remote-check.sh`, `public_api.cs`, `planted.py` and what a phase names; all through `tools/dq/dq`.
- Out of scope: `deferred.md`; a gate on speed; a sample for Telnet, trees and forwards, which the README's held samples show; macOS and arm64.
- Rules: `CLAUDE.md`, `src/Darkraise/CLAUDE.md`, `src/Darkraise/Remote/CLAUDE.md`, `tests/CLAUDE.md`, `docs/guides/ci.md`, `docs/dforge/gates.md`. `csharpier format` on each changed C# file.

**What stays unproved:** nothing runs on macOS or arm64. The sample at a real server runs on Linux alone; on Windows it is built natively, started, and tried against the scripted server. A touch of a security key, Pageant's own window, an old device and `connect` on a Windows console are for a person: `evidence/by-hand.md` has the steps. Speed is a hosted runner's, over loopback and memory, with `sshd` as the
limit of both sides; no real network was measured. That no application has used the API yet stays true until somebody does.

## Decisions for the owner

The build goes by the recommendations and waits for none of them but the approval.

1. How does the branch land after the report? — recommended: `keep`, because part 12 stands on it and you land the programme. The other way is `pull request`; `merge` is not offered, because gates run on CI.
2. May the auto run push `feat/remote-stable`, and `trial/remote-speed` for the benchmarks? — recommended: yes, these two alone.
3. Is the option called `AskAboutChangedKeys` instead of your `AsksAboutChangedKeys`? — recommended: yes, because every other setting is imperative (`HashNewHosts`, `AllowUnapplied`, `FollowLinks`). **Answered: no.** The option keeps your name, as you gave it on 2026-12-23. The report has the question as open until the tag 2.0.0.
4. Is the table right as it stands, with `Overwrite = true` (row 32) and with these defaults, which freeze too and never had your word: an upload changes the file's owner; the system's `known_hosts` is read on Unix alone; a forwarded agent only lists and signs; an unknown keyword stops `ssh_config`; `StrictHostKeyChecking no` means `accept-new`; a loss while a password is asked for ends the reconnecting; Telnet needs no opt-in? — recommended: yes, all as built.
5. A second, small sample for Windows (rule 23), for Pageant, remembered passwords and a serial port? Without it nobody can try what part 10 left to "part 11's sample". — recommended: yes; on a no phase 15 is the review of part 10's names alone, and rows V1 to V4 of `flows.md` are struck with it.
6. A listing of the public API in the repository with one test (rule 15)? The old contract says that you want no list, but without one a name changed together with its tests turns nothing red. — recommended: yes, one file for each of the two halves and no package. **Answered: no.** You chose the validation at patch tags. It is a working paper of this plan alone (rule 15). The report has the question as open until the tag 2.0.0.
7. Does the mark go although no application has used the API? — recommended: yes, last, after both samples. The last tag is v1.0.1, so until the tag 2.0.0 a name still costs nothing.
8. May `SshAlgorithms.Modern` lose a broken algorithm or gain one in a patch release? — recommended: yes, named in the changelog; who needs fixed lists sets them.
9. Is ChaCha20's bar judged with the 256-bit kernels, with both builds' numbers in the README? — recommended: yes. Whether a default build that misses it is good enough you decide with the number in the report.
10. Needed before the build: part 10 with its report on `feat/remote-windows`, and the programme's one worktree, `../darkraise-framework-remote`. This copy cannot build it: its `origin` leads nowhere. Tried with `git ls-remote origin HEAD` and `git rev-parse feat/remote-windows`.

## Approvals

1. `ALLOW_PUSH=1 git push -u origin feat/remote-stable`, 5 times: publishes this branch and starts its push run; never with force — approved
2. `ALLOW_PUSH=1 git push -u origin trial/remote-speed`, 10 times: publishes the branch of the speed experiments; starts nothing by itself; never with force — approved
3. `tools/ci-wait.sh --event push '@{u}'`, as often as needed: reads this branch's own push run, and cancels it when it is over 30 minutes old — approved
4. `bash docs/dforge/work/2026-12-26-1046-remote-stable/evidence/measure.sh <which runs>`, 12 times: starts runs of lines 5, 6 and 7, which count there; `--collect` starts nothing — approved
5. `tools/ci-dispatch.sh --expect-step "Benchmark" bench=true 'bench_rows=remote.connect-*,remote.keystroke,remote.channels,remote.rekey-*'`, 4 times: one runner, up to 45 minutes each, free — approved
6. `tools/ci-dispatch.sh --expect-step "Benchmark" bench=true 'bench_rows=remote.connect-ed25519,remote.sftp-*'`, 8 times: the same — approved
7. `tools/ci-dispatch.sh --expect-step "Benchmark" bench=true bench_build=default 'bench_rows=remote.connect-ed25519,remote.sftp-download-chacha20,remote.sftp-upload-chacha20'`, 7 times: the same — approved
8. `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true`, 4 times: the rest of the suite on this branch; free, about 8,500 s of runner time each — approved
9. `gh workflow run ci.yml --ref feat/remote-stable -f windows=true`, twice: the Windows suite, read later; about an hour of one runner, free — approved

## Phases

**The check of every phase from 2 on:** `tools/remote-check.sh && python docs/dforge/work/2026-12-26-1046-remote-stable/evidence/work_check.py --phase <n>`; from phase 4 on with `tools/dq/dq dotnet run docs/dforge/work/2026-12-26-1046-remote-stable/evidence/public_api.cs` between the two, which writes the working paper from what the first has just built. Its time goes into the Log; over 60 s without the queue's wait the slowest new tests are made faster in the same phase. A phase answers for the rules it names and for every row of `flows.md`, `gaps.md` and `evidence/planted.md` that has its number:
it writes those tests and entries. After the commit it runs `python W/evidence/planted.py --phase <n>`, where `planted.md` has a fault for it; what that finds is a second commit. `W/` is this folder, `R/`, `S/`, `T/`, `G/` as in `contract.md`. Of an evidence page a phase reads the entries it names.

### Phase 1: Take in part 10, and try the whole draft once (done)
Delivers: asked 18, 19, 42 · Needs: none · Changes: this folder, the programme's `design.md`; the trial branch · about 30 KB to read
- `git ls-remote origin HEAD` and `git cat-file -e feat/remote-windows:docs/dforge/work/2026-12-26-0550-remote-windows/verify.md` first: without GitHub or without part 10's report the run stops here and has changed nothing
- Commit this folder and `design.md` as they were approved; new files need `git add -f`, because `.gitignore` leaves them out. Then `git merge --no-edit feat/remote-windows`; `design.md` takes both sides' asks and rows, and the status counts all plans
- Read part 10's and part 9's `verify.md` for what they leave to this part, and hold the table's rows 42, 43 and 46 and rule 23 against part 10's public types as built; what differs goes into the Log and `gaps.md`. Set `BASE` in `work_check.py` to the merged commit
- `git switch -c trial/remote-stable`, `git cherry-pick 2bb72eac8`. Solve the conflicts by `ci.md` section 1, then what does not compile with the smallest change, and commit; mend nothing else. Run `tools/remote-check.sh`, `tools/dq/dq dotnet build` of the sample and of `Darkraise.Benchmarks`, D11, and the workflow tests that `ci.md` section 3 names
- Back on `feat/remote-stable`, `W/evidence/trial.md`: each compile error, each analyzer finding, each red test with its cause and its phase, the time and the slowest ten tests. The trial branch is never pushed and stays for the owner to delete
- Check: `python docs/dforge/work/2026-12-26-1046-remote-stable/evidence/work_check.py --trial`

### Phase 2: The draft in whole, and green; the sample's job runs; push 1 (done)
Delivers: asked 18, 19 · Needs: phase 1 · Changes: the draft's files, by the patch; `portable-tests.yml` and its pins, `tools/remote/sample.py`; what `trial.md` gives this phase · about 50 KB to read
- `git merge --squash trial/remote-stable`, one commit with all that was red mended in it; no test is skipped or weakened
- Rules 21 and 22, a commit of its own: C-1, C-3, C-4, C-7. `--legacy` is phase 13's, so `dropbear-2013.60` stays out until then
- Check: the check of every phase, and beside it `python tools/tool-tests.py test_remote_ci_scope.py test_nightly_sweep.py test_remote_sample.py test_guides.py` and the classes of `test_workflows.py` that `ci.md` section 3 names; the four tests of `test_remote_sample.py` that need Linux run in the push run
- D11, then push 1: the native sample at the real servers for the first time

### Phase 3: The rows say what they measure; the first dispatches (done)
Delivers: asked 18, 40, 41 · Needs: phase 2 · Changes: `RemoteRows.cs`, `BenchCommand.cs`, `run.py`, `openssh_bench.py`, their tests; `Darkraise.Tests.csproj` and `Darkraise.Remote.Testing` (a reference and `InternalsVisibleTo`, rule 28); `ci.yml` (`bench_build`, the concurrency group) with what pins it in `test_workflows.py` · about 65 KB to read
- Rules 24 to 28; `draft-bench.md` sections 3, 4 and 6. Every row's managed side runs once in memory at a small size. One test in the default native build says whether it sees the processor's AES
- `test_bench_run.py` needs Linux; what this phase changes in `run.py` (the build's name, the refusal of `ledger`, the ratio without the connect) has a test file that runs here too. Of the tool tests that are red here without any change, `tool-tests-windows-baseline.txt` of the CI plan has the names
- After the commit: `trial/remote-speed` from this head, and in the background `measure.sh` for the three runs, then for one more of the SFTP rows from a commit there that only adds the counters and switches of `performance.md` section 4
- Once push 1's run has ended, here or in a later phase (D10): read `remote-sample` first, then `job_times.py`

### Phase 4: The working paper, and everything that is only a name (done)
Delivers: asked 20, 40, 43 · Needs: phases 2, 3 · Changes: `W/evidence/public_api.cs` and what it writes; the surface rules, linked into `T/`, with `Darkraise.Core.Tests.csproj`, `Darkraise.Remote.Dev.csproj` and `CoreTestsPartsTests`; what rows 1, 4, 6, 7, 10 to 15, 20, 23, 26 and 27 name, by search, with their README lines · about 60 KB to read
- Rule 15 first, a commit of its own: the script, `public-api-before.txt` from today's surface, and the rules S1 to S11 in `T/`. A public `byte[]` planted in the module turns S4 red through `tools/remote-check.sh`, or the linked rules see nothing
- Rule 1, a commit of its own: 24 calls, five of them `new(…)`, which a search for the name misses (`list-d.md` Q2). Then rule 4 and the other rows. No source file is read whole
- Phase 3's runs: was one red for the harness's own sake, it is mended and `measure.sh` started again; one that was killed goes on with what has no result

### Phase 5: A changed key is refused without a question (done)
Delivers: asked 20, 40 · Needs: phase 4 · Changes: `S/KnownHosts`, `S/SshHostResolverTrust.cs`, their tests, the sample's `Scenarios.cs`; README *Host keys*, *Certificates*, *Reading ssh_config* · about 75 KB to read
- Rule 2, row 2. `api-auth.md` section 5 has the places and the twelve tests that pin today's question: those that show a rule of the prompt set the option, the others expect the refusal. The sample's `refused-host-key` expects it from here on, or push 2 is red

### Phase 6: What the refusal says, and how the host signed (done)
Delivers: asked 20, 40 · Needs: phase 5 · Changes: `S/KnownHosts`, `S/Transport/SshTransportReceiver.cs`, their tests, README; the spec's §4.3 · about 55 KB to read
- Rules 3, 5 and 34, rows 3 and 5; AA-8, 9, 10, the log line of row 39, part 8's F16

### Phase 7: A forward's end (done)
Delivers: asked 20, 40 · Needs: phase 4 · Changes: `S/Forwarding`, its tests, README · about 45 KB to read
- Rule 6, row 8

### Phase 8: A channel's reason, a reconnect's jump hosts (done)
Delivers: asked 20, 40 · Needs: phase 4 · Changes: `S/Channels`, `S/SshConnectionOptions.cs`, `S/SshJumpRoute.cs`, `S/SshReconnectingConnection.cs`, their tests, README · about 75 KB to read
- Rules 7 and 12, rows 9 and 30; D35, T-2, T-8

### Phase 9: Routes and their questions (done)
Delivers: asked 20, 40 · Needs: phase 4 · Changes: `R/Connections`, `R/RemoteTimeoutException.cs`, their tests, README · about 50 KB to read
- Rule 9, rows 17 to 19; T-7

### Phase 10: Endpoints, texts and keys (done)
Delivers: asked 20, 40 · Needs: phase 4 · Changes: `R/RemoteEndpoint.cs`, `R/RemoteText.cs`, `S/Keys`, `S/Authentication/SshPublicKeyAuthentication.cs`, `S/Agent/SshAgentConnector.cs`, their tests, README · about 45 KB to read
- Rule 10, rows 21, 24, 28 and 29; AA-13

### Phase 11: SFTP, Telnet and the terminal channel; push 2 (done)
Delivers: asked 20, 40 · Needs: phases 4 to 10 · Changes: `R/Sftp`, `R/Telnet`, `R/ITerminalChannel.cs`, their tests, README · about 60 KB to read
- Rules 8 and 11, rows 16, 22 and 25; AR-8, T-9
- D11, then push 2, and approval 8

### Phase 12: The self-check that people may copy (done)
Delivers: asked 19, 40 · Needs: phases 5 to 11 · Changes: `samples/Darkraise.Remote.Sample`, `RemoteSampleTests`, new tests in `T/Sample`, `Darkraise.Remote.Dev.csproj`, `Darkraise.Core.Tests.csproj` with `CoreTestsPartsTests` and `CallSiteCensusTests` · about 60 KB to read
- Rules 16, 19 and 20; S-3 to S-10. The files are linked, the draft's tests of the arguments and scenarios move from `RemoteSampleTests` to `T/Sample` and its `Run_…` and `Project_…` stay, and each of the draft's eleven scenarios goes through over loopback against the scripted server
- Once push 2's run has ended, here or in a later phase (D10): read it

### Phase 13: How the self-check fails, and its new scenarios (done)
Delivers: asked 19, 40 · Needs: phase 12 · Changes: `Scenarios.cs`, `T/Sample`, `tools/remote/sample.py` with its tests · about 60 KB to read
- Rules 17 and 21: `--legacy`, `ssh-config`, `reconnect`, the early end; every failure of `draft-sample.md` section 5; S-12, S-13

### Phase 14: `connect`, the program a person starts (done)
Delivers: asked 19, 40 · Needs: phase 13 · Changes: the sample, its README, `T/Sample`, `sample.py`; `W/evidence/by-hand.md` · about 60 KB to read
- Rules 18 to 21. The console is behind one small interface of the sample, so that every question, answer and refusal is a test; the terminal itself is tried on the pseudo terminal of `sample.py`
- `by-hand.md`: the steps for an old device, a security key, a changed key, a Windows console, a window that grows

### Phase 15: The Windows half under the same rules, and its sample; push 3 (done)
Delivers: asked 19, 20, 40 · Needs: phases 11, 14 · Changes: `samples/Darkraise.Remote.WindowsSample`, the job `remote-sample-windows` with its pins, `NEW` in `work_check.py`, `Darkraise.Win32UI.Tests`; part 10's types where a rule asks for it · about 65 KB to read
- Part 10's public types against S1 to S11 and rule 14, and their own working paper (rule 15), whose first state is written before any mend, from what `tools/remote-check.sh --windows` builds; a time limit of a serial open is said where there is none (L-21)
- Rule 23. Its tests run against part 10's stand-ins on this PC, and in CI against the real store and Pageant where part 10 has them there; the native program is started for its usage, its list of ports and a refused connect
- Check: the check of every phase, with `tools/remote-check.sh --windows` as part 10 left it
- D11, then push 3: `connect` at the real servers and the Windows sample's first native build

### Phase 16: What the rows show: the cause, and the mends (done)
Delivers: asked 18, 41 · Needs: phases 3, 11, 15 · Changes: what the counters name in `S/Transport`, `R/Cryptography`, `S/Channels`, `R/Sftp`; `W/evidence/performance-runs.md` · about 60 KB to read
- Phase 3's runs into `performance-runs.md`: each row, both builds, ratio, ratio without the connect, spread, CPU, processor, date and run
- **All rows hold, in both builds:** `trial/remote-speed` is brought to this head, `measure.sh` for the three runs, and the phase ends
- **One misses:** rule 29: at most three mends here, and their chain on `trial/remote-speed`. A mend is held by the tests of its area and by a fault of its own in `planted.py`
- Once push 3's run has ended, here or in a later phase (D10): read it

### Phase 17: The documents (done)
Delivers: asked 18, 20, 40 · Needs: phases 5 to 16 · Changes: README, `R/INTERNALS.md`, the pages of rule 32, `results.jsonl`, new tests in `T/` for rule 33 · about 70 KB to read
- Rules 14 and 31 to 33; part 8's F11; *Inside the module* is moved by a script and not read
- Phase 16's runs, before the commit: rule 29's judgement on each mend, rule 30's line and *Performance*. When a mend is reverted from the middle of the chain, one last run goes out, which Verify reads and enters

### Phase 18: The mark goes; push 4 (done)
Delivers: asked 20, 42, 43 · Needs: phases 1 to 17 · Changes: every marked file, by a script; gate 19's text and its pins · about 30 KB to read
- The difference of each working paper against the table: every row is in it but those that A8 names, and nothing that is in no row
- Rule 35, a commit of its own, by `W/evidence/unmark.py`, which prints what it changed and is run once
- Check: the check of every phase, and beside it `python tools/tool-tests.py test_remote_gates_acceptance.py test_remote_test_servers_qa_acceptance.py test_remote_ci_scope.py test_guides.py` and the workflow classes of phase 2
- D11, then push 4 and approval 9. Nobody waits; Verify reads them, and starts approval 8 itself, as its gate: two of them on one head cancel each other

## Sessions

Session 1: phases 1-2 · Session 2: phase 3 · Session 3: phase 4 · Session 4: phase 5 · Session 5: phase 6 · Session 6: phase 7 · Session 7: phase 8 · Session 8: phase 9 · Session 9: phase 10 · Session 10: phase 11 · Session 11: phase 12 · Session 12: phase 13 · Session 13: phase 14 · Session 14: phase 15 · Session 15: phase 16 · Session 16: phase 17 · Session 17: phase 18 · Session 18: Verify — each ends with a handoff note

## Acceptance

- A1 (asked 40): every row of `flows.md` and `gaps.md` has its tests at the levels it names, and every rule stands in a flow — `python docs/dforge/work/2026-12-26-1046-remote-stable/evidence/work_check.py --phase 18`; that they prove what the row says is the reviewer's reading
- A2 (asked 40): each fault of `planted.md` turns its tests red — `python docs/dforge/work/2026-12-26-1046-remote-stable/evidence/planted.py`
- A3 (asked 19, 40): the native program does every scenario of `check`, and a `connect`, at OpenSSH 10.6 and 8.9, Dropbear 2026.94 and, with `--legacy`, 2013.60 — the job `remote-sample` of the last push run, which is red when a scenario is missing or skipped unlisted, and which has to be among the jobs that ran
- A4 (asked 19): the sample uses the public API alone and publishes without a warning, on Linux and on Windows — the publish steps of `remote-sample` and `remote-sample-windows`; `RemoteSampleTests.Project_IsAPlainNativeAotHost`
- A5 (asked 19, 40): each question, refusal and ending of `connect` is shown at the scripted server, and a changed key is refused there without a question; on a real pseudo terminal a password is not echoed and the mode comes back — `T/Sample`, by `tools/remote-check.sh`; the job `remote-sample`
- A6 (asked 18): each row of R7 has a number from one job with its reference, in `results.jsonl` for the wide build, in `performance-runs.md` and the README for both, with processor and date, and measured on the code that lands — the runs that `performance-runs.md` names; `python3 tools/benchmarks/run.py ledger` took the line
- A7 (asked 41): each row holds its bar, or the Log and the README say what was tried, which end of rule 29 came and what is left for the owner; and no push run has a benchmark — `performance-runs.md`; `test_bench_job_runs_alone_on_linux`
- A8 (asked 20, 43): the public API is the table: Verify writes both working papers once more from the last head, and the difference of each to its `…-before.txt` has each row of the table and nothing else — `git diff --no-index evidence/public-api-before.txt evidence/public-api.txt` in this folder, and the same for the Windows half, read against the table row by row; rows 19, 21, 25, 29 to 31 and 39 change no listed line and are shown by their flows and gaps; the rules S1 to S11 hold, `RemoteSurfaceTests` in `tools/remote-check.sh`; and neither the module nor its tests hold a listing
- A9 (asked 20): nothing is marked any more, and the promise stands in the README — `git grep -l DRREMOTE001 -- . ':!docs/dforge'` finds only the guards; `RemoteDocumentationTests`; the module is named on each page of rule 32
- A10 (asked 42): every check took at most 60 s without the queue's wait, at most five pushes were made, no limit was raised and no run waited for longer than 30 minutes — the Log; `job_times.py <the last push run>`; the guard of the limits in A1's command

The report names two questions as open to the owner until the tag 2.0.0: the option's name, `AskAboutChangedKeys` beside `HashNewHosts` and `FollowLinks` (question 3), and a listing of the public API with one test, without which a name changed together with its tests turns nothing red before the first patch tag (question 6).

## Gates

- Scripts 2, 3 and 12: `bash -c 'git ls-files "src/*.csproj" | LC_ALL=C sort | diff - tools/gates/src-projects.txt && python tools/gates/conformance_pending.py && python tools/gates/ratchet_held.py'` — budget 10 s
- Local check: `tools/remote-check.sh` — budget 60 s
- Tables: `python docs/dforge/work/2026-12-26-1046-remote-stable/evidence/work_check.py --phase 18` — budget 10 s
- Planted faults: `python docs/dforge/work/2026-12-26-1046-remote-stable/evidence/planted.py` — budget 600 s, `heavy`
- Start gate: `python tools/gates/start_gate.py` — budget 10 s
  this part changes a file of `docs/dforge/specs`; the gate needs a local `master`
- Push run: `tools/ci-wait.sh --event push '@{u}'` — budget 1800 s
- Rest of the suite: `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true` — budget 1800 s
- Untrusted input, Documentation and Remote review (7, 8, 19): the review of Verify, with the lens `risk`; its diff begins at the commit that phase 1 merged
- On CI: gates 5, 15 and 16 by the push run, gate 20 by the rest of the suite, the Windows suite by approval 9, all on the last pushed head
- Known: gates 1 and 14 are red until the programme lands; the start gate had two findings of other plans in part 9; gates 4, 6 and 13 run once, on part 12's branch, and the unmarking voids the fuzz ledger's lines of the Remote targets until then

## Log

- 2026-12-26 · phase 1 · Built from c79c160a9, on the owner's branch feat/remote-stable
- 2026-12-26 · phase 1 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 1 · The folder, `design.md` and part 10 were in this branch before the run: it was cut from feat/remote-windows at 108f7fd20, so `git merge` had nothing to do, and `BASE` of work_check.py is that commit
- 2026-12-26 · phase 1 · Rows 42, 43 and 46 and rule 23 hold against part 10 as built: the names, enum members and defaults are those of `left-over.md` section 3, `LoginSecrets` is a sample of 89 lines, no caller of `IRemoteSecretStore` stands in the module. What part 10's report adds for this part: `LoginSecrets` cannot see a refusal that ends a login or that of a jump host (its README says so; phase 15's `--remember` meets it), and its items 5 and 6 make each `windows=true` dispatch red with 15 tests known by name
- 2026-12-26 · phase 1 · Part 9's report leaves nothing new to this part: its item 3 is rule 5, its item 1 is `connect`
- 2026-12-26 · phase 1 · The whole draft compiles on part 10's commit and turns nothing red but the two workflow tests of C-1 and C-4 (`evidence/trial.md`); five files conflicted, not three
- 2026-12-26 · phase 2 · Phase 1 left nothing red of the draft's own, so the first commit is the draft as it was tried, with the two workflow tests that the second mends (C-1, C-3, C-4, C-7). No test asks less; `test_remote_ci_scope.py` counts one job and one build more
- 2026-12-26 · phase 2 · `sample.py` starts all servers at once and prints in their order; 150 s a server (rule 21), its agent 300 s in place of 900. Its five `SampleRunTests` need Linux: the push run is the first to run them, the new one of N1 among them; here its logic was tried with stand-ins alone
- 2026-12-26 · phase 2 · Check: 51 s for `tools/remote-check.sh`, 1 s for the tables. Red in `WorkflowTests` here are 4 tests that `tool-tests-windows-baseline.txt` names
- 2026-12-26 · phase 2 · D11 all well on 997fd4d3a; push 1 is that commit (approval 1, use 1 of 5). Its run is unread (D10)
- 2026-12-26 · phase 3 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 3 · `RemoteRowsRunTests` runs the rows over a loopback socket and not in memory: a row reaches its server by the host and port of the connection file alone, so a seam for a stream would leave its own connect untried. The server and its files are in the test's process
- 2026-12-26 · phase 3 · The managed side of `channels` and `rekey-*` now holds what arrived against the payload itself; before, a wrong byte there was seen only by the reference's other checksum
- 2026-12-26 · phase 3 · Exchanges are counted on a connection of their own, one pass on each side: on the timed one the last turn's exchange can fall behind the pass, and `ssh -v` would log in the timed passes
- 2026-12-26 · phase 3 · `cpuSecondsPerPass` of the reference is over all its passes with the warm-up, because the time of a child is known when it has ended; the README says so. `ratio` and `overBar` stay R7's; `missed` is new
- 2026-12-26 · phase 3 · `openssh_bench.py check` is new: `run.py` asks it before each later remote row (N7)
- 2026-12-26 · phase 3 · Changed tests, none asks less: the report, ledger and concurrency pins of `test_bench_run.py`, `test_workflows.py`, `test_fuzz_harness_acceptance.py` and `test_register_sweep_2_acceptance.py` take the new fields, the build and the run id. `test_bench_openssh.py` and `test_bench_run.py` need Linux: skipped or red here as before, and only a rest dispatch (approval 8) runs them, so their new lines are unproved
- 2026-12-26 · phase 3 · Check: 66 s for `tools/remote-check.sh` with ten files of tool tests beside it (51 s in phase 2; the one test it got takes 0.00 s); 193 benchmark tests in 10 s. The tool tests red here are of the baseline, and four of `CapturesJobTests` for want of `yaml`
- 2026-12-26 · phase 3 · Dispatched from trial/remote-speed, unread: at 911cd9e19 `rows` 51945690730, `sftp` 51945745845, `default` 51945796660; at bf80f7333, with counters and switches, `sftp` 51946045197. Used: approval 2 twice, approval 4 twice, approvals 5 and 7 once, approval 6 twice
- 2026-12-26 · phase 3 · bf80f7333 holds the switches in one dispatch, by round: 1 and 4 as built, 2 and 5 with inline socket completions, 3 and 6 published with `OptimizationPreference=Speed`; its report has the counters of every round in `stderr.managed`. Its ratio over all rounds is therefore no result of the row
- 2026-12-26 · phase 3 · Push run 51943756472 is still unread: at the handoff `tools`, `framework-jit`, `test-remote` and `remote-windows (native)` were green and the others queued, `remote-sample` among them
- 2026-12-26 · phase 4 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 4 · The rules S1 to S11 moved with their fixtures from `tests/Darkraise.Tests/Remote/Guards` to `T/Surface`, on `Darkraise.Testing`; the two Windows projects link them from there. In the quick build two of the three tests were red before the mend (N8: the assembly's name; the test support counted as the module), and a public `byte[]` planted in `RemoteText` is `S4 RemoteText.Planted: has Byte[]`. No rule and no expected fault changed
- 2026-12-26 · phase 4 · `public-api-before.txt` has 937 lines. It writes .NET's names of types (`Int32`), and leaves out what the compiler makes for a record, whose type line says `record`
- 2026-12-26 · phase 4 · Rule 1. `The_options_of_every_jump_host_are_checked_first` and `A_connect_without_options_or_a_verifier_is_refused` expect the `ArgumentException` that the rule asks for in place of the `InvalidOperationException`; the XML of the three connects keeps the latter for a callback that gives another number of answers, which had been said at one of them alone
- 2026-12-26 · phase 4 · The working paper differs from its first state in rows 1, 4, 6, 7, 10 to 15, 20, 23, 26 and 27 and in nothing else: 19 lines gone, 21 new
- 2026-12-26 · phase 4 · An empty `SshConfigurationQuery.Command` stays allowed and is none, as null is. Its `ToString` says `(not shown)` where there is one
- 2026-12-26 · phase 4 · `HostKeyContractTests.A_verifier_needs_to_judge_a_key_and_nothing_else` is `A_verifier_may_judge_a_key_and_name_no_type`, because it now has to say `[]`. The test support's verifier says `[]` too, so that no server test changes its algorithm. The test that a null `Command` throws is gone with the rule it held (row 13)
- 2026-12-26 · phase 4 · Check: 47 s for `tools/remote-check.sh`
- 2026-12-26 · phase 4 · F2 to F4 found, 31 s. `before_push.sh guards` had one red test of 43,006, by this phase's move: `RemoteModuleGuardTests.EveryFixtureRoot_IsCoveredByATest` lists the fixture folders of the guards, and `Api` is now in `T/Surface`, where `RemoteSurfaceTests` covers it. The name left the list; the 50 guard tests are green
- 2026-12-26 · phase 4 · Phase 3's runs, for phase 16: `rows` 51945690730 and `sftp` 51945745845 are green and every row with a bar holds it in the wide build: connect 0.266 and 0.240 (1.25), SFTP 0.927, 0.922, 0.968 and 0.999 (1.1111), on a Xeon Platinum 8370C. The ratio without the connect is not read yet. `default` 51945796660 and the counters 51946045197 were still queued
- 2026-12-26 · phase 4 · Push run 51943756472, 48 minutes after its push and not ended: `remote-sample` is green in 2 m 43 s, the native sample's first run at real servers. Red is `framework-aot (ssh)`, by one test: `LocalForwardTests.A_forward_that_cannot_listen_says_why_and_can_be_started_again` frees a port and listens on it again, and something else had taken 127.0.0.1:43245 meanwhile. Not mended yet. `remote` was still queued
- 2026-12-26 · phase 5 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 5 · The port race of push run 51943756472, before the phase: `A_forward_that_cannot_listen_says_why_and_can_be_started_again` is in `ForwardPortTests` now, whose tests run with nothing beside them, because it is the class for what needs a freed port again. `A_port_that_is_in_use_on_one_address_is_used_on_none` had the same race and went along. Both ask what they asked
- 2026-12-26 · phase 5 · Push run 51943756472, looked at once: `remote` had not ended, all other jobs are green but `framework-aot (ssh)`. Unread but for that (D10)
- 2026-12-26 · phase 5 · Rule 2. The refusal is made in `KnownHostsJudgement`, so the connect that asks, those that wait and a connect without a prompt all go through it. A host that becomes known by another key while a question is open is refused with the status `Changed` after either yes, and with `Unknown` after a no, because the no was about a new host
- 2026-12-26 · phase 5 · Tests that pinned the question: ten in `KnownHostsVerifierTests` and `KnownHostsCertificateTests` and one of the alias set the option and ask what they asked. Expecting the refusal now: `What_becomes_of_a_key_that_is_not_trusted` (no line is as `ask`), `Hosts_with_the_same_rules_share_a_verifier` (so they share one), the README's sample `host-keys`, which warns nobody any more, and the sample's `refused-host-key`, whose prompt would say yes. The revoked test runs with the option on and off
- 2026-12-26 · phase 5 · F7 names the second test of N12 alone: when the first connect is refused there is no yes that another could take. The fuzz target of `known_hosts` judges each input with the option and without
- 2026-12-26 · phase 5 · The way after a real change (`RemoveAsync`, then `AddAsync`) is rule 3 and phase 6; until then the README names none
- 2026-12-26 · phase 5 · Check: 53 s for `tools/remote-check.sh`, and 68 s when it ran again after comments alone had changed, with 6 s of queue in one of its builds and another session building beside it. The paper has one line more, `AsksAboutChangedKeys`
- 2026-12-26 · phase 5 · F5 to F10 found, 49 s. `before_push.sh guards` all well: 36,812, 102 and 6,104 tests, none failed
- 2026-12-26 · phase 5 · Push run 51943756472 has ended and is read: 10 of 12 jobs green, `remote` and `remote-sample` (2.7 minutes) among them. Red are `framework-aot (ssh)` and `framework-agree`, both by the one test of the port race, mended in 157fdd7d7. It took 54.4 minutes, 46.6 of them queue. Before push 2 (D9): the step `Publish the framework tests` of `framework-aot (others)` is at its limit at 1.6 times its time, 8.0 of 8 minutes by `job_times.py`, and has to be made faster or split; no limit is raised
- 2026-12-26 · phase 5 · The dispatches `default` 51945796660 and counters 51946045197 have ended green and are not collected or read (phase 16)
- 2026-12-26 · phase 6 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 6 · Rule 3. A known key is named with every line that holds it, not the first alone, or a person would clean one file and miss the read-only one. `KnownKeys` is filled for `Changed` and `Revoked`; it is empty where a certificate is needed, as N16 says, although a line may list a key. A connect that takes another one's no has the keys of the question that counted
- 2026-12-26 · phase 6 · A path in the messages and log lines of `known_hosts` is escaped as those of `ssh_config` are: as it is, unless it holds a character that must not be shown, so that a Windows path keeps its backslashes. The helper moved from `ConfigurationText` to `RemoteText.EscapePath`, internal; the places of revoked lines and authorities go through it too
- 2026-12-26 · phase 6 · Row 39's log line is at Information, once a connect, because an alias is a good reason for it: the certificate's names, escaped and cut at 256 characters. The endpoint cannot hold a character that needs escaping
- 2026-12-26 · phase 6 · Part 8's F16: a host that had shown no certificate is now said to show `a certificate over the host key that it had shown alone`, or `another host key, in a certificate`. Two rows of `SshTransportCertificateTests` that pinned `another host certificate` for these expect the new words; the refusal and its status are as they were
- 2026-12-26 · phase 6 · README has a new sample, *When a host has a new key* (`new-host-key`), held by a test that also shows a key from the middle of a connection to it. The second of its two steps takes no token: a cancel between them would leave the host new
- 2026-12-26 · phase 6 · The faults F12 and F13 are planted where the code is, in `KnownHostsFileFinding.cs` and `KnownHostsFileEditor.cs`; `planted.md` says so. H8 at Dropbear 2013.60 is an assertion more in `LegacyServerTests.The_key_of_an_old_server_…`, unproved until push 2
- 2026-12-26 · phase 6 · Check: 48 s and 46 s for `tools/remote-check.sh`, 5,975 and 381 tests. The paper has three lines more: `HostKeyAlgorithm`, `KnownKeys`, `IsDuringConnection`
- 2026-12-26 · phase 6 · F11 to F16 found, 30 s. `before_push.sh guards` on 27e86e536 all well: 36,812, 102 and 6,117 tests, none failed
- 2026-12-26 · phase 7 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 7 · Rule 6. Two failures are the same reason when their type and their message are the same: each try has an exception of its own, and `Reason` alone would take a port in use for an address that is gone. A loss while the forward does not listen is a new reason too, so `StateChanged` and `Failure` never disagree; before, it was told to nobody. AS-2 is settled by the run: no test of `SshReconnectForwardsTests` was upset by a second `StateChanged`
- 2026-12-26 · phase 7 · A start that fails has its reason in `StateChanged` as well as in what `StartAsync` throws, because the state is `Failed` there. The log has one warning for each reason that is told, and the tries that fail alike stay at Debug
- 2026-12-26 · phase 7 · Changed tests, none asks less: where the end of a forward was a state and then a `Failed` without a connection, one event is awaited and held to its reason. `ForwardEvents` holds each state to it: `Failed` has a `Failure` and no other state has one
- 2026-12-26 · phase 7 · Check: 50 s and 47 s for `tools/remote-check.sh`, 5,976 and 381 tests. The paper differs in row 8 alone
- 2026-12-26 · phase 7 · F17 and F18 found, 61 s. `before_push.sh guards` on 17031d936 well: 36,812, 102 and 6,118 tests, none failed; one and 124 of the last two skipped. The lists were not run
- 2026-12-26 · phase 8 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 8 · Rule 7. The first four values of `SshChannelError` keep the numbers of the wire, so a code is taken over by its number; a test holds the two enums together. The refused request is made in `SshSession.cs`, so F19 is planted there and names the four tests that see one; `planted.md` says so
- 2026-12-26 · phase 8 · Rule 12. `Copy` is made by every connect, so it also fixes the jump hosts of a plain `SshConnection` when the connect begins; before, each was read when its turn came. AS-4 is settled: each object is copied once, a circle stays one in the copy, and `Validate` refuses it with the exception of before
- 2026-12-26 · phase 8 · N28: an attempt that finds a key or a password disposed ends the reconnecting with an `ObjectDisposedException`, as the documentation said; the password is a new row of that test. The five places of T-2 say now that a reconnecting connection needs them until `Closed` has ended
- 2026-12-26 · phase 8 · Changed tests, none asks less: where a `Reason` was null it is now held to `RequestRefused`, `Closed` or `Other`. The README's sample of *Commands* is the body of a helper that two tests run, one with a program that ends early
- 2026-12-26 · phase 8 · README, *Failures*: `SshConfigurationException` still had the list under its old name `Directives`, left over from row 11 in phase 4; it says `NotApplied` now
- 2026-12-26 · phase 8 · Check: 48 s for `tools/remote-check.sh`, 5,988 and 381 tests. The paper differs from that of phase 7 in row 9 alone; row 30 changes no line of it
- 2026-12-26 · phase 8 · F19 and F20 found, 65 s. `before_push.sh guards` on ee7e848a7 well: 36,812, 102 and 6,130 tests, none failed; one and 124 of the last two skipped. The lists were not run
- 2026-12-26 · phase 9 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 9 · Rule 9. The rule S10 asks for a request now, exactly one and of a type of the module's own (A4); before, a question without one passed, and stood among the fixtures that keep the rules. No public question of the module or its Windows half breaks it. Three fixtures that asked with a text, a number or nothing got a request, and the three ways to break the rule are fixtures of their own
- 2026-12-26 · phase 9 · Row 19. The endpoint goes with `IsTransient`, as D31 says: SOCKS5 replies 1 and 3 to 6 and each HTTP 5xx are about the host, although reply 1 and 500 do not say why. The message names both, as before
- 2026-12-26 · phase 9 · Row 18. The README's sample of *Failures* takes a timeout without a phase by its own message, for `()` stood there else; its test has that case
- 2026-12-26 · phase 9 · T-7: the README and the XML of `Phase` say which refusals are transient, and that an SFTP session that ends alone has no phase either
- 2026-12-26 · phase 9 · Changed tests, none asks less: `AssertNames` and `AssertQuotes` of the two answer tests expect the host where the refusal is transient (row 19), and the callbacks take the request. F21 is planted in both kinds of proxy; `planted.md` says so
- 2026-12-26 · phase 9 · Check: 47, 44 and 46 s for `tools/remote-check.sh`, 6,006 and 381 tests. The paper differs from that of phase 8 in rows 17 and 18 alone; row 19 changes no line of it
- 2026-12-26 · phase 9 · F21 and F22 found, 30 s. `before_push.sh guards` on dffcd27b1 well: 36,812, 102 and 6,148 tests, none failed; one and 124 of the last two skipped. The lists were not run
- 2026-12-26 · phase 10 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 10 · Row 21. An endpoint whose brackets are damaged is refused as before: one pair comes off, and what is left has to be an IPv6 literal without any. `HttpConnectRoute`, the prompts and the texts have the brackets by `ToString`
- 2026-12-26 · phase 10 · Row 24. The module's 56 calls that relied on 256 go through the internal `RemoteText.EscapeShort`, and its overload for bytes has no default any more, so that `Escape` never cuts unasked. The six places of the SFTP code that gave a text's own length to get round the cut give none now. The serial options of the Windows half, which sees no internal member, say 256 themselves
- 2026-12-26 · phase 10 · Row 28. `TooSmall` is said last, of a key with nothing else wrong: a short modulus that is even, or beside a wrong exponent, is `Malformed`, and has no size for the message about old servers either. A certificate over or by such a key has the reason too, also in a PuTTY file, as `TooLarge` has it
- 2026-12-26 · phase 10 · Row 29. A path with U+0000 in it is an `ArgumentException` of the constructor now; before, the login passed it over. No path of an `ssh_config` file can hold one
- 2026-12-26 · phase 10 · Changed tests, none asks less: the short keys of `RsaSha1Tests`, `SshPublicKeyTests`, `SshCertificateTests` and `PemKeyFileTests` expect `TooSmall`; the cap of `RemoteTextTests` is given as 256, and its bytes go through `EscapeShort`; `ToString_KeepsAHostAlreadyInBrackets` is `ToString_PutsOnePairOfBracketsAroundAHostGivenInBrackets`
- 2026-12-26 · phase 10 · `KeyFilePathTests` changes the current directory of the process, so nothing runs beside it. N33 needs Linux and is skipped here: AA-13 stays unproved until push 2
- 2026-12-26 · phase 10 · Check: 47 s for `tools/remote-check.sh`, 6,023 and 381 tests. The paper differs from that of phase 9 in rows 24 and 28 alone; rows 21 and 29 change no line of it
- 2026-12-26 · phase 10 · F23 and F24 found, 32 s. `before_push.sh guards` on 39fddbbbd well: 36,812, 102 and 6,166 tests, none failed; one and 125 of the last two skipped. The lists were not run
- 2026-12-26 · phase 11 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 11 · Rule 8. When an answer was lost nobody knows whether the server had carried the request out, so both names of `SftpReplaceException` say "or at `Path`", and its XML and the README say to look there. AR-1 is settled by N34: `IsTransient` is right, because the same call loses neither content; a renaming that had been carried out then ends with `NoSuchFile` while the file has its new name, and the XML says so
- 2026-12-26 · phase 11 · Rule 11. An event takes several handlers, so each is called by itself: one that throws is logged and the next one runs, and none begins once a disposal has ended (a test of its own). The README's sample moves to the application's thread and reads `Mode` there, for a change beside the first read would else be undone by it
- 2026-12-26 · phase 11 · Changed tests, none asks less: four in `SftpClientRenameTests` and two of the tree expect `SftpReplaceException` and its paths; `No_new_mode_is_missed_while_the_connect_returns` adds its handler and reads `Mode`, as the contract now is; the log line of a handler that throws names a handler and no callback
- 2026-12-26 · phase 11 · T-9: `ITerminalChannel` says what may run at once, that a write's memory stays unchanged, how `Completion` ends after a disposal, and what a break of zero is; N38 holds it for Telnet, raw TCP and a shell
- 2026-12-26 · phase 11 · Check: 48 s for `tools/remote-check.sh`, 6,040 and 381 tests. The paper differs from that of phase 10 in rows 16, 22 and 25 alone
- 2026-12-26 · phase 11 · F25 to F28 found, 32 s
- 2026-12-26 · phase 11 · D9, `Publish the framework tests` of `framework-aot (others)`: 233 of its 301 s in run 51943756472 were the native compile, 6 s the askpass helper. The tests of the Git engine, the largest group in it, are compiled in the part `remote` now, which took 154 s; no job, no artifact and no limit is new. The floors moved by the 2,186 tests that moved, 2300 to 4480 and 6000 to 3820, so their sum is 10600 as before. The two times are unmeasured until push 2
- 2026-12-26 · phase 11 · Changed test, asks no less: `TimingTraitTests` named Git's tests beside those of `Net`, and one part cannot see both now; its four rows of Git are `GitTimingTraitTests`, by the same rule in `TimingTraits`
- 2026-12-26 · phase 11 · `before_push.sh` on a07060289 had three red tests, all of this phase's own making. `SshShellTests.What_the_interface_promises_holds`: its scripted program returned and so closed the shell while the test looked; it stays now until the test is over. `CoreTestsPartsTests` compiles a part without .NET's own generators, and `GitBisectTests` had a generated regex: it is a plain one with the same pattern. `Each_part_defines_the_collections_…` wanted a collection in each part, and `others` has none without Git's tests: that one part may name none, and what it names is held as before
- 2026-12-26 · phase 11 · Noticed: `SshTransportCertificateTests.Another_key_at_new_keys_is_a_changed_one_…(True, False)` was red once in `tools/remote-check.sh` ("the client sent no further message 1", so the scripted server never saw the DISCONNECT), and 384a1d576 was committed over it because the commit did not wait for the check. The cause is not known. Neither the transport nor the test support has changed since phase 10; the test alone was green 175 times in a row, and the whole check and `before_push.sh` were green on that commit after it. If it comes again, it is debugged and not run again
- 2026-12-26 · phase 11 · D11 all well on 384a1d576, the lists too: 36,812, 102 and 6,183 tests, none failed. The check again: 47 s, 6,040 and 381 tests
- 2026-12-26 · phase 11 · Push 2 is the commit of this line (approval 1, use 2 of 5), and the rest of the suite is dispatched on it (approval 8, use 1 of 4). Both are unread (D10)
- 2026-12-26 · phase 12 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 12 · Push 2 read (D10; `framework-agree` and the rest dispatch had not ended). Green: `remote-sample` with `refused-host-key`, `remote`, `test-remote`, the parts `ssh` and `others`, the JIT, both Windows jobs. Two jobs were red with three tests, mended in a commit of its own. `TerminalAllocationTests` (native): `thrown ?? []` in `TelnetTerminal.OnDecoded` made a list at each read, a fault of phase 11
- 2026-12-26 · phase 12 · Changed tests, none asks less: `No_new_mode_is_missed_while_the_connect_returns` read a mode between the two options and took it for the last one; it waits for the agreed mode now, under the same limit. `test_A3_png_only_run_writes_exactly_todays_fields` did not know the field `build` and the line `Managed build: v3` of rule 25; it demands both now and holds all else to the old script. It needs Linux: unproved until the next push
- 2026-12-26 · phase 12 · D9 measured: `Publish the framework tests` of `(remote)` is 7.2 and of `(others)` 4.4 of 8 minutes at 1.6 times its time, so phase 11's split holds; `(remote)` is the tight one, and has the sample's tests from here on
- 2026-12-26 · phase 12 · The command `check` stands in front of the options (rule 16), and `sample.py` gives it. S-4 is built here, because this phase has S-3 to S-10: when `known-host` does not log in, the runner skips all others, and a refused password is not sent by `keyboard-interactive`. Phase 13 writes the rest of the tests of K4, K5 and N44
- 2026-12-26 · phase 12 · Ctrl+C ends the scenario that is under way, which cleans up; the last line is `cancelled` and the exit code 1, for rule 17 knows 0 and 1 alone. What stays is a line `left behind: …` below its scenario. A prompt other than one hidden answer is a `skip`, which `sample.py` takes at Dropbear alone
- 2026-12-26 · phase 12 · The prompt and the password's answer are in `Answers.cs`, so F29 and F30 are planted there; `planted.md` says so. The scenarios get their agent by a property, because a test cannot set `SSH_AUTH_SOCK` for itself alone
- 2026-12-26 · phase 12 · Changed tests: `Run_AgainstAClosedPort_ReportsEveryScenario` expects one `FAIL` and ten skips in place of ten `FAIL` (rule 17), and that each says why; the draft's tests of the arguments have `check` in front. `CoreTestsPartsTests` compiles the part `remote` with the sample's files, which the project links from outside its folder
- 2026-12-26 · phase 12 · A folder that cannot be removed is shown on Windows alone, where an open file stays: `A_folder_that_cannot_be_removed_is_named` skips elsewhere
- 2026-12-26 · phase 12 · Check: 50 s for `tools/remote-check.sh`, 6,088 and 381 tests; the new peer tests 25 times in a row. The paper does not differ from that of phase 11
- 2026-12-26 · phase 12 · F29 to F31 found, 34 s. `before_push.sh guards` on c161cda2d well: 36,781, 102 and 6,231 tests, none failed; one and 125 of the last two skipped. The lists were not run
- 2026-12-26 · phase 12 · Push 2 is read whole: `framework-agree` was red for the same mode test alone. The rest of the suite (51963335744) is green, both steps `Data runs agree` and `Webview tests (JIT)` too, and with it the `test_bench_*` files as phase 3 changed them
- 2026-12-26 · phase 12 · Noticed: `Write_the_core_suite_census`, which skips unless `DARKRAISE_TESTING_CENSUS` names a file, does not compile the suite when it is started: `RemoteRowServer.cs` of phase 3 uses the marked types, and the census suppresses no `DRREMOTE001`. The linked `LimitedProgram.cs` that it lacked is in it now. The rest goes with the mark in phase 18, where it is started once
- 2026-12-26 · phase 13 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 13 · The new scenarios stand last, `ssh-config` and then `reconnect`. `known-host` holds `Info.UsesLegacy` to `--legacy` in both directions, in place of the look at `LegacyAlgorithms`, which said nothing: with the option at a server that does not need it the scenario is `FAIL`. A run without it at an old server is one `FAIL` that names it, from `LegacyWouldHelp` or `LegacyMightHelp`
- 2026-12-26 · phase 13 · `sample.py` runs at every announced server and gives `--legacy` to one of the legacy profile, whose agent holds both keys. A run is at most 13 times 10 s and 10 s of cleaning up, 140 of its 150 s (N42)
- 2026-12-26 · phase 13 · `forward` says why the server did not reach `--inner`, in place of "connection reset"; `refused-host-key` looks at `KnownKeys` too. What the module never does (a question, a login behind a refused key) is shown to the check of that scenario by itself, `ExpectRefusal`
- 2026-12-26 · phase 13 · Changed tests, none asks less: those of the runner expect 13 scenarios and a run at the legacy server, which they expected to be left out; `RemoteSampleTests` expects 12 skips. F33 and F34 have two entries each, so that every test of their rows goes red
- 2026-12-26 · phase 13 · On this PC the first read of a private key file that was just written took 10.01 s at times, in PowerShell alone too; probably the virus scanner. Three tests of the sample were red by it, for 10 s is a scenario's whole time. `SampleServer` writes each key file once in a run and reads it before a scenario does; no limit changed
- 2026-12-26 · phase 13 · Check: 18 s for `tools/remote-check.sh` with the program built already, 40 s with its build and the sample's tests alone; 6,130 and 381 tests. The paper does not differ from that of phase 12
- 2026-12-26 · phase 13 · Unproved until push 3: `SampleRunTests` as changed, which need Linux, and the 13 scenarios at the real servers, Dropbear 2013.60 with `--legacy` among them
- 2026-12-26 · phase 13 · F32 to F35 found, 34 s. `before_push.sh guards` on 9c2d82820 well: 36,781, 102 and 6,273 tests, none failed; one and 125 of the last two skipped. The lists were not run
- 2026-12-26 · phase 14 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 14 · Rule 18. The console is `ITerminal`; `Questions.cs` and `Connect.cs` are behind it and linked into the tests. The real terminal is in `Terminal/`, which the links leave out, by `cfmakeraw` on Unix, whose `termios` this side never looks into, and by `ReadConsoleW` on Windows. The project has `AllowUnsafeBlocks` for those calls
- 2026-12-26 · phase 14 · Owner choice 1 (only dangerous lines stop the connect): does every line of `ssh_config` that is not applied stop `connect`, as rule 18 and C7 can be read? — because the resolver stops at those that must not be passed over, and stopping at each would refuse whoever has a harmless line such as `GSSAPIAuthentication yes`; those are named, with file and line, and it goes on; not stopping at all of them; affects rule 18, C7, `Connect.cs`
- 2026-12-26 · phase 14 · `--known-hosts` puts one verifier over that file on every host of the way, so a `HostKeyAlias` and `StrictHostKeyChecking` of the files do not count with it; the README says so. `--key` and `--agent` take the place of every key of the files, for the one host. Forwards of the files are named and not opened
- 2026-12-26 · phase 14 · `connect` starts three times at each server and not twice: C11 wants the mode back after a signal too, and that needs a start of its own. They run beside `check`, at most 90 s of its 150, so rule 21's limits stand
- 2026-12-26 · phase 14 · A prompt about a revoked key cannot even be made (`HostKeyPrompt` throws), so N47 shows that, and a connect to a revoked key shows the refusal. A host name of the file with a character that must not be shown is refused by the module (N51); a user name can hold one, and is escaped
- 2026-12-26 · phase 14 · Changed tests, none asks less: the four reasons about a missing command name both commands; the stub of `test_remote_sample.py` stands for `connect` too, and its outputs have five lines more for each server
- 2026-12-26 · phase 14 · Unproved until push 3: the pseudo terminal of `sample.py` with its stubs, the terminal calls of Linux, and `connect` in the native build. On this PC the program ran with redirected input alone
- 2026-12-26 · phase 14 · Check: 30 s for `tools/remote-check.sh`, 6,208 and 381 tests. The paper does not differ from that of phase 13
- 2026-12-26 · phase 14 · F36 to F40 found, 80 s. `before_push.sh guards` was red twice by a fault of this phase: a connect that is cancelled or lost does not wait for the question that it has put, so the program ended while the terminal was still in raw mode. `Questions.EndAsync` waits for it, and a question is noted before it is put (f1e7aefa9, f01841aaf). The test has a cancel and a server that hangs up at a question as well, and a terminal that is slow to leave the mode; 40 runs in a row were green. The guards on f01841aaf are well: 36,782, 102 and 6,353 tests, none failed; one and 125 of the last two skipped. The lists were not run
- 2026-12-26 · phase 14 · c130338e5 had `tools/dq/job.cs` in another layout, by a formatter that was started over all of `tools`; f1e7aefa9 put it back as it was
- 2026-12-26 · phase 14 · The last check: 54 s for `tools/remote-check.sh`, 6,210 and 381 tests
- 2026-12-26 · phase 15 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 15 · The first state of the Windows half's paper (49 lines) was written before anything changed. Nothing in it breaks S1 to S11 or needs a mend, and row 46 stands as it is. L-21 was said already, in the XML of `OpenAsync` and in the README. Its enums are what a caller sets and never switches over, so rule 14's sentence is not due there
- 2026-12-26 · phase 15 · Rule 23. `connect` is that of the first sample, compiled in; it got one seam, `IPasswordMemory`, which the first sample leaves empty. `check` is not in the Windows sample: it is for CI's servers. The signals moved out of `Program.cs` into `Terminal/Attended.cs`, which both use
- 2026-12-26 · phase 15 · `--remember` keeps the password of the host alone: nobody reports what became of one at a jump host. The entry is `user@address:port`, capitals and signs of the user escaped, with ` via ` and the jump hosts behind it. A refused one goes out once and is removed. When a jump host has the user, address and port of the target, nothing is remembered
- 2026-12-26 · phase 15 · `serial` has Ctrl+] as its end, a limit of 20 s for the open, 9600 baud (rule 23 names no option for another) and refuses a redirected input, because nobody could end it
- 2026-12-26 · phase 15 · `tools/remote/windows_sample.py` starts the native program four times without a server; `work_check.py` looks for V4's names there. The job reads and writes no store. The real store and Pageant are two more tests of `remote-windows (check)`, whose floor went from 37 to 39
- 2026-12-26 · phase 15 · Changed tests, none asks less: the lists of jobs in `test_workflows.py`, `test_nightly_sweep.py` and `test_remote_ci_scope.py` have the new job; `ConnectTests` takes its files from `SampleServer.CommandLineAsync`
- 2026-12-26 · phase 15 · Tried here: the native publish, 6.6 MB, without a warning, and the script over it, all four well; `Darkraise.Win32UI.Tests` as the real project; the native variant of the half compiled. From Git Bash the linker needs the folder of `vswhere.exe` on the PATH (`commands.md`); CI publishes from pwsh
- 2026-12-26 · phase 15 · `planted.py` cannot plant in this sample. Eight faults were planted by hand in one build (capitals not escaped, the way left out, the stored one sent again, forgotten without a refusal, a refused one stored, the store read without the option, no limit of the open, a refusal at the login's end passed over), and the tests found each. The first time two were missed; two tests more hold them
- 2026-12-26 · phase 15 · Unproved until push 3: the job `remote-sample-windows` and its times, the real store and the real Pageant with the sample. By a person alone: `by-hand.md`, 7
- 2026-12-27 · phase 15 · Check: `tools/remote-check.sh`, 6,210 and 421 tests; 19 s with the program compiled, and 33 s for the compile. It took 73 s once, beside a compiler of another session; the new tests are 6 of its 228 test seconds. The core paper does not differ from that of phase 14, and that of the half not from its first state
- 2026-12-27 · phase 15 · `planted.md` gives this phase no fault. D11 all well on 601035513, the lists too: 36,782, 102 and 6,353 tests, none failed; one and 125 of the last two skipped
- 2026-12-27 · phase 15 · D9 before the push: the part `remote` got one small interface and a longer `SampleServer` from this phase, and `connect` with its tests from phase 14, so its publish step (7.2 of 8 minutes at 1.6 times its time) may have grown. Whoever reads push 3 looks at it first, and at the two steps of `remote-sample-windows`
- 2026-12-27 · phase 15 · Push 3 is the commit of this line (approval 1, use 3 of 5). It is unread (D10)
- 2026-12-27 · phase 16 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-27 · phase 16 · Phase 3's runs are in `evidence/performance-runs.md`. Every row with a bar holds it in both builds, by R7's ratio and without the connect (0.979 to 1.040), and no spread straddles a bar. So no mend is made, V-2 is not built, and `flows.md`, `gaps.md` and `planted.md` get no row. The counters: neither inline completions nor `Speed` helps; sealing is the largest share of a ChaCha20 upload
- 2026-12-27 · phase 16 · Push run 51982201010 (push 3) is read: 11 of 13 jobs green, 7.5 minutes, no queue. Green for the first time: `remote-sample-windows` (4.2 of 15 minutes at 1.6 times its time), the sample with the real Credential Manager and the real Pageant, 39 runner tests, Telnet's keystroke in the native build. D9: the publish step of the part `remote` is at 5.7 of 8 minutes (7.2 before), and nothing passes its limit
- 2026-12-27 · phase 16 · `remote-sample` was red by one of its 72 checks. All 13 scenarios passed at the four servers, Dropbear 2013.60 with `--legacy` among them, and 19 of the 20 checks of `connect`. The red one is `connect-mode-end` at Dropbear 2013.60: behind the echo of `exit 5` nothing came for 10 s, and the program did not end. **The cause is not known.** Read and ruled out: that Dropbear misses the end of its shell (its source checks each channel at every turn of its loop, which the signal wakes); that the module passes over an EOF, a status or a CLOSE; that a disposal waits without a limit. That server drops what the terminal still held when its shell ends, so the missing prompt does not say whether the shell had ended. The end of a shell at the scripted server was green in 21 starts
- 2026-12-27 · phase 16 · So that the next such run says it, `sample.py` now names, when a program does not end, whether it had given the terminal back (then it had seen the end), the threads of both sides with what each waits for, and the connections. No limit and no check has changed. Its test on a real terminal has that fault and needs Linux: unproved until push 4. When that push shows it again, dforge:debugging goes on from there; there is one push in reserve for the mend
- 2026-12-27 · phase 16 · `tools` was red by four tests of two files, all behind this part's own changes. `test_remote_check.py`: phase 12 made the sample's sources count for `tools/remote-check.sh`, and the test's made-up tree had none; it has one now, and its 11 tests are green here with Git's bash in place of WSL's (3 red without it). `test_A3_png_only_run_writes_exactly_todays_fields`: the report of the old script went to today's ledger, which refuses one without a build (rule 25); each report goes to the ledger of its own script now, and what is asked of the two lines is as before. Tried here on a real report; the whole test needs Linux
- 2026-12-27 · phase 16 · `trial/remote-speed` is c7d2a95c7: the commit of the counters is reverted, 04a44c462 is merged, and its difference to that commit is empty (rule 30). Pushed (approval 2, use 3 of 10), and `measure.sh rows sftp default` started once (approval 4, use 3 of 12): `rows` 51983592469 (approval 5, use 2), `sftp` 51983649349 (approval 6, use 3), `default` 51983706799 (approval 7, use 2). Unread: phase 17 reads them. From here on nothing changes the packet path, the kernels, the channels or the transfers but the mark; if the open `connect` that did not end leads to such a change, the runs are made again
- 2026-12-27 · phase 16 · Check: `work_check.py --phase 16` and the tool tests of the sample, the guides and the CI scope are green. No C# file has changed since 601035513, on which `tools/remote-check.sh`, the working papers and `before_push.sh` were well, so none of them ran again; `planted.md` gives this phase no fault
- 2026-12-27 · phase 17 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-27 · phase 17 · The three runs on c7d2a95c7 are read, all green (`evidence/performance-runs.md`). Every row with a bar holds it in both builds, by R7's ratio (0.227 to 0.993) and without the connect (0.956 to 1.039), and no spread straddles a bar. Phase 16 made no mend, so there is no chain to judge and no last run goes out. `rows` and `sftp` are two lines of `results.jsonl`
- 2026-12-27 · phase 17 · The README says of `ssh`'s process start only that a part of the module's lead on the connect comes from it: nobody has measured how large that part is
- 2026-12-27 · phase 17 · *Inside the module* is `R/INTERNALS.md`, by a script, its headings one level higher. Gate 19 and gate 5 stay as they are but for the file that has RG1 to RG8: `gates.md` and the two tool tests that pin its words name `INTERNALS.md`. No test asks less
- 2026-12-27 · phase 17 · T-2, T-8 and T-9 were done by the phases that changed the code; T-6, T-7, T-11 to T-13 and F11 of part 8 are done here. Of D36 to D45 most were still open in the XML comments (36 to 42, 44, 45), and are in now, with the texts of `api-changes.md`, which stands on `feat/remote-drafts` alone. The papers of the public names do not differ from those of phase 16
- 2026-12-27 · phase 17 · Rule 14's sentence stands at 21 enumerations. Left out are the five that an application gives and never reads: `HostKeyAnswer`, `HostKeyDecision`, `SshSessionType`, `SshTerminalMode`, `TelnetCommand`; the test names them, so a new enumeration has to have the sentence
- 2026-12-27 · phase 17 · The first program that stands alone is held whole: its usings and its statements are two parts between the markers of `FirstProgramTests`, and `BodyOf` joins the parts of a marker. It takes a key file, because `Console` has no input without echo
- 2026-12-27 · phase 17 · The README and the pages of rule 32 say nothing of the mark any more, one phase before it goes: phase 18 must not be left out. What still names it are the two `CLAUDE.md` of the module's halves and `INTERNALS.md` (two places), which rule 35 takes
- 2026-12-27 · phase 17 · Rule 34 was done by phase 6. `planted.md` gives this phase no fault, so `planted.py` did not run; that the new checks can fail is N54's test
- 2026-12-27 · phase 17 · Check: 32 s for `tools/remote-check.sh` with the module built (131 s once, because the changed `Darkraise.csproj` has the core library built first), 6,231 and 421 tests; the tool tests of the gates, the guides, the CI scope, the sample and the benchmark report are green
- 2026-12-27 · phase 17 · `before_push.sh guards` on 6a32629e5 well: 36,782, 102 and 6,374 tests, none failed; one and 125 of the last two skipped. It ran the lists too
- 2026-12-27 · phase 18 · Owner's files: .superpowers/run/core-native.journal
- 2026-12-27 · phase 18 · A8, read row by row: the difference of `public-api.txt` has rows 1 to 18, 20 and 22 to 28, and every changed line is of one of them; row 25 changes two lines (`ToString` is declared at both types now), though A8 lists it among those that change none. Rows 19, 21, 29 to 31 and 39 change none. The Windows half has no difference
- 2026-12-27 · phase 18 · Rule 35 by `evidence/unmark.py`, run once: 457 files, 440 marks, 418 usings that nothing else needed, 31 other places. What still names the id are three guards: `RemoteDocumentationTests`, `RemoteModuleGuardTests` and `test_remote_gates_acceptance.py`
- 2026-12-27 · phase 18 · RG5 is turned round: with an empty `ExperimentalId` the scanner reports a mark on a type (nested and internal too), a member, the assembly or its module. Before the marks went it was red for the module, and `No_project_silences_the_mark` and `Project_SuppressesNothing` for the projects; the counterexamples were green (N55)
- 2026-12-27 · phase 18 · Changed tests, none asks less but where the rule is the opposite now: `RemoteSurfaceRuleTests` with its fixtures, the pin in `AllowLists_StartEmpty`, and `RemoteMarkingTests`, which looks at members and the assembly too. The acceptance tests of A5 keep their assertions: their fixtures have an id of their own, `FIXTURE001`, because the scanner still holds the data module to one. Gate 19 no longer asks for the mark, in its three places
- 2026-12-27 · phase 18 · For the report: the unmarking changes the sources of every Remote fuzz target, so it voids their lines in the fuzz ledger. The programme's last branch runs them anew (rule 35)
- 2026-12-27 · phase 18 · `Without_a_password_two_scenarios_are_skipped_and_the_rest_runs` was red once in 23 s, while `csharpier` read 451 files that had just been written. **The cause is not known**: it said only that the exit code was 1. That fits phase 13's virus scanner, which holds a file for 10 s, but nothing shows it. Six rounds of the class under the same load were green. The five tests that ask for the code now show the lines of the scenarios when it is not 0, so the next time names the scenario
- 2026-12-27 · phase 18 · Check: 77 s for `tools/remote-check.sh`, 40 of them the build of the changed sources beside another session's; 6,231 and 421 tests, `work_check.py --phase 18`, and both papers without a change by the unmarking. The tool tests of the gates, the test servers, the CI scope and the guides are green; of the workflow classes only tests of the Windows baseline are red. `planted.md` gives this phase no fault
- 2026-12-27 · phase 18 · D11 all well on 15a48c2b4, the lists too: 36,790, 102 and 6,374 tests, none failed; one and 125 of the last two skipped. `Darkraise.Win32UI.Tests`, both samples, `Darkraise.AotTests` and `Darkraise.Benchmarks` build without a warning, and the seven tests of the Windows half's marks and surface are green there
- 2026-12-27 · phase 18 · `Write_the_core_suite_census` was started once, as phase 12 asked: it compiles the suite now and is green, 97 s
- 2026-12-27 · phase 18 · `csharpier check` with 150 paths or more on its line does not end on this PC; given folders it checks 1,010 files in 10 s
- 2026-12-27 · phase 18 · Push 4 is the commit of this line (approval 1, use 4 of 5), and the Windows suite is dispatched on it (approval 9, use 1 of 2). Both are unread: Verify reads them, `connect-mode-end` at Dropbear 2013.60 first, and starts approval 8 itself
- 2026-12-27 · verify · Owner's files: .superpowers/run/core-native.journal
- 2026-12-27 · verify · On 981466756: gates 2, 3 and 12 and the tables pass; the start gate has the two known findings of other plans (data, media); `tools/remote-check.sh` passes, 65 s beside another session's compiler, 35 of them the build; both papers come out as they were committed, and each changed line was read against the table (A8). The rest of the suite, run 51992297150, is green (approval 8, use 2 of 4)
- 2026-12-27 · verify · Push run 51992173469 (push 4) is read: 12 of 13 jobs green in 17.4 minutes, `remote-sample` red at OpenSSH 10.6 by `connect-ctrl-c`: 'after-2' did not come. The Windows dispatch 51992173615 has the same red at Dropbear 2013.60; its other jobs had not all ended
- 2026-12-27 · verify · The cause, by reading and not reproduced, since there is no Linux here: the script pressed Ctrl+C as soon as `run-2` came, which bash's own `echo` had printed before bash had started `sleep` and given it the terminal. The signal then reaches bash alone, and `sleep` runs to its end. Both transcripts end in `^C` and the echo of the next line without a prompt. The program that has to be ended prints the line itself now (`sh -c '…; exec sleep 25'`). Nothing is asked less. It does not explain push 3's `connect-mode-end`, whose `after-2` had come: that stays open, and was not seen in the six starts of these two runs that reached it
- 2026-12-27 · verify · The review: six reviewers and a judge on 981466756, 50 findings confirmed (1 High, 15 Medium, 34 Low), 2 duplicates (`evidence/review.md`). The High one and all Medium ones are mended in one commit; the Low ones are listed and left. The judge has not read the mends yet
- 2026-12-27 · verify · What was mended in the module: a password or an answer on which the server hangs up is an attempt that was refused (F302; both samples kept or resent it), and a kept forward that was cut off is told when nobody reconnects any more (F102). Neither touches the packet path, so rule 30 asks for no new run. `AsksAboutChangedKeys` says what a remembered yes leaves trusted (F103); what is stored did not change
- 2026-12-27 · verify · `SshServerPeer` no longer ends its reading when a write fails (F101): that is the cause of the DISCONNECT that was lost once in phase 11, shown by a test that was red before
- 2026-12-27 · verify · In the samples: a refused stored password is forgotten on every way out (F301), a question waits for the end of the one before (F304), the shell is told the terminal's own `TERM` unless `SetEnv` names one (F305), and Windows shows text by `WriteConsoleW` (F303), which no test runs
- 2026-12-27 · verify · Changed tests, none asks less: the runs of `check` go by a `ManualClock`, so a machine that stalls fails no scenario (F401); the limit keeps its own test. `test_the_ledger_keeps_a_run_of_every_remote_row` asked for every remote row of `rows.json` in one commit, which nobody who adds a row can give; it asks for the eleven that the README shows, which are all of today (F502)
- 2026-12-27 · verify · With the mends of F101, F102, F301, F302, F304 and F305 taken out by a script, their 12 tests were red; with them, green. The test of Ctrl+C at `check` (F405) needs Linux: unproved until the next push
- 2026-12-27 · verify · D9: `Publish the framework tests` of the part `remote` is at 9.1 of 8 minutes at 1.6 times its time in push 4 (5.7 in push 3, on the same tests, so the runner was slow). The tests below `Remote/Sftp` are compiled in the part `ssh` now, which was at 4.7; the floors move by their 1,284 tests, 2300 to 3584 and 4480 to 3196, so the sum is 10600 as before. No limit is raised. Unmeasured until the next push
- 2026-12-27 · verify · The planted faults did not run: they waited behind another project's heavy run, and were stopped before anything was planted, to run once on the mended head
- 2026-12-27 · verify · Check after the mends: 59 s for `tools/remote-check.sh`, 6,244 and 424 tests; the paper of the core does not change by them; the tool tests of the sample, the benchmark report, the guides and the CI scope are green
- 2026-12-27 · verify · `CoreTestsPartsTests` and `RemoteSampleTests` are green here on the new split (the test of Ctrl+C skips on Windows). F303 looked at in a console of its own at code page 437: a path with `Łódź` in a message of `connect` was read back from the screen as it is
- 2026-12-27 · verify · Owner's files: .superpowers/run/core-native.journal
- 2026-12-27 · verify · A fresh judge read the mends of b102c3f77: 15 of 16 findings gone, F304 left in part, seven new ones (1 High, 2 Medium, 4 Low; `evidence/review.md`, at its end). The High and Medium ones are mended; N4 to N7 are Low, listed and left
- 2026-12-27 · verify · N2, in the module: only a server that hangs up on a password makes it a refused attempt, one that is silent does not. N3 with F304, in the sample: after a question that the host hung up on, the next one waits for Enter without an echo, so the rest of a password is neither shown nor an answer. N1: the test of Ctrl+C finds the sample also where perl starts it, as on macOS; not run there
- 2026-12-27 · verify · Changed tests, none asks less: `Each_answer_of_the_server_has_a_limit` and `A_question_waits_for_the_end_of_the_one_that_was_given_up` ask more, and both were red before the mends
- 2026-12-27 · verify · A fresh judge read 0e22491a3: N1, N2, N3 and F304 are gone, N4 to N7 confirmed Low, nothing new, no test asks less
- 2026-12-27 · verify · On 0e22491a3: `tools/remote-check.sh` 54 s, 6,244 and 424 tests; both papers without a change by the mends (A8 holds as it was read); gates 2, 3 and 12 and the tables pass, the start gate has its two known findings; `before_push.sh` all well, the lists too; `planted.py` found all 40 faults in 74 s, no entry had to be changed
- 2026-12-27 · verify · The Windows dispatch 51992173615 on 981466756 (approval 9, use 1) is read whole: `remote-sample` red by F701, which is mended, and the job `windows` by 16 tests: the 15 known by name and `PngApngQaAcceptanceTests.a20_…_decodes_every_frame_under_2_seconds`, which took 2.195 s. It is a time limit of the image engine on a hosted runner; this branch changes no file of that engine
- 2026-12-27 · verify · The last push is the commit of this line (approval 1, use 5 of 5); behind it approval 3, approval 8 (use 3 of 4) and approval 9 (use 2 of 2) on the same head
- 2026-12-27 · verify · Push run 52000429465 on 43fceb12e (push 5) is read: 13 of 13 jobs green, 17.2 minutes, 6.7 of them queue. `remote-sample` did all scenarios and the five checks of `connect` at the four servers, `connect-ctrl-c` and `connect-mode-end` among them; the test of Ctrl+C at `check` passed on Linux. D9: the publish step of the part `remote` is at 6.6 of 8 minutes, so the moved SFTP tests helped; `test-remote` is at 16.7 of 15, on a runner that was slow in every step (`deferred.md` 10)
- 2026-12-27 · verify · Approval 8 (use 3 of 4) is run 52000462644 and approval 9 (use 2 of 2) run 52000457812, both on 43fceb12e. They were started at once, so `ci-dispatch.sh` could not tell them apart and ended with 2; the run went on and is read by its number
- 2026-12-27 · verify · A judge read the new items of `deferred.md`: a Windows console needs no person. So `evidence/console_check.sh` drives `connect` in pseudo consoles of `cmd` against the scripted server: password, keys, size, status, code page, Ctrl+C, a hang-up at the password, a closed window. All 28 lines are well, in 10 s; with an echo planted at the password its four lines were red. Two lines were sharpened after the judge had shown that they could not fail. In its first run Ctrl+C did not end `ping` behind `connect`; the driver had passed on a switched-off Ctrl+C, which the control before `connect` shows now
- 2026-12-27 · verify · Both dispatches on 43fceb12e are read: the rest of the suite is green in 28.1 minutes, both expected steps ran; the Windows suite is red by the 15 tests that are known by name and no other
- 2026-12-27 · verify · The report is `verify.md`. Two rows are not "done and checked": asked 42 (item 6, a gap that takes the owner's word) and asked 40 (item 7, a device or an eye)
- 2026-12-27 · verify · After the report, on the owner's word: F201, F202, F309, F311 and N5 are mended in a2a454d80, each test red before but F201's, whose words were wrong and not the code. N5: a cancel cannot tell a refused password from one that was not enough by itself, so the stored one is removed when a later question shows that the host has judged it, and the message says "may have been refused"; one without an answer stays (N2)
- 2026-12-27 · verify · The judge found P1 (Medium) beside them, a right password that a cancel in the shell removed: mended in 08caab6e5, red before. P2 (Low) is listed. Outside the five, but it lost a right password that this part's sample had stored
- 2026-12-27 · verify · On 08caab6e5: `tools/remote-check.sh` 45 s, 6,250 and 428 tests; all 40 planted faults found; gates 2, 3 and 12, the tables and the start gate as before; the paper of the core is as it was. `before_push.sh guards` on a2a454d80 all well. Nothing is pushed: all five pushes are used, and part 12's first push shows both commits on Linux
